"""HTTP API used by the Windows, macOS and Android clients (and by OpenWhispr or other apps via the OpenAI route)."""
from __future__ import annotations

import hmac
import json
from contextlib import asynccontextmanager

from fastapi import Depends, FastAPI, File, Form, HTTPException, Request, UploadFile
from fastapi.responses import JSONResponse, PlainTextResponse
from pydantic import BaseModel

from . import __version__
from .config import Settings
from .pipeline import Context, Pipeline
from .store import Store
from .upstream import Upstream, UpstreamError
from .users import QuotaExceeded, User, Users, audio_seconds, text_seconds

MAX_AUDIO = 25 * 1024 * 1024


class CleanIn(BaseModel):
    text: str
    context: dict | None = None


class CommandIn(BaseModel):
    instruction: str
    context: dict | None = None


class TermIn(BaseModel):
    term: str


class SnippetIn(BaseModel):
    cue: str
    text: str


class StyleIn(BaseModel):
    category: str
    style: str


class LearnIn(BaseModel):
    original: str
    corrected: str


def _context(raw: str | None) -> Context:
    if not raw:
        return Context()
    try:
        data = json.loads(raw)
    except json.JSONDecodeError as e:
        raise HTTPException(400, f"context is not valid JSON: {e}") from e
    if not isinstance(data, dict):
        raise HTTPException(400, "context must be a JSON object")
    return Context.from_dict(data)


async def _read(file: UploadFile) -> bytes:
    data = await file.read(MAX_AUDIO + 1)
    if len(data) > MAX_AUDIO:
        raise HTTPException(413, "audio larger than 25 MB")
    if not data:
        raise HTTPException(400, "audio is empty")
    return data


class Caller:
    """Who is calling: the owner (user is None) or a shared-engine user with their own store."""

    def __init__(self, user: User | None, store: Store, pipe: Pipeline):
        self.user, self.store, self.pipe = user, store, pipe


def create_app(settings: Settings | None = None, store: Store | None = None,
               upstream: Upstream | None = None, users: Users | None = None) -> FastAPI:
    settings = settings or Settings.from_env()
    store = store or Store(settings.data_dir / "engine.db", settings.seed_dictionary)
    upstream = upstream or Upstream(settings)
    users = users if users is not None else Users(settings.users_file)
    pipe = Pipeline(settings, store, upstream)
    owner = Caller(None, store, pipe)
    callers: dict[str, Caller] = {}

    def caller_for(user: User) -> Caller:
        if user.name not in callers:
            s = Store(settings.data_dir / "users" / user.name / "engine.db", settings.seed_dictionary)
            callers[user.name] = Caller(user, s, Pipeline(settings, s, upstream))
        c = callers[user.name]
        c.user = user
        return c

    def auth(request: Request) -> Caller:
        given = request.headers.get("authorization", "").removeprefix("Bearer ").strip()
        if settings.token and hmac.compare_digest(given.encode(), settings.token.encode()):
            return owner
        user = users.authenticate(given)
        if user:
            return caller_for(user)
        if not settings.token and len(users) == 0:
            return owner  # no auth configured: localhost-only use
        raise HTTPException(401, "missing or wrong bearer token")

    async def metered(c: Caller, secs: float, run):
        if c.user:
            try:
                users.check(c.user, secs)
            except QuotaExceeded as e:
                raise HTTPException(429, str(e)) from e
        out = await run()
        if c.user:
            users.record(c.user, secs)
        return out

    def close_user_stores():
        for c in callers.values():
            c.store.close()
        callers.clear()

    @asynccontextmanager
    async def lifespan(_app):
        yield
        close_user_stores()

    app = FastAPI(title="Japr engine", version=__version__, lifespan=lifespan)
    app.state.pipeline = pipe
    app.state.users = users
    app.state.close_user_stores = close_user_stores

    @app.exception_handler(UpstreamError)
    async def upstream_failed(_req, exc: UpstreamError):
        return JSONResponse({"detail": str(exc)}, status_code=502)

    @app.exception_handler(ValueError)
    async def bad_value(_req, exc: ValueError):
        return JSONResponse({"detail": str(exc)}, status_code=400)

    @app.get("/health")
    async def health():
        return {"ok": True, "version": __version__, "stt": settings.stt_url, "llm": settings.llm_url,
                "auth": bool(settings.token) or len(users) > 0, "shared": len(users) > 0}

    @app.get("/v1/me")
    async def me(c: Caller = Depends(auth)):
        if c.user is None:
            return {"name": "owner", "daily_minutes": 0, "used_minutes_today": None}
        return {"name": c.user.name, "daily_minutes": c.user.daily_minutes,
                "used_minutes_today": round(users.used_seconds(c.user.name) / 60, 2)}

    @app.post("/v1/dictate")
    async def dictate(file: UploadFile = File(...), context: str | None = Form(None), c: Caller = Depends(auth)):
        audio, ctx = await _read(file), _context(context)
        res = await metered(c, audio_seconds(audio), lambda: c.pipe.dictate(audio, ctx, file.filename or "audio.wav"))
        return res.to_dict()

    @app.post("/v1/text/clean")
    async def clean(body: CleanIn, c: Caller = Depends(auth)):
        res = await metered(c, text_seconds(body.text),
                            lambda: c.pipe.clean(body.text, Context.from_dict(body.context), record=True))
        return res.to_dict()

    @app.post("/v1/command")
    async def command(file: UploadFile | None = File(None), instruction: str | None = Form(None),
                      context: str | None = Form(None), c: Caller = Depends(auth)):
        audio = await _read(file) if file is not None else None
        ctx = _context(context)
        if audio is None:
            return await metered(c, text_seconds(instruction or ""),
                                 lambda: c.pipe.command(ctx, instruction=instruction))
        return await metered(c, audio_seconds(audio), lambda: c.pipe.command(ctx, instruction=instruction, audio=audio))

    @app.post("/v1/command/text")
    async def command_text(body: CommandIn, c: Caller = Depends(auth)):
        return await metered(c, text_seconds(body.instruction),
                             lambda: c.pipe.command(Context.from_dict(body.context), instruction=body.instruction))

    # OpenAI-compatible: OpenWhispr (or any app with a custom transcription URL) points here and get cleaned text.
    @app.post("/v1/audio/transcriptions")
    async def openai_transcribe(file: UploadFile = File(...), model: str | None = Form(None),
                                language: str | None = Form(None), prompt: str | None = Form(None),
                                response_format: str | None = Form("json"), c: Caller = Depends(auth)):
        audio = await _read(file)
        res = await metered(c, audio_seconds(audio), lambda: c.pipe.dictate(audio, Context(language=language),
                                                             file.filename or "audio.wav"))
        if response_format == "text":
            return PlainTextResponse(res.text)
        return {"text": res.text}

    @app.get("/v1/dictionary")
    async def get_dictionary(c: Caller = Depends(auth)):
        return c.store.dictionary()

    @app.post("/v1/dictionary")
    async def add_term(body: TermIn, c: Caller = Depends(auth)):
        return {"added": c.store.add_term(body.term)}

    @app.delete("/v1/dictionary/{term}")
    async def del_term(term: str, c: Caller = Depends(auth)):
        return {"removed": c.store.remove_term(term)}

    @app.get("/v1/snippets")
    async def get_snippets(c: Caller = Depends(auth)):
        return c.store.snippets()

    @app.post("/v1/snippets")
    async def set_snippet(body: SnippetIn, c: Caller = Depends(auth)):
        c.store.set_snippet(body.cue, body.text)
        return {"ok": True}

    @app.delete("/v1/snippets/{cue}")
    async def del_snippet(cue: str, c: Caller = Depends(auth)):
        return {"removed": c.store.remove_snippet(cue)}

    @app.get("/v1/styles")
    async def get_styles(c: Caller = Depends(auth)):
        return c.store.styles()

    @app.put("/v1/styles")
    async def set_style(body: StyleIn, c: Caller = Depends(auth)):
        c.store.set_style(body.category, body.style)
        return c.store.styles()

    @app.get("/v1/history")
    async def history(q: str | None = None, limit: int = 50, c: Caller = Depends(auth)):
        return c.store.history(q, limit)

    @app.delete("/v1/history")
    async def clear_history(c: Caller = Depends(auth)):
        return {"deleted": c.store.clear_history()}

    @app.get("/v1/stats")
    async def stats(c: Caller = Depends(auth)):
        return c.store.stats()

    @app.post("/v1/learn")
    async def learn(body: LearnIn, c: Caller = Depends(auth)):
        return {"learned": c.pipe.learn(body.original, body.corrected)}

    return app


def main(argv: list[str] | None = None):
    import argparse

    p = argparse.ArgumentParser(prog="dictation-engine", description="Run the dictation engine or manage shared users")
    p.add_argument("--host", default="127.0.0.1")
    p.add_argument("--port", type=int, default=8080)
    sub = p.add_subparsers(dest="cmd")
    u = sub.add_parser("users", help="share this engine: add, list, limit, disable or remove people")
    us = u.add_subparsers(dest="action", required=True)
    a = us.add_parser("add", help="create a user and print their token and invite")
    a.add_argument("name")
    a.add_argument("--minutes", type=float, default=60.0, help="daily audio minutes (0 = no limit)")
    a.add_argument("--url", default=None, help="public engine URL for the invite line")
    us.add_parser("list")
    lim = us.add_parser("limit")
    lim.add_argument("name")
    lim.add_argument("minutes", type=float)
    for verb in ("disable", "enable", "remove", "reset-token"):
        us.add_parser(verb).add_argument("name")
    args = p.parse_args(argv)

    if args.cmd != "users":
        import uvicorn
        uvicorn.run(create_app(), host=args.host, port=args.port)
        return 0
    return _users_cli(args, Users(Settings.from_env().users_file))


def _users_cli(args, users: Users) -> int:
    import os

    from .users import invite
    try:
        if args.action == "add" or args.action == "reset-token":
            token = users.add(args.name, args.minutes) if args.action == "add" else users.reset_token(args.name)
            url = getattr(args, "url", None) or os.environ.get("PUBLIC_URL")
            print(f"user:   {args.name}\ntoken:  {token}   (shown once; only a hash is stored)")
            if url:
                print(f"invite: {invite(url, token)}")
        elif args.action == "list":
            print(json.dumps(users.list(), indent=2))
        elif args.action == "limit":
            users.update(args.name, daily_minutes=args.minutes)
        elif args.action in ("disable", "enable"):
            users.update(args.name, enabled=args.action == "enable")
        elif args.action == "remove":
            if not users.remove(args.name):
                raise KeyError(f"no user '{args.name}'")
    except (KeyError, ValueError) as e:
        print(f"error: {e.args[0] if e.args else e}")
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
