# Desktop app (Windows + macOS), phase P1

> **Superseded for Windows (29 Nov 2026):** the Windows app is now native WPF in [`apps/windows`](../../apps/windows/README.md). See ADR-7 in `docs/decisions.md`. This plan stays as input for the macOS decision.

## Decision

Fork **Handy** (github.com/cjpais/Handy, MIT, Tauri 2 + Rust + React, about 12k stars) and add an "Engine" mode.

| Option | Verdict | Why |
| --- | --- | --- |
| **Fork Handy** | **Use** | Already solves global hotkeys, audio capture, paste, tray app and installers on Windows, macOS and Linux. Small native binary. MIT. |
| Fork OpenWhispr | No | Electron (heavy), open-core, and a large surface (meetings, notes, agent) we'd have to carry. |
| Build from scratch | No | Weeks of platform plumbing that Handy has already debugged. |

## What we add to the fork

| # | Change | Platform API |
| --- | --- | --- |
| 1 | Engine settings: URL + token; send audio to `POST /v1/dictate` instead of local Whisper/Parakeet | Rust `reqwest` |
| 2 | Context: foreground app, window title, browser URL | Windows: UI Automation · macOS: `NSWorkspace` + Accessibility (AXFocusedUIElement) |
| 3 | Field text (last ~600 chars) for name spelling | Windows: UIA `TextPattern` · macOS: `AXValue` |
| 4 | Command Mode hotkey (selection → `/v1/command`) | Copy selection, then replace it |
| 5 | Hands-free mode (double-press locks) | Hotkey state machine |
| 6 | "Press enter" action | Simulated Enter key |
| 7 | Learn from edits: re-read the field ~10 s after pasting; if the user changed words, call `/v1/learn` | UIA / AX |
| 8 | Settings pages: dictionary, snippets, styles, history search | React, calling the engine REST API |
| 9 | Offline fallback: keep Handy's local Parakeet when the engine is unreachable | Existing Handy code |

## Prerequisites (missing on this laptop today)

- Rust: `winget install Rustlang.Rustup`, then `rustup default stable`.
- Windows: Visual Studio Build Tools with the C++ workload; WebView2 (already on Windows 11).
- macOS: Xcode command-line tools; build and sign on a Mac.

## Done when

- Same keys and behaviour as `clients/windows/dictation_client.py`, plus rows 2, 3, 5, 7 and 8 above.
- p95 from key release to pasted text ≤ 1.5 s on the LAN.
- Signed installers: `.msi` (Windows) and `.dmg` (macOS).
