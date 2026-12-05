"""Windows dogfood client for the Japr engine.

Hold Ctrl+Win to dictate into the focused app; release to paste.
Hold Ctrl+Win+Alt for Command Mode (rewrites the selection, or drafts text).
Alt+Shift+Z pastes the last result again.

    pip install sounddevice pynput
    set ENGINE_URL=http://spark:8080  &  set ENGINE_TOKEN=...
    python dictation_client.py
"""
from __future__ import annotations

import ctypes
import io
import json
import os
import sys
import threading
import time
import urllib.request
import uuid
import wave
from ctypes import wintypes

SAMPLE_RATE = 16000
MIN_SECONDS = 0.3


def wav_bytes(pcm16: bytes, rate: int = SAMPLE_RATE) -> bytes:
    buf = io.BytesIO()
    with wave.open(buf, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(rate)
        w.writeframes(pcm16)
    return buf.getvalue()


def multipart(fields: dict[str, str], file_field: str, filename: str, data: bytes) -> tuple[bytes, str]:
    boundary = uuid.uuid4().hex
    out = io.BytesIO()
    for k, v in fields.items():
        out.write(f'--{boundary}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode())
    out.write(f'--{boundary}\r\nContent-Disposition: form-data; name="{file_field}"; filename="{filename}"\r\n'
              "Content-Type: audio/wav\r\n\r\n".encode())
    out.write(data)
    out.write(f"\r\n--{boundary}--\r\n".encode())
    return out.getvalue(), f"multipart/form-data; boundary={boundary}"


class Engine:
    def __init__(self, url: str, token: str | None):
        self.url, self.token = url.rstrip("/"), token

    def _send(self, path: str, body: bytes, ctype: str) -> dict:
        req = urllib.request.Request(self.url + path, data=body, method="POST", headers={"Content-Type": ctype})
        if self.token:
            req.add_header("Authorization", f"Bearer {self.token}")
        with urllib.request.urlopen(req, timeout=60) as r:
            return json.loads(r.read())

    def dictate(self, wav: bytes, context: dict) -> dict:
        body, ctype = multipart({"context": json.dumps(context)}, "file", "audio.wav", wav)
        return self._send("/v1/dictate", body, ctype)

    def command(self, wav: bytes, context: dict) -> dict:
        body, ctype = multipart({"context": json.dumps(context)}, "file", "command.wav", wav)
        return self._send("/v1/command", body, ctype)

    def learn(self, original: str, corrected: str) -> dict:
        return self._send("/v1/learn", json.dumps({"original": original, "corrected": corrected}).encode(),
                          "application/json")


# ---- Win32 helpers -------------------------------------------------------------------------
if sys.platform == "win32":
    user32 = ctypes.WinDLL("user32", use_last_error=True)
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    user32.GetForegroundWindow.restype = wintypes.HWND
    user32.GetClipboardData.restype = wintypes.HANDLE
    user32.SetClipboardData.argtypes = (wintypes.UINT, wintypes.HANDLE)
    user32.SetClipboardData.restype = wintypes.HANDLE
    kernel32.GlobalAlloc.restype = wintypes.HGLOBAL
    kernel32.GlobalLock.argtypes = (wintypes.HGLOBAL,)
    kernel32.GlobalLock.restype = ctypes.c_void_p
    kernel32.GlobalUnlock.argtypes = (wintypes.HGLOBAL,)
    kernel32.OpenProcess.restype = wintypes.HANDLE
CF_UNICODETEXT = 13


def foreground_context() -> dict:
    hwnd = user32.GetForegroundWindow()
    title = ctypes.create_unicode_buffer(512)
    user32.GetWindowTextW(hwnd, title, 512)
    pid = wintypes.DWORD()
    user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    exe = ""
    h = kernel32.OpenProcess(0x1000, False, pid.value)  # PROCESS_QUERY_LIMITED_INFORMATION
    if h:
        buf, size = ctypes.create_unicode_buffer(1024), wintypes.DWORD(1024)
        if kernel32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(size)):
            exe = os.path.basename(buf.value)
        kernel32.CloseHandle(h)
    return {"app": exe, "title": title.value}


def _open_clipboard() -> bool:
    for _ in range(10):
        if user32.OpenClipboard(None):
            return True
        time.sleep(0.02)
    return False


def get_clipboard() -> str | None:
    if not _open_clipboard():
        return None
    try:
        h = user32.GetClipboardData(CF_UNICODETEXT)
        if not h:
            return None
        p = kernel32.GlobalLock(h)
        try:
            return ctypes.wstring_at(p)
        finally:
            kernel32.GlobalUnlock(h)
    finally:
        user32.CloseClipboard()


def set_clipboard(text: str) -> None:
    data = ctypes.create_unicode_buffer(text)
    size = ctypes.sizeof(data)
    h = kernel32.GlobalAlloc(0x0002, size)  # GMEM_MOVEABLE
    p = kernel32.GlobalLock(h)
    ctypes.memmove(p, data, size)
    kernel32.GlobalUnlock(h)
    if not _open_clipboard():
        raise RuntimeError("clipboard busy")
    try:
        user32.EmptyClipboard()
        user32.SetClipboardData(CF_UNICODETEXT, h)
    finally:
        user32.CloseClipboard()


# ---- App -----------------------------------------------------------------------------------
class Client:
    def __init__(self, engine: Engine):
        import sounddevice as sd
        from pynput import keyboard

        self.sd, self.kb = sd, keyboard
        self.keys = keyboard.Controller()
        self.engine = engine
        self.frames: list[bytes] = []
        self.stream = None
        self.mode: str | None = None
        self.pressed: set = set()
        self.last = ""
        self.lock = threading.Lock()

    # recording
    def _start(self, mode: str):
        with self.lock:
            if self.stream:
                return
            self.mode, self.frames = mode, []
            self.ctx = foreground_context()
            if mode == "command":
                self.ctx["selected_text"] = self._copy_selection()
            self.stream = self.sd.RawInputStream(samplerate=SAMPLE_RATE, channels=1, dtype="int16",
                                                 callback=lambda d, *_: self.frames.append(bytes(d)))
            self.stream.start()
            print(f"\u25cf {mode} \u2192 {self.ctx['app']}", flush=True)

    def _stop(self):
        with self.lock:
            if not self.stream:
                return
            self.stream.stop()
            self.stream.close()
            self.stream, mode, ctx = None, self.mode, self.ctx
            pcm = b"".join(self.frames)
        if len(pcm) < SAMPLE_RATE * 2 * MIN_SECONDS:
            print("  (too short, ignored)")
            return
        threading.Thread(target=self._process, args=(mode, ctx, wav_bytes(pcm)), daemon=True).start()

    def _process(self, mode: str, ctx: dict, wav: bytes):
        t0 = time.perf_counter()
        try:
            res = self.engine.command(wav, ctx) if mode == "command" else self.engine.dictate(wav, ctx)
        except Exception as e:  # noqa: BLE001 - surface any network/HTTP failure to the user
            print(f"  engine error: {e}", flush=True)
            return
        text = res.get("text", "")
        print(f"  {time.perf_counter() - t0:.2f}s  {text!r}", flush=True)
        if text:
            self.last = text
            self.paste(text)
        if res.get("action") == "enter":
            self._tap(self.kb.Key.enter)

    # output
    def _tap(self, key):
        self.keys.press(key)
        self.keys.release(key)

    def _chord(self, mod, char):
        with self.keys.pressed(mod):
            self._tap(char)

    def _copy_selection(self) -> str:
        before = get_clipboard()
        set_clipboard("")
        self._release_modifiers()
        self._chord(self.kb.Key.ctrl, "c")
        time.sleep(0.12)
        selected = get_clipboard() or ""
        if before is not None:
            set_clipboard(before)
        return selected

    def paste(self, text: str):
        before = get_clipboard()
        set_clipboard(text)
        self._release_modifiers()
        self._chord(self.kb.Key.ctrl, "v")
        time.sleep(0.15)
        if before is not None:
            set_clipboard(before)

    def _release_modifiers(self):
        K = self.kb.Key
        for k in (K.cmd, K.cmd_l, K.cmd_r, K.alt_l, K.alt_r, K.shift, K.ctrl_l, K.ctrl_r):
            self.keys.release(k)

    # hotkeys
    def _norm(self, key):
        K = self.kb.Key
        return {K.ctrl_l: "ctrl", K.ctrl_r: "ctrl", K.cmd: "win", K.cmd_l: "win", K.cmd_r: "win",
                K.alt_l: "alt", K.alt_r: "alt", K.alt_gr: "alt", K.shift: "shift", K.shift_r: "shift"}.get(
            key, getattr(key, "char", None) and key.char.lower())

    def on_press(self, key):
        k = self._norm(key)
        if not k:
            return
        self.pressed.add(k)
        if {"alt", "shift", "z"} <= self.pressed and self.last:
            threading.Thread(target=self.paste, args=(self.last,), daemon=True).start()
        elif {"ctrl", "win", "alt"} <= self.pressed:
            self._start("command")
        elif {"ctrl", "win"} <= self.pressed and "alt" not in self.pressed:
            threading.Timer(0.15, lambda: {"ctrl", "win"} <= self.pressed and "alt" not in self.pressed
                            and self._start("dictate")).start()

    def on_release(self, key):
        k = self._norm(key)
        self.pressed.discard(k)
        if k in ("ctrl", "win") and self.stream:
            self._stop()

    def run(self):
        print("Ready. Hold Ctrl+Win to dictate, Ctrl+Win+Alt for Command Mode, Alt+Shift+Z to re-paste. Ctrl+C quits.")
        with self.kb.Listener(on_press=self.on_press, on_release=self.on_release) as listener:
            listener.join()


def main():
    url = os.environ.get("ENGINE_URL", "http://127.0.0.1:8080")
    engine = Engine(url, os.environ.get("ENGINE_TOKEN"))
    try:
        with urllib.request.urlopen(url.rstrip("/") + "/health", timeout=5) as r:
            print("engine:", json.loads(r.read()))
    except OSError as e:
        sys.exit(f"cannot reach engine at {url}: {e}")
    Client(engine).run()


if __name__ == "__main__":
    main()
