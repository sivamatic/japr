from __future__ import annotations

import os
from dataclasses import dataclass, field
from pathlib import Path

from . import prompts

REPO_ROOT = Path(__file__).resolve().parents[2]


def _env(name: str, default=None):
    value = os.environ.get(name)
    return value if value not in (None, "") else default


@dataclass
class Settings:
    stt_url: str = "http://localhost:8010/v1"
    stt_model: str = "parakeet-tdt-0.6b-v3"
    stt_key: str | None = None
    llm_url: str = "http://localhost:8000/v1"
    llm_model: str = "cleanup"
    llm_key: str | None = None
    # "japr" (long prompt, any general model) or "openwhispr" (OpenWhispr clean-up models). Empty: from llm_model.
    llm_prompt_shape: str = ""
    # Bearer token clients must send. None disables auth (only for localhost use).
    token: str | None = None
    data_dir: Path = field(default_factory=lambda: Path.home() / ".dictation-engine")
    prompt_path: Path = REPO_ROOT / "prompts" / "cleanup-system-prompt.txt"
    seed_dictionary: Path = REPO_ROOT / "prompts" / "dictionary.txt"
    # Utterances this short skip the LLM ("thanks", "sounds good") to save ~0.5 s.
    passthrough_words: int = 2
    history_enabled: bool = True
    # Shared-engine users (tokens hashed). Defaults to <data_dir>/users.json.
    users_file: Path | None = None
    timeout: float = 60.0

    @classmethod
    def from_env(cls) -> Settings:
        s = cls()
        s.stt_url = _env("STT_URL", s.stt_url)
        s.stt_model = _env("STT_MODEL", s.stt_model)
        s.stt_key = _env("STT_API_KEY", s.stt_key)
        s.llm_url = _env("LLM_URL", s.llm_url)
        s.llm_model = _env("LLM_MODEL", s.llm_model)
        s.llm_key = _env("LLM_API_KEY", s.llm_key)
        s.llm_prompt_shape = _env("LLM_PROMPT_SHAPE", s.llm_prompt_shape).lower()
        s.token = _env("ENGINE_TOKEN", s.token)
        s.data_dir = Path(_env("ENGINE_DATA_DIR", s.data_dir))
        s.passthrough_words = int(_env("PASSTHROUGH_WORDS", s.passthrough_words))
        s.history_enabled = _env("HISTORY_ENABLED", "1") not in ("0", "false", "no")
        s.users_file = Path(_env("ENGINE_USERS_FILE", s.data_dir / "users.json"))
        return s

    @property
    def openwhispr(self) -> bool:
        if self.llm_prompt_shape:
            return self.llm_prompt_shape == "openwhispr"
        return prompts.is_openwhispr(self.llm_model)

    def __post_init__(self):
        if self.users_file is None:
            self.users_file = Path(self.data_dir) / "users.json"
