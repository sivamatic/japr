"""The dictation pipeline: speech-to-text, snippets, LLM clean-up, voice actions, history and learning."""
from __future__ import annotations

import re
from dataclasses import asdict, dataclass, field

from . import prompts
from .config import Settings
from .context import categorize, normalise_app
from .store import Store
from .upstream import Upstream

_ENTER = re.compile(r"[\s,.;:!?]*\bpress (enter|return|send)[\s.!?]*$", re.I)
_PH = re.compile(r"\u27e6S(\d+)\u27e7")


@dataclass
class Context:
    app: str = ""
    title: str = ""
    url: str = ""
    field_text: str = ""
    selected_text: str = ""
    language: str | None = None
    style: str | None = None  # per-request override

    @classmethod
    def from_dict(cls, d: dict | None) -> Context:
        d = d or {}
        return cls(**{k: (d.get(k) or ("" if k not in ("language", "style") else None))
                      for k in cls.__dataclass_fields__})


@dataclass
class Result:
    text: str
    raw: str
    category: str
    style: str
    action: str | None = None  # "enter" when the user said "press enter"
    stt_ms: float = 0.0
    llm_ms: float = 0.0
    used_llm: bool = False
    snippets: list[str] = field(default_factory=list)

    def to_dict(self) -> dict:
        return asdict(self)


def split_enter(text: str) -> tuple[str, bool]:
    m = _ENTER.search(text)
    return (text[: m.start()].rstrip(), True) if m else (text, False)


def expand_snippets(text: str, snippets: dict[str, str]) -> tuple[str, list[str]]:
    """Replace spoken cues with placeholders ⟦S1⟧…, longest cue first. Returns (text, bodies)."""
    bodies: list[str] = []
    for cue in sorted(snippets, key=len, reverse=True):
        words = r"[\s,]+".join(re.escape(w) for w in cue.split())
        pattern = re.compile(rf"(?<!\w){words}(?!\w)", re.I)

        def sub(_m, body=snippets[cue]):
            bodies.append(body)
            return f"\u27e6S{len(bodies)}\u27e7"

        text = pattern.sub(sub, text)
    return text, bodies


def restore_snippets(text: str, bodies: list[str]) -> str:
    seen: set[int] = set()

    def sub(m):
        i = int(m.group(1))
        if 1 <= i <= len(bodies):
            seen.add(i)
            return bodies[i - 1]
        return ""

    text = _PH.sub(sub, text)
    missing = [bodies[i - 1] for i in range(1, len(bodies) + 1) if i not in seen]
    return (text.rstrip() + " " + " ".join(missing)).strip() if missing else text


def repair_placeholders(text: str, count: int) -> str:
    """Small models sometimes write S1 for the ⟦S1⟧ placeholder. Put the brackets back so the snippet is restored."""
    if not count:
        return text
    present = {int(m.group(1)) for m in _PH.finditer(text)}

    def sub(m):
        i = int(m.group(1))
        if 1 <= i <= count and i not in present:
            present.add(i)
            return f"\u27e6S{i}\u27e7"
        return m.group(0)

    return re.sub(r"(?<![\w\u27e6])S(\d+)(?![\w\u27e7])", sub, text)


def simple_format(text: str, style: str) -> str:
    text = re.sub(r"\b(um+|uh+|erm|hmm)\b[,.]?\s*", "", text, flags=re.I).strip(" ,")
    if not text:
        return ""
    if style == "code":
        return text
    if style == "very_casual":
        return text.rstrip(".")
    text = text[0].upper() + text[1:]
    return text if text[-1] in ".!?\u27e7" else text + "."


def learn_terms(original: str, corrected: str) -> list[str]:
    """Words the user typed into a correction that the engine had not produced: names, acronyms, products."""
    before = {w.lower() for w in re.findall(r"[\w'.-]+", original)}
    found: list[str] = []
    for w in re.findall(r"[A-Za-z][\w'.-]*\w|[A-Za-z]", corrected):
        if w.lower() in before or len(w) < 2:
            continue
        if any(c.isupper() for c in w[1:]) or any(c.isdigit() for c in w) or w[0].isupper():
            if w not in found:
                found.append(w)
    return found[:5]


class Pipeline:
    def __init__(self, settings: Settings, store: Store, upstream: Upstream):
        self.s, self.store, self.up = settings, store, upstream
        self.base_prompt = prompts.load_base_prompt(settings.prompt_path)

    async def dictate(self, audio: bytes, ctx: Context, filename: str = "audio.wav") -> Result:
        raw, stt_ms = await self.up.transcribe(audio, filename, ctx.language)
        res = await self.clean(raw, ctx)
        res.stt_ms = stt_ms
        self._record("dictation", ctx, res)
        return res

    async def clean(self, raw: str, ctx: Context, record: bool = False) -> Result:
        category = categorize(ctx.app, ctx.title, ctx.url)
        style = ctx.style or self.store.style_for(category)
        text, enter = split_enter(raw.strip())
        res = Result(text="", raw=raw, category=category, style=style, action="enter" if enter else None)
        marked, bodies = expand_snippets(text, self.store.snippets())
        res.snippets = bodies
        if bodies and not _PH.sub("", marked).strip(" ,.!?"):
            res.text = "".join(bodies)
        elif len(marked.split()) <= self.s.passthrough_words:
            res.text = restore_snippets(simple_format(marked, style), bodies)
        else:
            # Code keeps the Japr prompt: OpenWhispr's models don't know the spoken-casing rules ("camel case user id").
            if self.s.openwhispr and style != "code":
                msgs = prompts.openwhispr_messages(marked, style, category, self.store.terms(), ctx.language)
            else:
                system = prompts.dictation_prompt(self.base_prompt, style, category, normalise_app(ctx.app),
                                                  self.store.terms(), ctx.field_text)
                msgs = [{"role": "system", "content": system}, {"role": "user", "content": marked}]
            out, res.llm_ms = await self.up.chat(msgs)
            if self.s.openwhispr:
                out = repair_placeholders(out, len(bodies))
            res.used_llm = True
            res.text = restore_snippets(out or simple_format(marked, style), bodies)
        if record:
            self._record("text", ctx, res)
        return res

    async def command(self, ctx: Context, instruction: str | None = None, audio: bytes | None = None) -> dict:
        if self.s.openwhispr:
            raise ValueError("Commands need a general model. The OpenWhispr clean-up model only tidies dictation.")
        stt_ms = 0.0
        if audio is not None:
            instruction, stt_ms = await self.up.transcribe(audio, "command.wav", ctx.language)
        if not instruction or not instruction.strip():
            raise ValueError("instruction is empty")
        msgs = prompts.command_messages(instruction.strip(), ctx.selected_text, ctx.field_text, self.store.terms())
        out, llm_ms = await self.up.chat(msgs, max_tokens=2048)
        res = Result(text=out, raw=instruction, category=categorize(ctx.app, ctx.title, ctx.url), style="command",
                     stt_ms=stt_ms, llm_ms=llm_ms, used_llm=True)
        self._record("command", ctx, res)
        return {**res.to_dict(), "replace_selection": bool(ctx.selected_text)}

    def learn(self, original: str, corrected: str) -> list[str]:
        return [t for t in learn_terms(original, corrected) if self.store.add_term(t, "learned")]

    def _record(self, kind: str, ctx: Context, res: Result) -> None:
        if res.text:
            self.store.add_history(kind, normalise_app(ctx.app), res.category, res.raw, res.text,
                                   res.stt_ms, res.llm_ms, keep_text=self.s.history_enabled)
