# Serbian Job Finder

One page, one dropdown, one button. Pick an IT role, press **Find me a job!**, and get fresh listings from HelloWorld, Jooble (optional) and Remote OK — each with the date it was posted and a direct apply link. Only postings from the last 30 days are shown.

The page behaves like a live radar: it cross-checks the boards every minute, shows new postings as they appear, and keeps the previous results on screen while it refreshes. Cached results return instantly; a stale cache is served first and refreshed in the background (stale-while-revalidate).

The app is a small ASP.NET Core minimal API serving a plain HTML/CSS/JS page. There is no frontend build step and no npm install.

## Run it

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
cd C:\Users\ThinkPad\Desktop\serbian-job-finder\serbian-job-finder
dotnet run --project WebApplication1
```

Then open the URL printed in the console (by default `http://localhost:5102`).

To use a different port:

```powershell
dotnet run --project WebApplication1 --urls http://127.0.0.1:5199
```

## Turn on Jooble (optional, free)

Jooble only allows access through its official API, which needs a free key.

1. Request a key at <https://jooble.org/api/about>.
2. Put it in `WebApplication1/appsettings.json`:

   ```json
   "Jooble": {
     "ApiKey": "your-key-here"
   }
   ```

   Or set an environment variable instead, so no key is stored in the repo:

   ```powershell
   $env:Jooble__ApiKey = "your-key-here"
   dotnet run --project WebApplication1
   ```

   `JOOBLE_API_KEY` is accepted as well.

Without a key the site still works; the Jooble chip simply shows `off` and a note explains why.

## Sources

| Source | How it is read | Notes |
| --- | --- | --- |
| [HelloWorld.rs](https://www.helloworld.rs) | Public category pages, newest first, plus the `JobPosting` JSON-LD on each listing | IT-only board. The posted date comes from `datePosted`; the application deadline from `validThrough`. |
| [Jooble](https://jooble.org) | Official API (`POST https://jooble.org/api/{key}`) | Requires a free key. Never scraped. |
| [Remote OK](https://remoteok.com) | Public JSON API (`https://remoteok.com/api`) | Remote-only. Data used with attribution and a link back, as its API terms require. |

### Legal and etiquette

- HelloWorld and Remote OK are read through their public pages/APIs at a light rate, and every response is cached. If a site changes its terms or asks you to stop, remove that source.
- Jooble is only ever called through its official API with your own key.
- Infostud and LinkedIn are intentionally not included: Infostud publishes application deadlines rather than posted dates, and LinkedIn blocks automated access.
- Every job links back to the original posting. The app stores nothing and republishes no full descriptions.

## Why there is no database (yet)

Version 1 only needs to answer “what is fresh right now?”. That is live data from two or three boards, so a database would add writes, migrations, cleanup jobs and stale rows without making the page faster.

Instead the server uses short-lived in-memory caches:

| Cache | Lifetime | Why |
| --- | --- | --- |
| HelloWorld category listing pages | 4 minutes | Keeps the board’s own listing fresh without hammering it. |
| HelloWorld individual job details (posted dates) | 12 hours | Posted dates do not change; this removes the slowest request. |
| Remote OK API response | 4 minutes | Same freshness window as the other boards. |
| Combined search result per role | 2 minutes fresh, kept for 20 | Instant responses, plus a background refresh when stale. |

When a cached role is older than two minutes, the API still answers immediately and refreshes it in the background. The next poll picks up the new result. The explicit `refresh=true` flag skips the combined role cache; the per-board caches still protect the sources from excessive requests.

Every role is warmed in the background at startup, default “All IT jobs” first, then refreshed every four minutes while the app runs. Pages opened later usually hit a warm cache. A cold search takes a few seconds; a cached one is instant. The browser polls once a minute while the tab is visible, keeps the old list on screen during the check, and only re-renders when the job set changes.

Add SQLite only when you need something that must outlive a restart or be shared across users, for example:

- saved jobs / bookmarks,
- email or Telegram alerts for new postings,
- a “seen jobs” history so alerts do not repeat,
- your own tags, notes or application status,
- analytics over time.

At that point, put SQLite next to the app (`Microsoft.Data.Sqlite` + Dapper or EF Core) and keep the live caches exactly as they are. The cache is a speed layer, not a source of truth.

## Project layout

```
WebApplication1/
  Program.cs                 minimal API: /api/roles, /api/jobs, static files
  Roles/RoleCatalog.cs       role list, keyword matching, source queries
  Services/
    HelloWorldSource.cs      category pages + JSON-LD details
    JoobleSource.cs          official Jooble API client
    RemoteOkSource.cs        Remote OK API client
    JobSearchService.cs      parallel fetch, dedupe, sort, stale-while-revalidate cache
    CacheWarmup.cs           pre-fills every role and keeps the cache warm
  Models/JobModels.cs        API response models
  wwwroot/
    index.html               page shell, job card template, skeleton template
    css/app.css              dark “live radar” design, animations, responsive rules
    js/app.js                search, polling, new-job detection, loading states
```

### API

- `GET /api/roles` — available roles.
- `GET /api/jobs?role=frontend` — combined, deduplicated, newest-first jobs. Unknown roles return `400`.
- `GET /api/jobs?role=frontend&refresh=true` — same, but bypass the combined per-role cache and rebuild from the source caches.

The response includes `jobs`, per-source `sources`, `fetchedAt`, `cached` and `refreshing`. When `cached` is true with `refreshing` true, the payload is the previous result while a background refresh is running. Source failures are reported per source instead of failing the whole search.

## Quick checks

```powershell
curl.exe "http://127.0.0.1:5199/api/roles"
curl.exe "http://127.0.0.1:5199/api/jobs?role=backend"
curl.exe "http://127.0.0.1:5199/api/jobs?role=backend&refresh=true"
```

The jobs calls return `jobs`, `sources`, `fetchedAt`, `cached` and `refreshing`. Run the plain call twice: the second response should be marked `"cached": true`. Use `refresh=true` (not `1`) to bypass the per-role cache.
