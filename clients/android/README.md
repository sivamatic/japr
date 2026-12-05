# Android app, phase P2

Wispr's Android app is a floating "Flow Bubble" that works next to your normal keyboard. We copy that design.

## Design

| Piece | Android API | Job |
| --- | --- | --- |
| Floating bubble | `SYSTEM_ALERT_WINDOW` overlay | Tap or hold to dictate; drag anywhere |
| Recorder | Foreground service, type `microphone` | 16 kHz mono capture while the bubble is active |
| Context + insert | `AccessibilityService` | Reads the focused app package and field text; inserts with `ACTION_SET_TEXT` (or paste via `ACTION_PASTE`) |
| Learn from edits | `AccessibilityService` text-change events | Field changed shortly after insert → `POST /v1/learn` |
| Settings | Jetpack Compose | Engine URL + token, dictionary, snippets, styles, history |
| Network | Tailscale on the phone | Reach the Spark from anywhere, no open ports |
| Optional keyboard | `InputMethodService` | Mic key for apps where accessibility insert fails |
| Offline fallback (P3) | sherpa-onnx with Parakeet on the device | Works without the Spark |

Stack: Kotlin, Jetpack Compose, OkHttp. minSdk 29.

## Flow

1. Tap the bubble. The service starts recording and reads the focused package (for example `com.whatsapp`) and field text.
2. Tap again. It posts the WAV and `{"app": "com.whatsapp", "field_text": "..."}` to `/v1/dictate`.
3. The engine returns text in the `very_casual` style. The service inserts it, and presses send if the action is `enter`.

## Permissions the user grants once

- Microphone.
- Display over other apps (for the bubble).
- Accessibility service (to read the app and insert text). This is the sensitive one; sideload or use F-Droid, since the Play Store restricts accessibility use.

## Prerequisites (missing on this laptop today)

- JDK 17 and Android Studio (or Gradle). Set `ANDROID_HOME` to your SDK and check that `adb devices` works.

## Done when

- Dictating into WhatsApp, Gmail and Teams works with the right style for each.
- p95 ≤ 2 s over Tailscale on mobile data.
- Command Mode works on selected text.
