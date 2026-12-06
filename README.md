# ShaadiLens

Self-hosted, free, AI wedding photo sharing. Guests scan a QR code, take one selfie, and see only the photos they're in.
Runs entirely on one machine with Docker Compose — no paid APIs, no cloud AI.

> **Privacy note:** face embeddings are biometric data. This app is meant for a private family event:
> guests give explicit consent, can delete their data at any time, and data is purged when the event expires.

**In one line:** face search from a selfie, QR guest links, AI culling (blurry / eyes closed / duplicates), highlights,
per-guest video reels and a live venue slideshow — .NET 10 + Angular 22 + InsightFace, self-hosted with Docker.

## Live demo

**Admin (read-only):** https://shaadilens.duckdns.org/admin/events/01a1cff5-df45-7125-8d3e-66b8b1eeda73/overview

| | |
|---|---|
| Username | `demo@shaadilens.app` |
| Password | `<DEMO_PASSWORD>` |

- **Read-only:** browse the event, photos, culling filters, people, share links and QR posters. Every change is
  refused by the API itself (HTTP 403), not just hidden in the UI.
- **Reset nightly** (03:00 IST) to its seed: **royalty-free sample photos only** — no real guests or family.
- The demo login can see the demo event and nothing else on the server.
- Try the guest side too: open the event's **Share** tab, pick the *Demo — find your photos* link and take a selfie
  (no form, nothing is kept after the nightly reset).

<!-- Screenshots: docs/screenshots/{admin-overview,guest-match,gallery}.png (added once the demo seed photos are in) -->

**Status:** Phase 3 complete — AI culling report, guest highlight reels (ffmpeg), highlights strip. Phase 2 complete — live matching, feedback, notifications, couple features, people, TV, hot folder.
See [docs/SPEC.md](docs/SPEC.md) §12.

## What it does
- **Guests** scan a QR, take a selfie, see only their photos; "That's me / Not me", "Find more", a second selfie,
  "Notify me" (Web Push / email), download single or ZIP, delete their data. New photos arrive live.
- **Links**: Guest (selfie), VIP (selfie, no form), Full gallery, Selection (the couple hearts album picks).
- **Admin**: chunked uploads (+ a hot-folder uploader for the camera), live processing, Match Review,
  threshold preview, People clusters, Selections export (Lightroom/CSV/ZIP), watermark, branding, expiry purge,
  QR posters, TV slideshow (`/tv/{token}`).

## Stack
.NET 10 · EF Core + PostgreSQL 16 + pgvector · Hangfire · Magick.NET · Python FastAPI + InsightFace (`buffalo_l`, CPU) · Angular 22 + Material · nginx · Docker Compose

## Prerequisites
- Docker Desktop (WSL 2 backend on Windows), ~6 GB free disk (images incl. ffmpeg for reels) + space for photos
- Optional for local dev outside Docker: .NET 10 SDK, Node 24 LTS (Angular 22 needs Node ≥ 22.22 or ≥ 24.15)

## Quick start

```powershell
copy .env.example .env      # then edit POSTGRES_PASSWORD (and later the other secrets)
docker compose up --build   # first build: ~5–10 min (downloads the ~280 MB face model once)
```
Optional: put royalty-free music for guest highlight reels in `music/` (see `music/README.md`).

| URL | What |
|---|---|
| http://localhost:8080 | Angular app (admin dashboard shows system status) |
| http://localhost:8080/g/demo | Guest landing page |
| http://localhost:5080/swagger | API Swagger UI (dev only) |
| http://localhost:5080/health | API health: Postgres + face-service |
| http://localhost:8000/docs | face-service FastAPI docs (dev only) |

Try face detection on your own photo:
```powershell
curl.exe -F "file=@C:\path\to\photo.jpg" http://localhost:8000/v1/analyze
```

## Build & test
```powershell
./scripts/build.ps1               # everything, via Docker toolchains
./scripts/build.ps1 -Only backend # backend | frontend | face
```

## Local dev without Docker for api/web
```powershell
docker compose up -d postgres face-service          # dependencies only
cd backend;  dotnet run --project src/ShaadiLens.Api   # http://localhost:5090/swagger
cd frontend/shaadilens-web; npm install; npm start     # http://localhost:4200 (proxies /api to :5080)
```
(`proxy.conf.json` targets the Docker API on 5080; change it to 5090 if you run the API with `dotnet run`.)

## Docs
- [Architecture](docs/ARCHITECTURE.md)
- [How the face matching works](docs/AI-PIPELINE.md)
- [Runbook](docs/RUNBOOK.md)
- Day-to-day: notifications, album selection, watermark, TV slideshow, hot-folder uploader → [Runbook](docs/RUNBOOK.md)
