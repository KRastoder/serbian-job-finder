# Serbian Job Finder

One page, one click. Pick a role, choose the levels and how fresh the posting should be, then press **Find me a job!** — the page collects IT listings from the local Serbian boards first — Infostud, HelloWorld, Joberty and LinkedIn's Serbian jobs — then adds Jooble (optional), We Work Remotely, Remote OK and Jobicy. Every card has a posted date and a direct link to the original posting.

- **Seniority filter** — intern, junior, medior and senior. Levels are read from the job title, with source hints where available; unknown titles default to medior.
- **Freshness filter** — last 24 hours, week, 2 weeks, month or year. Default is the last month.
- **Live results** — checks for new roles every minute while the tab is visible. The **Update** button forces an immediate refresh and keeps the current list on screen while it works.
- **Light and dark appearance** — a flat editorial interface: ink rail, warm paper canvas and a lime signal, with no gradients. The choice is remembered and follows the system theme on a first visit.
- **Fast filtering** — one 365-day snapshot is cached per role; level and date changes are applied locally, so they return instantly.
- **Direct links and dates** — every listing includes the original posting URL, posted date, source, tags, and salary/deadline when the board exposes them. Remote OK data is used with attribution.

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

Without a key the site still works with seven live sources; the Jooble chip shows `off` and stays out of the main flow.

## Sources

| Source | How it is read | Notes |
| --- | --- | --- |
| [HelloWorld.rs](https://www.helloworld.rs) | Public IT category pages, newest first, plus the `JobPosting` JSON-LD on each listing | The posted date comes from `datePosted`; the deadline from `validThrough`. |
| [Infostud](https://poslovi.infostud.com) | Public IT category pages (`categories=5`), reading the Next.js payload | Posted date comes from `onlineViewDate`; salary, tags and work mode are included. Shares listings with HelloWorld, so duplicates are merged. |
| [Joberty](https://www.joberty.com/sr/IT-jobs) | Public job API (`backend.joberty.com/api/v1/jobs`) | IT-only Serbian community. The API exposes an application deadline, so the posted date is estimated from Joberty's 30-day listing window. Regional listings without a Serbian city are skipped. |
| [LinkedIn](https://www.linkedin.com/jobs/search/?location=Serbia) | Public, logged-out guest job cards for Serbia using five broad queries | Posted dates, companies and Serbian locations are read from the cards. Requests are sequential, spaced out, cached for 30 minutes and filtered to Serbia-friendly or remote locations. If the guest endpoint starts rate-limiting, it backs off for ten minutes instead of retrying for every role. |
| [Jooble](https://jooble.org) | Official API (`POST https://jooble.org/api/{key}`) | Requires a free key. Never scraped. |
| [We Work Remotely](https://weworkremotely.com) | Seven public category RSS feeds | Curated remote tech roles. Listings older than a year are dropped. |
| [Remote OK](https://remoteok.com) | Public JSON API (`https://remoteok.com/api`) | Remote-only. Data used with attribution and a link back, as its API terms require. |
| [Jobicy](https://jobicy.com) | Public remote-jobs API | Up to 100 tech roles per request. |

Remote jobs locked to a specific region (for example US-only, Canada-only or LATAM-only) are filtered out. Worldwide, Europe and Serbia-friendly remote roles are kept.

### Deduplication

The same posting is often syndicated by more than one board. Jobs with the same title and company are treated as one card. When two sources both carry it, the freshest posted date wins; on a tie, the preferred source wins:

`Infostud > HelloWorld > Joberty > LinkedIn > Jooble > We Work Remotely > Remote OK > Jobicy`

### Legal and etiquette

- Every board is read through its public pages or public API at a light rate, and every response is cached. If a site changes its terms or asks you to stop, remove that source.
- Jooble is only ever called through its official API with your own key.
- LinkedIn is read through its public, logged-out guest endpoint with five broad searches every 30 minutes. That is intended for personal, low-volume use; automated access is against LinkedIn's terms, so remove this source if that matters to you.
- Every job links back to the original posting. The app stores nothing and republishes no full descriptions.

## Why there is no database (yet)

The page only needs to answer “what is fresh right now?”. That is live data from public boards, so a database would add writes, migrations, cleanup jobs and stale rows without making the page faster.

Instead the server uses short-lived in-memory caches:

| Cache | Lifetime | Why |
| --- | --- | --- |
| HelloWorld category pages | 4 minutes | Keeps the board’s listing fresh without hammering it. |
| HelloWorld individual job details | 12 hours | Posted dates do not change; this removes the slowest request. |
| Infostud IT category | 5 minutes | One payload already contains dates, tags and work mode. |
| Joberty API | 10 minutes | A small, local IT catalog that changes slowly. |
| LinkedIn guest searches | 30 minutes | Five sequential, spaced-out queries shared by every role. |
| We Work Remotely feeds | 10 minutes | Seven RSS requests are shared by every role. |
| Remote OK API | 4 minutes | Same freshness window as the other boards. |
| Jobicy API | 10 minutes | A larger remote catalog changes slowly. |
| Combined role snapshot | 2 minutes fresh, kept for 20 | 365 days of listings, up to 500 jobs per role. Level and date filters are applied per request so they stay instant. |

When a cached role is older than two minutes, the API still answers immediately and refreshes it in the background. The next poll picks up the new result. The explicit `refresh=true` flag skips the combined role cache; the per-board caches still protect the sources from excessive requests.

Every role is warmed in the background at startup, default “All IT jobs” first, then refreshed every four minutes while the app runs. Pages opened later usually hit a warm cache. A cold search takes a few seconds; a cached one is instant. The browser polls once a minute while the tab is visible, keeps the old list on screen during the check, and only re-renders when the job set changes. A role is marked **New** only when it appeared since the previous check, not merely because it is recent.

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
  Program.cs                    minimal API: /api/roles, /api/jobs, static files
  Roles/RoleCatalog.cs          role list, keyword matching, tech relevance
  Roles/SeniorityClassifier.cs  intern/junior/medior/senior detection
  Roles/RemoteLocation.cs       filters region-locked remote roles
  Services/
    HelloWorldSource.cs         category pages + JSON-LD details
    InfostudSource.cs           IT category Next.js payload
    JobertySource.cs            local IT job API
    LinkedInSource.cs           public guest job cards for Serbia
    JoobleSource.cs             official Jooble API client
    WeWorkRemotelySource.cs     public RSS feeds
    RemoteOkSource.cs           Remote OK API client
    JobicySource.cs             Jobicy API client
    JobSearchService.cs         parallel fetch, dedupe, snapshot cache, filters
    CacheWarmup.cs              pre-fills every role and keeps the cache warm
  Models/JobModels.cs           API response models
  wwwroot/
    index.html                  page shell, job card template, skeleton template
    css/app.css                 light/dark editorial design, responsive rules
    js/app.js                   search, filters, theme, polling, update action
```

### API

- `GET /api/roles` — available roles.
- `GET /api/jobs?role=frontend` — combined, deduplicated, local-first jobs. Unknown roles return `400`.
- `GET /api/jobs?role=backend&levels=junior,medior&days=7` — level and freshness filters.
- `GET /api/jobs?role=frontend&refresh=true` — same, but bypass the combined per-role cache and rebuild from the source caches.

Query parameters:

| Parameter | Values | Default |
| --- | --- | --- |
| `role` | any id from `/api/roles` | `all` |
| `levels` | comma-separated `intern,junior,medior,senior` | no level filter |
| `days` | `1`, `7`, `14`, `30`, `365` | `30` |
| `refresh` | `true` | `false` |

Invalid level values are ignored. Unknown `days` values fall back to 30. Use `refresh=true` (not `refresh=1`) — the boolean binder rejects `1`.

The response includes `jobs`, per-source `sources`, `fetchedAt`, `cached` and `refreshing`. Responses are capped at 120 jobs after filtering: up to 85 local Serbian roles (roles based in Serbian cities first, then HelloWorld's "Inostranstvo" fallback), then remote roles, each group newest first. When `cached` is true with `refreshing` true, the payload is the previous result while a background refresh is running. Source failures are reported per source instead of failing the whole search.

Each job includes `seniority` (`intern`, `junior`, `medior` or `senior`), `postedAt`, `validThrough`, `sourceId`, `sourceLabel` and the original `url`.

## Quick checks

```powershell
curl.exe "http://127.0.0.1:5199/api/roles"
curl.exe "http://127.0.0.1:5199/api/jobs?role=backend"
curl.exe "http://127.0.0.1:5199/api/jobs?role=backend&levels=junior&days=1"
curl.exe "http://127.0.0.1:5199/api/jobs?role=backend&days=365"
curl.exe "http://127.0.0.1:5199/api/jobs?role=backend&refresh=true"
```

Run the plain call twice: the second response should be marked `"cached": true`. Use `refresh=true` (not `1`) to bypass the per-role cache.
