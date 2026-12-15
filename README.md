# Serbian Job Finder

A minimal, fast job search for IT roles in Serbia. One page — pick a role, level, and freshness — get live results from 8 job boards: 4 Serbian/local (Infostud, HelloWorld, Joberty, LinkedIn) and 4 remote feeds (Jooble, We Work Remotely, Remote OK, Jobicy).

![Screenshot](docs/screenshot-light.png#gh-light-mode-only)
![Screenshot](docs/screenshot-dark.png#gh-dark-mode-only)

---

## Quick Start

```bash
# Requires .NET 10 SDK
cd WebApplication1
dotnet run --urls http://127.0.0.1:5199
```

Open **http://127.0.0.1:5199** in your browser.

---

## Features

| Feature | Description |
|---------|-------------|
| **8 Sources** | 4 local (Infostud, HelloWorld, Joberty, LinkedIn) + 4 remote (Jooble, We Work Remotely, Remote OK, Jobicy) |
| **Smart Filters** | Role, seniority (intern/junior/medior/senior), posted within (24h – 1 year) |
| **Live Updates** | Auto-refresh every minute; manual **Update** answers instantly from cache and refreshes in the background |
| **Dark/Light Mode** | System-aware, persisted, no gradients — clean editorial design |
| **Server-Side Filtering** | 365-day snapshot cached per role; level/date filters are applied server-side from the cached snapshot when you search |
| **Deduplication** | Same title + company = one card; freshest date wins, preferred source as tiebreaker |

---

## Architecture

### Why No Database?
The app answers *"what's fresh right now?"* — live public data. A database adds writes, migrations, and stale rows without speed gains. Instead: **short-lived in-memory caches** per source (4–30 min) + a 2-minute **combined role snapshot** (kept 20 min). Background refresh and startup warmup keep it warm.

### Cache Layers
```
┌─────────────────────────────────────────────────────────────┐
│  Combined Role Snapshot (2 min fresh / 20 min TTL)          │
│  ├── Infostud (5 min)      ├── HelloWorld (4 min + 12h)    │
│  ├── Joberty (10 min)      ├── LinkedIn (30 min + 10m)     │
│  ├── WeWorkRemotely (10m)  ├── Remote OK (4 min)           │
│  └── Jobicy (10 min)       └── Jooble (on-demand)          │
└─────────────────────────────────────────────────────────────┘
```
A source that errors is skipped for 2 minutes (failure cooldown) instead of stalling every role rebuild against its timeout. Disabled sources (Jooble without an API key) are not retried.

### Request Flow
1. **Client** → `GET /api/jobs?role=backend&levels=senior&days=7`
2. **API** checks combined role snapshot cache
   - Fresh (< 2 min) → return instantly (with `refreshing: true` if a refresh is still running)
   - Stale or `refresh=true` → return cached immediately + trigger one background refresh; the client follows up every 2s (up to 6 times) while `refreshing` is true
   - Missing → parallel fetch all 8 sources → filter, dedupe → cache → return
3. **Client** polls every 60s (tab visible only); UI swaps only when job set changes

Each snapshot keeps up to 500 jobs from the last 365 days. A response returns up to 120 jobs: local boards first (up to 85), remote roles fill the rest.

### Source Priority (tiebreaker)
`Infostud > HelloWorld > Joberty > LinkedIn > Jooble > WWR > Remote OK > Jobicy`

---

## Project Structure

```
WebApplication1/
├── Program.cs                 # Minimal API, DI, static files
├── Models/JobModels.cs        # JobPosting, JobSearchResponse, SourceFetchResult
├── Roles/
│   ├── RoleCatalog.cs         # 11 roles, keyword matching, tech relevance
│   ├── SeniorityClassifier.cs # Title-based level detection
│   └── RemoteLocation.cs      # Filters region-locked remotes (US-only, etc.)
├── Services/
│   ├── JobSearchService.cs    # Parallel fetch, dedupe, role snapshot cache, SWR refresh, failure cooldown
│   ├── CacheWarmup.cs         # Pre-fills all roles at startup, refreshes every 4 min
│   ├── HelloWorldSource.cs    # Category pages + JSON-LD detail fetch
│   ├── InfostudSource.cs      # Next.js __NEXT_DATA__ payload
│   ├── JobertySource.cs       # Public JSON API (backend.joberty.com)
│   ├── LinkedInSource.cs      # Guest job cards (5 queries, spaced, 30m cache + 10m rate-limit cooldown)
│   ├── JoobleSource.cs        # Official API (requires key)
│   ├── WeWorkRemotelySource.cs# 7 RSS feeds
│   ├── RemoteOkSource.cs      # Public JSON API
│   └── JobicySource.cs        # Public remote jobs API
└── wwwroot/
    ├── index.html             # Shell, templates, semantic markup
    ├── css/app.css            # Light/dark, SF Pro / system fonts, responsive
    └── js/app.js              # Search, filters, theme, polling, update
```

---

## API

| Endpoint | Description |
|----------|-------------|
| `GET /api/roles` | All available role IDs + labels |
| `GET /api/jobs?role=frontend` | Jobs for role (defaults: all levels, 30 days) |
| `GET /api/jobs?role=backend&levels=junior,medior&days=7` | Filtered (applied server-side from the cached snapshot) |
| `GET /api/jobs?role=frontend&refresh=true` | Trigger a background refresh; returns the cached snapshot immediately with `refreshing: true` (waits only if no snapshot exists yet) |

**Params:** `role` (id), `levels` (csv), `days` (1/7/14/30/365), `refresh` (bool)

---

## Adding a Source

1. Create `NewSource.cs` implementing `FetchAsync(JobRole, CancellationToken) → Task<SourceFetchResult>` and cache its results in `IMemoryCache`
2. Register in `Program.cs`: `builder.Services.AddSingleton<NewSource>()`
3. Inject it into `JobSearchService`, add a `SafeFetchAsync(...)` call in `BuildSnapshotAsync`, and add it to the `results` array and `sourceResults` map
4. Add the source ID to `LocalSourceIds` and `SourcePriority` if it is a Serbian board
5. Add color variables in `css/app.css` for both `:root` and `[data-theme="dark"]` (`--src-newsource`), plus `.source-chip[...]` and `.source-badge[...]` dot rules
6. Add the source to the `SOURCES` array in `js/app.js` (plain JavaScript — used for loading chips; results render all sources returned by the API)
7. Optionally add a link in the footer in `index.html`

---

## Jooble (Optional)

Free API key at [jooble.org/api/about](https://jooble.org/api/about). Add to `appsettings.json` or set the `JOOBLE_API_KEY` environment variable:

```json
"Jooble": { "ApiKey": "your-key" }
```

Without a key, Jooble shows as `off` and the other sources still work.

---

## Legal

- Public pages/APIs only, light rate, cached
- Jooble via official API with your key
- LinkedIn guest endpoint — personal use only
- Every card links to original posting; no full descriptions stored
- Remote OK used with attribution per their terms

---

## Tech Stack

- **Backend**: .NET 10, Minimal APIs, `IMemoryCache`, `HttpClient` (HTTP/2, pooled, 4s connect timeout)
- **Frontend**: Vanilla JavaScript (single `/js/app.js`, no build step), CSS custom properties, semantic HTML
- **Parsing**: AngleSharp (HTML), `System.Text.Json` (JSON), LINQ to XML (RSS)
- **Fonts**: `-apple-system, BlinkMacSystemFont, "SF Pro Text", "Segoe UI Variable", Inter, system-ui`
