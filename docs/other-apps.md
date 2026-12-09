# Using other dictation apps with your Japr server

The Japr engine has an OpenAI-compatible route, `POST /v1/audio/transcriptions`. Any dictation app that lets you set a
custom speech-to-text URL, such as [OpenWhispr](https://github.com/OpenWhispr/openwhispr), can send audio to your
server and get Japr's cleaned text back: Parakeet, the clean-up model, your dictionary and snippets.

| Setting in the other app | Value |
| --- | --- |
| Transcription mode | Self-hosted / custom OpenAI-compatible |
| Server URL | `http://<server>:8080/v1` (or your Cloudflare hostname + `/v1`) |
| API key | `ENGINE_TOKEN` from your server's `.env` (sent as `Authorization: Bearer ...`) |
| Model | any value; the engine ignores it |
| The app's own clean-up / AI formatting | **Off**, or the text is cleaned twice |

What you get and don't get:

- ✅ Speech-to-text, clean-up, dictionary, snippets and history on your server.
- ❌ Per-app styles: other apps don't tell the engine which app you are typing in, so the default style is used.
- ❌ Command Mode: use the Japr app for that.

Check it with curl before you set up the app:

```bash
curl -H "Authorization: Bearer $ENGINE_TOKEN" -F file=@clip.wav http://<server>:8080/v1/audio/transcriptions
# {"text":"So I think we should meet on Wednesday at 3 PM."}
```

If the app has no field for an API key, the engine answers 401. Use the Japr app instead, or keep the engine on a
network only you can reach and put it behind a proxy that adds the header.

## Work devices

Check your employer's device and data policy before you install a dictation app on a managed laptop or send work
dictation to a personal server. Win+H (Windows) and Dictation (macOS) are the built-in fallbacks.
