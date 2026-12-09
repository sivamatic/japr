"""Map the app the user is typing into to a writing category (Wispr-style context awareness)."""
from __future__ import annotations

import re

CATEGORIES = ("email", "work_messaging", "personal_messaging", "code", "document", "other")

_APPS = {
    "email": {"outlook", "olk", "thunderbird", "mail", "superhuman", "spark",
              "com.google.android.gm", "com.microsoft.office.outlook"},
    "work_messaging": {"teams", "ms-teams", "msteams", "slack", "webex", "zoom",
                       "com.microsoft.teams", "com.slack"},
    "personal_messaging": {"whatsapp", "telegram", "signal", "messages", "discord", "messenger",
                           "com.whatsapp", "org.telegram.messenger", "org.thoughtcrime.securesms",
                           "com.google.android.apps.messaging", "com.discord"},
    "code": {"code", "cursor", "windsurf", "zed", "devenv", "idea64", "pycharm64", "rider64",
             "windowsterminal", "wt", "powershell", "pwsh", "cmd", "conhost", "iterm2", "terminal",
             "warp", "ghostty", "alacritty", "sublime_text", "xcode", "android studio", "studio64"},
    "document": {"winword", "word", "notion", "obsidian", "onenote", "pages", "evernote",
                 "com.microsoft.office.word", "notion.id", "md.obsidian"},
}

_URLS = [
    (re.compile(r"mail\.google\.|outlook\.(live|office|office365)\.com|mail\.yahoo\."), "email"),
    (re.compile(r"app\.slack\.com|teams\.(microsoft|live)\.com"), "work_messaging"),
    (re.compile(r"web\.whatsapp\.com|messenger\.com|web\.telegram\.org|discord\.com"), "personal_messaging"),
    (re.compile(r"github\.com|gitlab\.|dev\.azure\.com|vscode\.dev|codespaces"), "code"),
    (re.compile(r"docs\.google\.com|notion\.so|office\.com|sharepoint\.com|loop\.microsoft"), "document"),
]

_BROWSERS = {"chrome", "msedge", "firefox", "brave", "arc", "safari", "opera", "vivaldi",
             "com.android.chrome", "org.mozilla.firefox"}


def normalise_app(app: str | None) -> str:
    if not app:
        return ""
    name = app.strip().replace("\\", "/").rsplit("/", 1)[-1].lower()
    return name[:-4] if name.endswith(".exe") or name.endswith(".app") else name


def categorize(app: str | None = None, title: str | None = None, url: str | None = None) -> str:
    name = normalise_app(app)
    for category, names in _APPS.items():
        if name in names:
            return category
    # Browsers: use the URL, else the window title (e.g. "Inbox - Gmail - Google Chrome").
    haystack = (url or "").lower()
    if not haystack and (name in _BROWSERS or not name):
        haystack = (title or "").lower()
    for pattern, category in _URLS:
        if pattern.search(haystack):
            return category
    if title and name in _BROWSERS:
        t = title.lower()
        if "gmail" in t or "outlook" in t:
            return "email"
        if "slack" in t or "teams" in t:
            return "work_messaging"
        if "whatsapp" in t:
            return "personal_messaging"
    return "other"
