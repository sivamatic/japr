# Shortcuts

Every shortcut in the Windows app can be changed. Open the hub (tray icon → **Shortcuts**).

## The six actions

| Action | Default | What it does |
| --- | --- | --- |
| **Dictate** | Hold `Ctrl + Win` | Talk while holding, let go to insert. Can be set to **Tap to start and stop**. |
| **Lock hands-free** | `Space` (while holding Dictate) | Keeps listening after you let go. |
| **Hands-free** | Off | Starts listening without holding anything. **Press** or **Double-tap**. |
| **Command Mode** | Hold `Ctrl + Alt + Win` | Select text, say what to change ("make it shorter"). Hold or tap, following the Dictate setting. |
| **Cancel** | `Esc` (while listening) | Throws the recording away. |
| **Paste last** | `Alt + Shift + Z` | Pastes the last result again, or retries it if it failed. |

Each card on the page describes, in one sentence built from your own keys, how the shortcut behaves.

## Changing a shortcut

1. Click the key box. It shows **Press keys…**.
2. Press the keys you want, then let go. The keycaps update as you press.
3. Changes save immediately. Click the box again or wait 10 seconds to stop without changing anything.

- Pressing `Esc` on its own cancels recording. The exception is when you are recording **Cancel**, where `Esc` is the key being recorded.
- Recording stops if you switch to another window. A shortcut being recorded can never trap your keyboard.
- Each card has **Reset** (back to the default) and, for optional actions, **Turn off**. **Reset all** at the top restores every default.

## Layouts

One click applies a full set of shortcuts. You can still change any key afterwards.

| Layout | Talk | Hands-free |
| --- | --- | --- |
| Classic | Hold `Ctrl + Win` | `Space` while holding |
| One key: Right Alt | Hold `Right Alt` | Double-tap `Right Alt` |
| Caps Lock | Hold `Caps Lock` | Double-tap `Caps Lock` |
| Mouse or spare key (F13) | Hold `F13`. Map a mouse side button or macro key to F13 in its own software. | Double-tap `F13` |
| No holding | Tap `Ctrl + Win` to start, tap again to insert | Built in |

## The checker

The page checks your shortcuts as you change them. Nothing is saved while an error is shown.

| Level | Examples |
| --- | --- |
| **Error** (not saved) | Two actions share the same keys. A typing key on its own (`A`, `Space`, `Enter`). Keys Windows keeps for itself (`Win + L`, `Ctrl + Alt + Delete`). Cancel uses a key from Dictate. |
| **Warning** | Clashes with Windows or common app shortcuts (`Win + H`, `Ctrl + C`, `Alt + Tab`, and about 30 more). A bare `Ctrl` or `Shift` that also fires during normal shortcuts. |
| **Info** | Right Alt is AltGr on some keyboards. Caps Lock will no longer switch capitals. Lock hands-free does nothing while Dictate is set to tap. |

## Timing

| Setting | Default | Range | Why |
| --- | --- | --- | --- |
| Ignore taps shorter than | 250 ms | 100–1000 ms | A brush of the keys does not send an empty recording. |
| Double-tap window | 400 ms | 200–800 ms | How quickly the second tap must follow the first. |

## Practice mode

Turn on **Practice mode** to try your shortcuts safely. The page shows each action as it is detected ("Started listening (hold).", "Would insert the text.", "Cancelled.") and the current state. It records nothing and types nothing. Practice mode turns off when you leave the page.

## Small things that matter

- **Accidental taps are discarded quietly.** If you press another key within 600 ms of starting, for example Win + E, the app treats it as a different shortcut and drops the recording without a sound.
- **No Start menu flash.** After any shortcut that uses Win or Alt, the app masks the key-up so the Start menu or window menu does not open.
- **Only the trigger key is swallowed.** Modifiers always reach Windows, so Ctrl, Alt and Win never get stuck.
- **Hints follow your keys.** The tray tooltip, the home page and the "paste last" retry hint all show your shortcuts, not the defaults.

## Where it is stored

`%APPDATA%\Japr\settings.json`, under `"shortcuts"` (or `$JAPR_HOME\settings.json` when that variable is set):

```json
"shortcuts": {
  "dictate": "Ctrl+Win",
  "dictate_trigger": "Hold",
  "lock_hands_free": "Space",
  "hands_free": "",
  "hands_free_trigger": "Toggle",
  "command": "Ctrl+Alt+Win",
  "cancel": "Esc",
  "paste_last": "Alt+Shift+Z",
  "min_hold_ms": 250,
  "double_tap_ms": 400
}
```

Keys are written as names joined by `+`: `Ctrl`, `Alt`, `Shift`, `Win`, `LeftCtrl`/`RightCtrl` (and the same for the others), `A`–`Z`, `0`–`9`, `F1`–`F24`, `Space`, `Esc`, `CapsLock`, `Insert`, `Pause`, the media keys and the numpad keys. The full list is in `apps/windows/src/Japr.Core/Shortcuts.cs`.

## Limits

- Keys sent by other software (`SendInput`, AutoHotkey `Send`) are ignored on purpose, so the app's own pasting cannot trigger it. Map mouse buttons in their vendor software instead.
- `Fn` cannot be used. It never reaches Windows.
