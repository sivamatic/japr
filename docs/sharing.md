# Share your engine for free

If you run a Japr server, you can give friends, family or a team free dictation. Each person gets:

- their own token (only a SHA-256 hash is stored on the engine)
- a daily limit in minutes of speech (`0` means no limit)
- a private dictionary, snippets, styles and history, stored in `/data/users/<name>/` in the `engine-data` Docker volume on a home server, or `~/.dictation-engine/users/<name>/` on a DGX Spark

You keep the owner token (`ENGINE_TOKEN`), which has no limit and sees only your own data.

## 1. Invite someone

Run on the engine machine. On a home server, from the `japr-server` folder:

```bash
docker compose -f docker-compose.yml exec engine dictation-engine users add priya --minutes 60
```

On a DGX Spark, from a git clone (`git clone https://github.com/sivamatic/japr`) after `spark/setup-spark.sh` has set up the engine:

```bash
./spark/share.sh add priya --minutes 60
```

It prints the token and an invite line, for example `https://dictation.example.com#token=sd_...` (the invite needs `PUBLIC_URL` in `server/.env` or `PUBLIC_HOSTNAME` in `spark/.env`). Send it privately.
The token is shown once. If it is lost, issue a new one with `reset-token` (below).

## 2. They connect

In the Windows app, open **Settings > Connection**, paste the whole line into **Engine URL** and select **Save and test**.
The app splits out the token and shows something like `as priya · 3.3 of 60 min used today`.

## 3. Manage people

On a home server, replace `./spark/share.sh` with `docker compose -f docker-compose.yml exec engine dictation-engine users`.

| Command | What it does |
| --- | --- |
| `./spark/share.sh list` | Everyone, their limit and today's usage |
| `./spark/share.sh limit priya 120` | Change the daily limit |
| `./spark/share.sh disable priya` / `enable priya` | Pause or restore access |
| `./spark/share.sh reset-token priya` | Issue a new token; the old one stops working |
| `./spark/share.sh remove priya` | Delete access. Their data folder stays until you delete it. |

Changes apply right away; no restart needed. Usage resets at midnight UTC.

## How the limit is counted

- Audio: seconds of speech sent (exact for WAV).
- Text-only requests: about 0.4 seconds per word.
- Over the limit, the engine answers `429` and the app shows "Daily limit reached on this shared engine."

## Privacy and trust

- **The host can technically see what you dictate.** Their GPU runs the models. Only join engines run by people
  you trust, and tell the people you invite what you store. History text is kept by default; set `HISTORY_ENABLED=0` in
  `server/.env` (home server) or `spark/.env` (DGX Spark) to keep only timings and word counts. Each person can clear their own history at any time.
- People you invite cannot see each other's data or yours.
- Put the engine behind the Cloudflare Tunnel, not an open port. Consider a Cloudflare rate-limiting rule on
  `/v1/*` as a second guard.

## Why not a shared key in the app?

A key shipped in a public app gets extracted and abused within days, and someone has to pay for it.
Shared engines keep the project free: people who own a GPU choose to share it. See ADR-10 in
[decisions.md](decisions.md).
