using BepInEx;
using BepInEx.Configuration;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace GorillaTwitchChat
{
    [BepInPlugin("com.marshmellowgtag.gtagttv", "Gorilla Twitch Chat", "1.1.0")]
    public class TwitchChatPlugin : BaseUnityPlugin
    {
        private TcpClient twitchClient;
        private StreamReader reader;
        private StreamWriter writer;

        private ConfigEntry<bool> twitchEnabled;
        private ConfigEntry<string> twitchUsername;
        private ConfigEntry<string> twitchOAuth;
        private ConfigEntry<string> twitchChannel;
        private ConfigEntry<bool> youtubeEnabled;
        private ConfigEntry<string> youtubeVideoId;
        private ConfigEntry<string> youtubeApiKey;
        private ConfigEntry<string> youtubeClientId;
        private ConfigEntry<string> youtubeClientSecret;
        private ConfigEntry<string> youtubeRefreshToken;
        private ConfigEntry<float> youtubePollSeconds;

        private string ytAccessToken = "";
        private long ytAccessTokenExpiresAtUnix = 0;
        private string ytLiveChatId = "";
        private string ytNextPageToken = "";
        private HashSet<string> ytSeenMessageIds = new HashSet<string>();
        private ConfigEntry<int> maxMessages;
        private ConfigEntry<float> messageLifetime;
        private ConfigEntry<int> fontSize;
        private ConfigEntry<float> distanceFromCamera;
        private ConfigEntry<float> xOffset;
        private ConfigEntry<float> yOffset;

        private readonly List<ChatMessage> chatMessages = new List<ChatMessage>();
        private float reconnectTimer = 0f;
        private float reconnectAfter = 60f;
        private bool isTwitchConnected = false;

        private GameObject chatCanvasObject;
        private Canvas chatCanvas;
        private GameObject contentPanel;
        private readonly List<GameObject> messageObjects = new List<GameObject>();
        private Camera mainCamera;

        private enum ChatPlatform { Twitch, YouTube }

        void Awake()
        {
            twitchEnabled = Config.Bind("Twitch", "Enabled", true, "Enable Twitch chat");
            twitchUsername = Config.Bind("Twitch", "Username", "yourusername", "Your Twitch username (lowercase)");
            twitchOAuth = Config.Bind("Twitch", "OAuth", "oauth:yourtoken", "OAuth token (include 'oauth:' prefix)");
            twitchChannel = Config.Bind("Twitch", "Channel", "channelname", "Twitch channel to connect to (lowercase)");

            youtubeEnabled = Config.Bind("YouTube", "Enabled", false, "Enable YouTube Live chat");
            youtubeVideoId = Config.Bind("YouTube", "VideoId", "VIDEO_ID_HERE", "YouTube livestream video ID");
            youtubeApiKey = Config.Bind("YouTube", "ApiKey", "API_KEY_HERE", "YouTube Data API v3 key (needed to find activeLiveChatId)");
            youtubeClientId = Config.Bind("YouTubeOAuth", "ClientId", "CLIENT_ID_HERE", "OAuth Client ID (Desktop/Installed app recommended)");
            youtubeClientSecret = Config.Bind("YouTubeOAuth", "ClientSecret", "CLIENT_SECRET_HERE", "OAuth Client Secret");
            youtubeRefreshToken = Config.Bind("YouTubeOAuth", "RefreshToken", "REFRESH_TOKEN_HERE", "OAuth Refresh Token for YouTube scope");
            youtubePollSeconds = Config.Bind("YouTube", "PollSeconds", 2.0f, "Polling interval for YouTube chat (seconds)");

            maxMessages = Config.Bind("Display", "MaxMessages", 10, "Maximum number of messages to display");
            messageLifetime = Config.Bind("Display", "MessageLifetime", 30f, "How long messages stay visible (seconds)");
            fontSize = Config.Bind("Display", "FontSize", 24, "Font size for chat messages");
            distanceFromCamera = Config.Bind("Display", "DistanceFromCamera", 2f, "Distance from camera");
            xOffset = Config.Bind("Display", "XOffset", -0.8f, "Horizontal offset (negative = left)");
            yOffset = Config.Bind("Display", "YOffset", 0.5f, "Vertical offset (positive = up)");

            Logger.LogInfo("Gorilla Twitch + YouTube Chat Plugin loaded!");
        }

        void Start()
        {
            CreateChatDisplay();

            if (twitchEnabled.Value)
                ConnectToTwitch();

            if (youtubeEnabled.Value)
                StartCoroutine(YouTubeChatLoop());
        }

        void CreateChatDisplay()
        {
            chatCanvasObject = new GameObject("StreamChatCanvas");
            DontDestroyOnLoad(chatCanvasObject);

            chatCanvas = chatCanvasObject.AddComponent<Canvas>();
            chatCanvas.renderMode = RenderMode.WorldSpace;

            CanvasScaler scaler = chatCanvasObject.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 10;

            RectTransform canvasRect = chatCanvasObject.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(800, 600);
            canvasRect.localScale = new Vector3(0.001f, 0.001f, 0.001f);

            contentPanel = new GameObject("ContentPanel");
            contentPanel.transform.SetParent(chatCanvasObject.transform, false);

            RectTransform panelRect = contentPanel.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0, 1);
            panelRect.anchorMax = new Vector2(0, 1);
            panelRect.pivot = new Vector2(0, 1);
            panelRect.anchoredPosition = new Vector2(10, -10);
            panelRect.sizeDelta = new Vector2(780, 580);

            GameObject bgPanel = new GameObject("Background");
            bgPanel.transform.SetParent(chatCanvasObject.transform, false);

            RectTransform bgRect = bgPanel.AddComponent<RectTransform>();
            bgRect.anchorMin = new Vector2(0, 0);
            bgRect.anchorMax = new Vector2(1, 1);
            bgRect.sizeDelta = Vector2.zero;

            Image bgImage = bgPanel.AddComponent<Image>();
            bgImage.color = new Color(0, 0, 0, 0.7f);

            Logger.LogInfo("Chat display created");
        }

        void UpdateChatPosition()
        {
            if (mainCamera == null)
            {
                mainCamera = Camera.main;
                if (mainCamera == null) return;
            }

            Vector3 cameraPos = mainCamera.transform.position;
            Vector3 cameraForward = mainCamera.transform.forward;
            Vector3 cameraRight = mainCamera.transform.right;
            Vector3 cameraUp = mainCamera.transform.up;

            Vector3 targetPosition = cameraPos +
                                    (cameraForward * distanceFromCamera.Value) +
                                    (cameraRight * xOffset.Value) +
                                    (cameraUp * yOffset.Value);

            chatCanvasObject.transform.position = targetPosition;
            chatCanvasObject.transform.rotation = Quaternion.LookRotation(chatCanvasObject.transform.position - cameraPos);
        }

        void UpdateChatDisplay()
        {
            foreach (GameObject obj in messageObjects)
                if (obj != null) Destroy(obj);

            messageObjects.Clear();

            float yPos = 0f;

            foreach (ChatMessage msg in chatMessages)
            {
                GameObject textObj = new GameObject($"ChatMsg_{msg.platform}_{msg.username}");
                textObj.transform.SetParent(contentPanel.transform, false);

                RectTransform rectTransform = textObj.AddComponent<RectTransform>();
                rectTransform.anchorMin = new Vector2(0, 1);
                rectTransform.anchorMax = new Vector2(0, 1);
                rectTransform.pivot = new Vector2(0, 1);
                rectTransform.anchoredPosition = new Vector2(0, yPos);
                rectTransform.sizeDelta = new Vector2(760, fontSize.Value + 10);

                Text textComponent = textObj.AddComponent<Text>();

                string prefix = (msg.platform == ChatPlatform.YouTube) ? "YT" : "TTV";

                textComponent.text =
                    $"{prefix}: <color=#{ColorUtility.ToHtmlStringRGB(msg.color)}>{msg.username}</color>: {msg.message}";

                textComponent.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                textComponent.fontSize = fontSize.Value;
                textComponent.color = Color.white;
                textComponent.horizontalOverflow = HorizontalWrapMode.Wrap;
                textComponent.verticalOverflow = VerticalWrapMode.Overflow;
                textComponent.alignment = TextAnchor.UpperLeft;
                textComponent.supportRichText = true;

                Shadow shadow = textObj.AddComponent<Shadow>();
                shadow.effectColor = Color.black;
                shadow.effectDistance = new Vector2(2, -2);

                messageObjects.Add(textObj);

                float height = LayoutUtility.GetPreferredHeight(rectTransform);
                yPos -= Mathf.Max(height, fontSize.Value + 10) + 15;
            }
        }

        void AddMessage(ChatPlatform platform, string username, string messageText, Color userColor)
        {
            ChatMessage chatMsg = new ChatMessage
            {
                platform = platform,
                username = username,
                message = messageText,
                color = userColor,
                timestamp = Time.time
            };

            chatMessages.Add(chatMsg);

            if (chatMessages.Count > maxMessages.Value)
                chatMessages.RemoveAt(0);

            UpdateChatDisplay();

            string prefix = (platform == ChatPlatform.YouTube) ? "YT" : "TTV";
            Logger.LogInfo($"{prefix} [{username}]: {messageText}");
        }

        void CleanupOldMessages()
        {
            int originalCount = chatMessages.Count;
            chatMessages.RemoveAll(msg => Time.time - msg.timestamp > messageLifetime.Value);

            if (chatMessages.Count != originalCount)
                UpdateChatDisplay();
        }

        void ConnectToTwitch()
        {
            try
            {
                twitchClient = new TcpClient("irc.chat.twitch.tv", 6667);
                reader = new StreamReader(twitchClient.GetStream());
                writer = new StreamWriter(twitchClient.GetStream()) { AutoFlush = true };

                writer.WriteLine($"PASS {twitchOAuth.Value}");
                writer.WriteLine($"NICK {twitchUsername.Value}");
                writer.WriteLine($"JOIN #{twitchChannel.Value}");
                writer.WriteLine("CAP REQ :twitch.tv/tags");
                writer.WriteLine("CAP REQ :twitch.tv/commands");

                isTwitchConnected = true;
                Logger.LogInfo($"Connected to Twitch channel: {twitchChannel.Value}");
            }
            catch (Exception e)
            {
                Logger.LogError($"Failed to connect to Twitch: {e.Message}");
                isTwitchConnected = false;
            }
        }

        void ReadTwitchChat()
        {
            try
            {
                if (twitchClient.Available <= 0) return;

                string message = reader.ReadLine();
                if (message == null) return;

                if (message.StartsWith("PING"))
                {
                    writer.WriteLine("PONG :tmi.twitch.tv");
                    return;
                }

                if (message.Contains("PRIVMSG"))
                    ParseAndAddTwitchMessage(message);
            }
            catch (Exception e)
            {
                Logger.LogError($"Error reading Twitch chat: {e.Message}");
                isTwitchConnected = false;
            }
        }

        void ParseAndAddTwitchMessage(string rawMessage)
        {
            try
            {
                int usernameStart = rawMessage.IndexOf(':') + 1;
                int usernameEnd = rawMessage.IndexOf('!');
                if (usernameStart < 1 || usernameEnd < 0) return;

                string username = rawMessage.Substring(usernameStart, usernameEnd - usernameStart);

                int messageStart = rawMessage.IndexOf("PRIVMSG");
                if (messageStart < 0) return;

                messageStart = rawMessage.IndexOf(':', messageStart) + 1;
                if (messageStart < 1) return;

                string messageText = rawMessage.Substring(messageStart);

                Color userColor = Color.white;
                if (rawMessage.Contains("color=#"))
                {
                    int colorStart = rawMessage.IndexOf("color=#") + 7;
                    string colorHex = rawMessage.Substring(colorStart, 6);
                    if (ColorUtility.TryParseHtmlString("#" + colorHex, out Color parsedColor))
                    {
                        userColor = parsedColor;
                        if (parsedColor.r + parsedColor.g + parsedColor.b < 0.5f)
                            userColor = Color.white;
                    }
                }

                AddMessage(ChatPlatform.Twitch, username, messageText, userColor);
            }
            catch (Exception e)
            {
                Logger.LogError($"Error parsing Twitch message: {e.Message}");
            }
        }

        private IEnumerator YouTubeChatLoop()
        {
            while (true)
            {
                if (!youtubeEnabled.Value)
                {
                    yield return new WaitForSeconds(2f);
                    continue;
                }

                if (string.IsNullOrWhiteSpace(youtubeVideoId.Value) || youtubeVideoId.Value == "VIDEO_ID_HERE")
                {
                    Logger.LogWarning("YouTube enabled but VideoId is not set.");
                    yield return new WaitForSeconds(5f);
                    continue;
                }

                if (string.IsNullOrWhiteSpace(youtubeApiKey.Value) || youtubeApiKey.Value == "API_KEY_HERE")
                {
                    Logger.LogWarning("YouTube enabled but ApiKey is not set.");
                    yield return new WaitForSeconds(5f);
                    continue;
                }

                if (string.IsNullOrEmpty(ytLiveChatId))
                {
                    yield return StartCoroutine(FetchYouTubeLiveChatId());
                    yield return new WaitForSeconds(1f);
                    continue;
                }

                if (!HasValidYouTubeAccessToken())
                    yield return StartCoroutine(RefreshYouTubeAccessToken());

                if (!HasValidYouTubeAccessToken())
                {
                    yield return new WaitForSeconds(5f);
                    continue;
                }

                yield return StartCoroutine(FetchYouTubeMessages());

                float wait = Mathf.Max(0.5f, youtubePollSeconds.Value);
                yield return new WaitForSeconds(wait);
            }
        }

        private bool HasValidYouTubeAccessToken()
        {
            if (string.IsNullOrEmpty(ytAccessToken)) return false;

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return now + 20 < ytAccessTokenExpiresAtUnix;
        }

        private IEnumerator FetchYouTubeLiveChatId()
        {
            string url =
                "https://www.googleapis.com/youtube/v3/videos" +
                $"?part=liveStreamingDetails&id={UnityWebRequest.EscapeURL(youtubeVideoId.Value)}&key={UnityWebRequest.EscapeURL(youtubeApiKey.Value)}";

            using (UnityWebRequest req = UnityWebRequest.Get(url))
            {
                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    Logger.LogError($"YouTube videos.list failed: {req.error}");
                    yield break;
                }

                string json = req.downloadHandler.text;
                string key = "\"activeLiveChatId\"";
                int idx = json.IndexOf(key, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    Logger.LogWarning("Could not find activeLiveChatId. Is the video live?");
                    yield break;
                }

                int colon = json.IndexOf(':', idx);
                int firstQuote = json.IndexOf('"', colon + 1);
                int secondQuote = json.IndexOf('"', firstQuote + 1);
                if (firstQuote < 0 || secondQuote < 0)
                {
                    Logger.LogWarning("Failed parsing activeLiveChatId.");
                    yield break;
                }

                ytLiveChatId = json.Substring(firstQuote + 1, secondQuote - firstQuote - 1);
                ytNextPageToken = "";
                ytSeenMessageIds.Clear();

                Logger.LogInfo($"YouTube liveChatId set: {ytLiveChatId}");
            }
        }

        private IEnumerator RefreshYouTubeAccessToken()
        {
            if (string.IsNullOrWhiteSpace(youtubeClientId.Value) || youtubeClientId.Value == "CLIENT_ID_HERE" ||
                string.IsNullOrWhiteSpace(youtubeClientSecret.Value) || youtubeClientSecret.Value == "CLIENT_SECRET_HERE" ||
                string.IsNullOrWhiteSpace(youtubeRefreshToken.Value) || youtubeRefreshToken.Value == "REFRESH_TOKEN_HERE")
            {
                Logger.LogWarning("YouTube OAuth config missing (ClientId/ClientSecret/RefreshToken).");
                ytAccessToken = "";
                ytAccessTokenExpiresAtUnix = 0;
                yield break;
            }

            string tokenUrl = "https://oauth2.googleapis.com/token";

            WWWForm form = new WWWForm();
            form.AddField("client_id", youtubeClientId.Value);
            form.AddField("client_secret", youtubeClientSecret.Value);
            form.AddField("refresh_token", youtubeRefreshToken.Value);
            form.AddField("grant_type", "refresh_token");

            using (UnityWebRequest req = UnityWebRequest.Post(tokenUrl, form))
            {
                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    Logger.LogError($"YouTube token refresh failed: {req.error}");
                    ytAccessToken = "";
                    ytAccessTokenExpiresAtUnix = 0;
                    yield break;
                }

                string json = req.downloadHandler.text;

                ytAccessToken = ExtractJsonString(json, "access_token");
                int expiresIn = ExtractJsonInt(json, "expires_in");

                if (string.IsNullOrEmpty(ytAccessToken) || expiresIn <= 0)
                {
                    Logger.LogError("YouTube token refresh: failed parsing access_token/expires_in.");
                    ytAccessToken = "";
                    ytAccessTokenExpiresAtUnix = 0;
                    yield break;
                }

                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                ytAccessTokenExpiresAtUnix = now + expiresIn;

                Logger.LogInfo("YouTube access token refreshed.");
            }
        }

        private IEnumerator FetchYouTubeMessages()
        {
            string url =
                "https://www.googleapis.com/youtube/v3/liveChat/messages" +
                $"?liveChatId={UnityWebRequest.EscapeURL(ytLiveChatId)}" +
                $"&part=snippet,authorDetails&maxResults=200";

            if (!string.IsNullOrEmpty(ytNextPageToken))
                url += $"&pageToken={UnityWebRequest.EscapeURL(ytNextPageToken)}";

            using (UnityWebRequest req = UnityWebRequest.Get(url))
            {
                req.SetRequestHeader("Authorization", $"Bearer {ytAccessToken}");
                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    Logger.LogError($"YouTube liveChatMessages.list failed: {req.error}");

                    if (req.responseCode == 401 || req.responseCode == 403)
                    {
                        ytAccessToken = "";
                        ytAccessTokenExpiresAtUnix = 0;
                    }
                    yield break;
                }

                string json = req.downloadHandler.text;

                string newPageToken = ExtractJsonString(json, "nextPageToken");
                if (!string.IsNullOrEmpty(newPageToken))
                    ytNextPageToken = newPageToken;

                int itemsIdx = json.IndexOf("\"items\"", StringComparison.OrdinalIgnoreCase);
                if (itemsIdx < 0) yield break;

                int searchFrom = itemsIdx;
                while (true)
                {
                    int idKey = json.IndexOf("\"id\"", searchFrom, StringComparison.OrdinalIgnoreCase);
                    if (idKey < 0) break;

                    string msgId = ExtractJsonStringFromIndex(json, "id", idKey);
                    if (string.IsNullOrEmpty(msgId))
                    {
                        searchFrom = idKey + 4;
                        continue;
                    }

                    if (ytSeenMessageIds.Contains(msgId))
                    {
                        searchFrom = idKey + 4;
                        continue;
                    }
                    ytSeenMessageIds.Add(msgId);

                    int windowEnd = Math.Min(json.Length, idKey + 4000);
                    string window = json.Substring(idKey, windowEnd - idKey);

                    string author = ExtractJsonString(window, "displayName");
                    string text = ExtractJsonString(window, "displayMessage");

                    if (!string.IsNullOrEmpty(author) && !string.IsNullOrEmpty(text))
                    {
                        AddMessage(ChatPlatform.YouTube, author, text, Color.white);
                    }

                    searchFrom = idKey + 4;
                }
            }
        }

        void Update()
        {
            if (twitchEnabled.Value)
            {
                if (!isTwitchConnected || twitchClient == null || !twitchClient.Connected)
                {
                    reconnectTimer += Time.deltaTime;
                    if (reconnectTimer >= reconnectAfter)
                    {
                        Logger.LogInfo("Attempting to reconnect to Twitch...");
                        ConnectToTwitch();
                        reconnectTimer = 0f;
                    }
                }
                else
                {
                    reconnectTimer = 0f;
                    ReadTwitchChat();
                }
            }

            CleanupOldMessages();
            UpdateChatPosition();
        }

        private static string ExtractJsonString(string json, string key)
        {
            int idx = json.IndexOf($"\"{key}\"", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return "";

            int colon = json.IndexOf(':', idx);
            if (colon < 0) return "";

            int firstQuote = json.IndexOf('"', colon + 1);
            if (firstQuote < 0) return "";

            int secondQuote = json.IndexOf('"', firstQuote + 1);
            if (secondQuote < 0) return "";

            return json.Substring(firstQuote + 1, secondQuote - firstQuote - 1);
        }

        private static int ExtractJsonInt(string json, string key)
        {
            int idx = json.IndexOf($"\"{key}\"", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return -1;

            int colon = json.IndexOf(':', idx);
            if (colon < 0) return -1;

            int start = colon + 1;
            while (start < json.Length && (json[start] == ' ' || json[start] == '\n' || json[start] == '\r' || json[start] == '\t'))
                start++;

            int end = start;
            while (end < json.Length && char.IsDigit(json[end]))
                end++;

            if (end <= start) return -1;

            if (int.TryParse(json.Substring(start, end - start), out int val))
                return val;

            return -1;
        }

        private static string ExtractJsonStringFromIndex(string json, string key, int startIndex)
        {
            int idx = json.IndexOf($"\"{key}\"", startIndex, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return "";

            int colon = json.IndexOf(':', idx);
            if (colon < 0) return "";

            int firstQuote = json.IndexOf('"', colon + 1);
            if (firstQuote < 0) return "";

            int secondQuote = json.IndexOf('"', firstQuote + 1);
            if (secondQuote < 0) return "";

            return json.Substring(firstQuote + 1, secondQuote - firstQuote - 1);
        }

        void OnDestroy()
        {
            try
            {
                if (writer != null) writer.Close();
                if (reader != null) reader.Close();
                if (twitchClient != null) twitchClient.Close();
            }
            catch { }

            if (chatCanvasObject != null) Destroy(chatCanvasObject);

            Logger.LogInfo("Stream chat plugin unloaded.");
        }

        private class ChatMessage
        {
            public ChatPlatform platform;
            public string username;
            public string message;
            public Color color;
            public float timestamp;
        }
    }
}