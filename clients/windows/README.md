# Windows dogfood client

A single Python file that turns the engine into Wispr-style dictation on Windows today. It's the stopgap until the desktop app (`clients/desktop/`) ships.

## Install and run

```powershell
pip install sounddevice pynput
$env:ENGINE_URL   = "http://<spark>:8080"
$env:ENGINE_TOKEN = "<ENGINE_TOKEN from spark/.env>"
python clients\windows\dictation_client.py
```

## Keys

| Keys | What happens |
| --- | --- |
| Hold **Ctrl+Win**, speak, release | Clean text is pasted at the cursor |
| Hold **Ctrl+Win+Alt**, speak, release | Command Mode: rewrites the selected text, or drafts new text if nothing is selected |
| **Alt+Shift+Z** | Pastes the last result again |
| End with "press enter" | Pastes, then presses Enter (send a chat message hands-free) |

## How it works

1. On hotkey: reads the foreground app's exe name and window title (Win32).
2. Records 16 kHz mono audio with `sounddevice`.
3. On release: sends the WAV plus `{"app", "title"}` to `POST /v1/dictate`.
4. Puts the result on the clipboard, presses Ctrl+V, then restores your old clipboard.

## Limits (fixed in the desktop app)

- Doesn't read the text field yet, so on-screen name spelling and edit learning are off.
- Clipboard restore only keeps text, not images.
- Some elevated (admin) windows ignore simulated keys from a non-elevated process.

## Tests

```powershell
python -m unittest discover -s clients\windows\tests
```
