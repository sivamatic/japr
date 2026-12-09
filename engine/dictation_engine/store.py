"""SQLite store for the user's dictionary, snippets, styles and history."""
from __future__ import annotations

import sqlite3
import threading
import time
from pathlib import Path

from .context import CATEGORIES

STYLES = ("formal", "casual", "very_casual", "excited", "code")
DEFAULT_STYLES = {
    "email": "formal",
    "work_messaging": "casual",
    "personal_messaging": "very_casual",
    "code": "code",
    "document": "formal",
    "other": "casual",
}

_SCHEMA = """
CREATE TABLE IF NOT EXISTS dictionary (term TEXT PRIMARY KEY, source TEXT NOT NULL, created REAL NOT NULL);
CREATE TABLE IF NOT EXISTS snippets (cue TEXT PRIMARY KEY, body TEXT NOT NULL, created REAL NOT NULL);
CREATE TABLE IF NOT EXISTS styles (category TEXT PRIMARY KEY, style TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS history (
  id INTEGER PRIMARY KEY AUTOINCREMENT, ts REAL NOT NULL, kind TEXT NOT NULL, app TEXT, category TEXT,
  raw TEXT, clean TEXT, words INTEGER NOT NULL, stt_ms REAL, llm_ms REAL);
CREATE INDEX IF NOT EXISTS history_ts ON history(ts);
"""


class Store:
    def __init__(self, path: str | Path, seed_dictionary: Path | None = None):
        self.path = str(path)
        if self.path != ":memory:":
            Path(self.path).parent.mkdir(parents=True, exist_ok=True)
        self._db = sqlite3.connect(self.path, check_same_thread=False)
        self._db.row_factory = sqlite3.Row
        self._lock = threading.Lock()
        with self._lock:
            self._db.executescript(_SCHEMA)
            fresh = self._db.execute("SELECT COUNT(*) FROM styles").fetchone()[0] == 0
            if fresh:
                self._db.executemany("INSERT INTO styles VALUES (?, ?)", DEFAULT_STYLES.items())
            self._db.commit()
        if fresh and seed_dictionary and Path(seed_dictionary).exists():
            for line in Path(seed_dictionary).read_text(encoding="utf-8").splitlines():
                if line.strip() and not line.lstrip().startswith("#"):
                    self.add_term(line.strip(), "seed")

    def close(self) -> None:
        with self._lock:
            self._db.close()

    def _exec(self, sql: str, params=()):
        with self._lock:
            cur = self._db.execute(sql, params)
            self._db.commit()
            return cur

    def _all(self, sql: str, params=()):
        with self._lock:
            return [dict(r) for r in self._db.execute(sql, params).fetchall()]

    # dictionary
    def terms(self) -> list[str]:
        return [r["term"] for r in self._all("SELECT term FROM dictionary ORDER BY term COLLATE NOCASE")]

    def dictionary(self) -> list[dict]:
        return self._all("SELECT term, source FROM dictionary ORDER BY term COLLATE NOCASE")

    def add_term(self, term: str, source: str = "manual") -> bool:
        term = term.strip()
        if not term or len(term) > 80:
            return False
        cur = self._exec("INSERT OR IGNORE INTO dictionary VALUES (?, ?, ?)", (term, source, time.time()))
        return cur.rowcount == 1

    def remove_term(self, term: str) -> bool:
        return self._exec("DELETE FROM dictionary WHERE term = ?", (term,)).rowcount == 1

    # snippets
    def snippets(self) -> dict[str, str]:
        return {r["cue"]: r["body"] for r in self._all("SELECT cue, body FROM snippets ORDER BY cue")}

    def set_snippet(self, cue: str, body: str) -> None:
        cue = " ".join(cue.lower().split())
        if not cue or not body:
            raise ValueError("cue and body are required")
        self._exec("INSERT OR REPLACE INTO snippets VALUES (?, ?, ?)", (cue, body, time.time()))

    def remove_snippet(self, cue: str) -> bool:
        return self._exec("DELETE FROM snippets WHERE cue = ?", (" ".join(cue.lower().split()),)).rowcount == 1

    # styles
    def styles(self) -> dict[str, str]:
        return {r["category"]: r["style"] for r in self._all("SELECT category, style FROM styles")}

    def style_for(self, category: str) -> str:
        return self.styles().get(category, "casual")

    def set_style(self, category: str, style: str) -> None:
        if category not in CATEGORIES or style not in STYLES:
            raise ValueError(f"category must be one of {CATEGORIES}, style one of {STYLES}")
        self._exec("INSERT OR REPLACE INTO styles VALUES (?, ?)", (category, style))

    # history
    def add_history(self, kind: str, app: str, category: str, raw: str, clean: str,
                    stt_ms: float, llm_ms: float, keep_text: bool = True) -> None:
        self._exec(
            "INSERT INTO history (ts, kind, app, category, raw, clean, words, stt_ms, llm_ms)"
            " VALUES (?,?,?,?,?,?,?,?,?)",
            (time.time(), kind, app, category, raw if keep_text else None, clean if keep_text else None,
             len(clean.split()), stt_ms, llm_ms),
        )

    def history(self, query: str | None = None, limit: int = 50) -> list[dict]:
        limit = max(1, min(int(limit), 500))
        if query:
            like = f"%{query}%"
            return self._all("SELECT * FROM history WHERE clean LIKE ? OR raw LIKE ? ORDER BY id DESC LIMIT ?",
                             (like, like, limit))
        return self._all("SELECT * FROM history ORDER BY id DESC LIMIT ?", (limit,))

    def clear_history(self) -> int:
        return self._exec("DELETE FROM history").rowcount

    def stats(self) -> dict:
        totals = self._all("SELECT COUNT(*) AS dictations, COALESCE(SUM(words),0) AS words, "
                           "AVG(stt_ms) AS avg_stt_ms, AVG(llm_ms) AS avg_llm_ms FROM history")[0]
        top = self._all("SELECT app, COUNT(*) AS n FROM history WHERE app != '' GROUP BY app ORDER BY n DESC LIMIT 5")
        totals["top_apps"] = top
        return totals
