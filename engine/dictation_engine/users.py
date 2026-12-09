"""Shared engines: one GPU box, many people, each with their own token, daily limit and private data.

Tokens are stored only as SHA-256 hashes. The owner token (ENGINE_TOKEN) has no limit and uses the main store.
"""
from __future__ import annotations

import hashlib
import hmac
import io
import json
import re
import secrets
import sqlite3
import threading
import time
import wave
from dataclasses import asdict, dataclass
from pathlib import Path

NAME_RE = re.compile(r"^[a-z0-9][a-z0-9_-]{0,31}$")
# Bytes per second used to estimate the length of compressed audio (Opus/MP3/M4A) we can't parse.
COMPRESSED_BYTES_PER_SECOND = 6000


def hash_token(token: str) -> str:
    return hashlib.sha256(token.encode()).hexdigest()


def audio_seconds(audio: bytes) -> float:
    """Exact length for WAV; an estimate for compressed formats."""
    try:
        with wave.open(io.BytesIO(audio)) as w:
            return w.getnframes() / float(w.getframerate())
    except (wave.Error, EOFError, ZeroDivisionError):
        return len(audio) / COMPRESSED_BYTES_PER_SECOND


def text_seconds(text: str) -> float:
    """Text-only requests count as if spoken at about 150 words a minute."""
    return len(text.split()) * 0.4


@dataclass
class User:
    name: str
    token_sha256: str
    daily_minutes: float = 60.0  # 0 means no limit
    enabled: bool = True
    created: float = 0.0


class QuotaExceeded(Exception):
    pass


class Users:
    """Users live in a JSON file the host can read and edit; usage lives in a small SQLite table."""

    def __init__(self, path: str | Path):
        self.path = Path(path)
        self._lock = threading.Lock()
        self._users: dict[str, User] = {}
        self._mtime = None
        self.path.parent.mkdir(parents=True, exist_ok=True)
        self._db = sqlite3.connect(str(self.path.with_suffix(".usage.db")), check_same_thread=False)
        self._db.execute("CREATE TABLE IF NOT EXISTS usage (name TEXT, day TEXT, seconds REAL, requests INTEGER,"
                         " PRIMARY KEY (name, day))")
        self._db.commit()
        self._load()

    def close(self) -> None:
        with self._lock:
            self._db.close()

    # --- file ---------------------------------------------------------------------------------
    def _load(self) -> None:
        if not self.path.exists():
            self._users, self._mtime = {}, None
            return
        mtime = self.path.stat().st_mtime
        if mtime == self._mtime:
            return
        data = json.loads(self.path.read_text(encoding="utf-8") or "{}")
        self._users = {u["name"]: User(**u) for u in data.get("users", [])}
        self._mtime = mtime

    def _save(self) -> None:
        data = {"users": [asdict(u) for u in sorted(self._users.values(), key=lambda u: u.name)]}
        tmp = self.path.with_suffix(".tmp")
        tmp.write_text(json.dumps(data, indent=2), encoding="utf-8")
        tmp.replace(self.path)
        self._mtime = self.path.stat().st_mtime

    def __len__(self) -> int:
        with self._lock:
            self._load()
            return len(self._users)

    # --- admin --------------------------------------------------------------------------------
    def add(self, name: str, daily_minutes: float = 60.0) -> str:
        if not NAME_RE.match(name):
            raise ValueError("name must be 1-32 chars: lowercase letters, digits, '-' or '_'")
        if daily_minutes < 0:
            raise ValueError("daily_minutes must be 0 (no limit) or more")
        with self._lock:
            self._load()
            if name in self._users:
                raise ValueError(f"user '{name}' already exists")
            token = "sd_" + secrets.token_urlsafe(32)
            self._users[name] = User(name, hash_token(token), daily_minutes, True, time.time())
            self._save()
            return token

    def reset_token(self, name: str) -> str:
        with self._lock:
            self._load()
            user = self._get(name)
            token = "sd_" + secrets.token_urlsafe(32)
            user.token_sha256 = hash_token(token)
            self._save()
            return token

    def update(self, name: str, daily_minutes: float | None = None, enabled: bool | None = None) -> User:
        with self._lock:
            self._load()
            user = self._get(name)
            if daily_minutes is not None:
                if daily_minutes < 0:
                    raise ValueError("daily_minutes must be 0 (no limit) or more")
                user.daily_minutes = daily_minutes
            if enabled is not None:
                user.enabled = enabled
            self._save()
            return user

    def remove(self, name: str) -> bool:
        with self._lock:
            self._load()
            if self._users.pop(name, None) is None:
                return False
            self._save()
            return True

    def list(self) -> list[dict]:
        with self._lock:
            self._load()
            users = list(self._users.values())
        return [{"name": u.name, "daily_minutes": u.daily_minutes, "enabled": u.enabled,
                 "used_minutes_today": round(self.used_seconds(u.name) / 60, 2)} for u in users]

    def _get(self, name: str) -> User:
        if name not in self._users:
            raise KeyError(f"no user '{name}'")
        return self._users[name]

    # --- requests -----------------------------------------------------------------------------
    def authenticate(self, token: str) -> User | None:
        if not token:
            return None
        digest = hash_token(token)
        with self._lock:
            self._load()
            users = list(self._users.values())
        match = None
        for u in users:  # check every user so timing doesn't reveal which hash matched
            if hmac.compare_digest(digest, u.token_sha256):
                match = u
        return match if match and match.enabled else None

    @staticmethod
    def _today() -> str:
        return time.strftime("%Y-%m-%d", time.gmtime())

    def used_seconds(self, name: str) -> float:
        with self._lock:
            row = self._db.execute("SELECT seconds FROM usage WHERE name=? AND day=?", (name, self._today())).fetchone()
        return row[0] if row else 0.0

    def check(self, user: User, seconds: float) -> None:
        if user.daily_minutes and self.used_seconds(user.name) + seconds > user.daily_minutes * 60:
            raise QuotaExceeded(f"daily limit of {user.daily_minutes:g} audio minutes reached; resets at 00:00 UTC")

    def record(self, user: User, seconds: float) -> None:
        with self._lock:
            self._db.execute("INSERT INTO usage VALUES (?, ?, ?, 1) ON CONFLICT(name, day) DO UPDATE SET "
                             "seconds = seconds + excluded.seconds, requests = requests + 1",
                             (user.name, self._today(), seconds))
            self._db.commit()


def invite(url: str, token: str) -> str:
    """One line a host can send: paste the URL and token into the app's Engine settings."""
    return f"{url.rstrip('/')}#token={token}"
