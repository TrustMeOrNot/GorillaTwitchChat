# Gorilla Twitch + YouTube Chat – Setup Guide

## Installation
1. Download the mod
2. Put the `.dll` in your `BepInEx/plugins` folder
3. Launch the game once
4. Close the game
5. Edit the generated config file
6. Launch the game again
7. Start your stream(s)
8. Chat appears in-game

---

## Twitch Configuration

### Requirements
- A Twitch account
- A Twitch OAuth token

### Steps

1. **Enable Twitch**
```ini
[Twitch]
Enabled = true
````

2. **Username**

* Your Twitch username
* Must be lowercase

```ini
Username = yourusername
```

3. **OAuth Token**

* Generate a token using a Twitch Chat OAuth generator
* The token **must include** the `oauth:` prefix

Example:

```ini
OAuth = oauth:abcd1234efgh5678ijkl
```

4. **Channel**

* The channel whose chat you want to read
* Usually the same as your username
* Must be lowercase

```ini
Channel = yourchannelname
```

Save the config, launch the game, then start your Twitch stream.

---

## YouTube Configuration

YouTube requires both an API key and OAuth credentials.

---

### Part 1 – YouTube Data API Key

This is used to find the live chat ID for your stream.

1. Go to **Google Cloud Console**
2. Create or select a project
3. Enable **YouTube Data API v3**
4. Go to **APIs & Services → Credentials**
5. Create an **API Key**
6. Copy the key

```ini
[YouTube]
ApiKey = API_KEY_HERE
```

---

### Part 2 – Livestream Video ID

1. Start your YouTube livestream
2. Open the livestream page
3. Copy the URL

Example:

```
https://www.youtube.com/watch?v=VIDEO_ID_HERE
```

Paste only the ID:

```ini
VideoId = VIDEO_ID_HERE
```

---

### Part 3 – YouTube OAuth (Required to read chat)

1. In Google Cloud Console:

   * Go to **Credentials**
   * Create **OAuth Client ID**
   * Application type: **Desktop App**

2. Copy the **Client ID** and **Client Secret**

```ini
[YouTubeOAuth]
ClientId = CLIENT_ID_HERE
ClientSecret = CLIENT_SECRET_HERE
```

3. Generate a **Refresh Token**

   * OAuth scope required:

     ```
     https://www.googleapis.com/auth/youtube.readonly
     ```
   * Log in with the account that owns the stream
   * Approve access
   * Copy the refresh token

```ini
RefreshToken = REFRESH_TOKEN_HERE
```

---

### Part 4 – Enable YouTube Chat + Polling

```ini
[YouTube]
Enabled = true
PollSeconds = 2.0
```

Lower polling values update chat faster but may cause API rate limits.

---

## Notes

* All keys are stored locally in your BepInEx config file
* This mod **only reads chat messages**
* No messages are sent, modified, or stored remotely

---

## Example Config Snippet

```ini
[Twitch]
Enabled = true
Username = marshmellowgtag
OAuth = oauth:exampletokenhere
Channel = marshmellowgtag

[YouTube]
Enabled = true
VideoId = abc123xyz
ApiKey = AIzaSyExampleKey
PollSeconds = 2.0

[YouTubeOAuth]
ClientId = 1234567890-example.apps.googleusercontent.com
ClientSecret = exampleSecret
RefreshToken = 1//exampleRefreshToken
```

---

Launch the game → start your stream → chat works.
