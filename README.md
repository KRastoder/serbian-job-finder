# Serbian Job Finder

A minimal, fast job search for IT roles in Serbia — read-only, single page, Serbian-only UI (Latin script). Pick a role, location, work mode, level, and freshness; get live results from 8 job boards: 4 Serbian/local (Infostud, HelloWorld, Joberty, LinkedIn) and 4 remote feeds (Jooble, We Work Remotely, Remote OK, Jobicy). No accounts, no database, no saved/applied tracking; every card links straight to the original posting.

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

```bash
# Run the unit tests (from the repository root)
dotnet test serbian-job-finder.slnx
```

---

## Features

| Feature | Description |
|---------|-------------|
| **8 Sources** | 4 local (Infostud, HelloWorld, Joberty, LinkedIn) + 4 remote (Jooble, We Work Remotely, Remote OK, Jobicy) |
| **Serbia-Native Filters** | Role, city (`Beograd`, `Novi Sad`, `Niš`, `Kragujevac`), `Remote`, `Inostranstvo`; work mode `Remote` / `Hibrid` / `Na lokaciji`; level; posted within 24h – 1 year |
| **Smart Matching** | Cyrillic ↔ Latin transliteration and diacritic folding for titles, skills, cities, levels, and dedupe |
| **Live Updates** | 24h view polls every 30s and uses a short-lived fresh lane with newest-first sorting; other views refresh every minute. **Osveži** answers instantly from cache and refreshes in the background; **Novo** badge only for newly arriving jobs with a real posted date |
| **Serbian UX** | Latin-script labels, Serbian pluralization (`1 pozicija`, `2 pozicije`, `5 pozicija`), deterministic dates (`Danas`, `Juče`, `Pre 3 dana`, `Do 15. jan.`), one-click empty-state recovery buttons |
| **Dark/Light Mode** | System-aware, persisted, no gradients — clean editorial design |
| **Server-Side Filtering** | Separate 365-day and 24h snapshots cached per role; level, date, location, and work-mode filters are applied server-side from the cached snapshot |
| **Trustworthy Data** | Expired postings hidden, normalized dedupe across legal suffixes, estimated Joberty dates shown as `≈` (never „Novo”), normalized Serbian salaries (`neto 1.200–1.500 EUR / mesec`) |
| **Remote Eligibility** | Worldwide / Europe / EMEA remote roles are kept; country-locked and EU-only / EU-work-authorization roles are filtered out |
| **Health Endpoint** | `GET /api/health` reports per-source status, counts, and failure history from memory |

---

## Architecture

### Why No Database?
The app answers *"what's fresh right now?"* — live public data. A database adds writes, migrations, and stale rows without speed gains. Instead: **short-lived in-memory caches** per source + a **combined role snapshot** (45s fresh for the 24h lane, 2 min for the full view, kept 20 min). Background refresh and startup warmup keep it warm.

### Cache Layers
```
┌──────────────────────────────────────────────────────────────────┐
│  Full Snapshot (2 min fresh / 20 min TTL)                        │
│  └── sources use their regular, broader query and cache          │
│                                                                  │
│  24h Fresh Snapshot (45s fresh / 20 min TTL)                     │
│  └── sources with IFreshJobSource fetch only the newest page     │
│                                                                  │
│  Per-source caches                                               │
│  ├── Infostud (2 min, fresh 90s)  ├── HelloWorld (2 min + 12h)   │
│  ├── Joberty (3 min)              ├── LinkedIn (15 min + 10m)    │
│  ├── WeWorkRemotely (4 min)       ├── Remote OK (2 min)          │
│  └── Jobicy (4 min)               └── Jooble (2 min per role)    │
└──────────────────────────────────────────────────────────────────┘
```
The 24h lane asks only for recent listings: Infostud uses `vreme_postavljanja=7` page 1, HelloWorld reads just the newest category page and fetches 12 details, and LinkedIn uses `f_TPR=r86400&sortBy=DD`. Sources without `IFreshJobSource` fall back to their normal fetch. This keeps board traffic light enough for 30–90s caches. A source that errors is skipped for 2 minutes (failure cooldown) instead of stalling every role rebuild against its timeout. Disabled sources (Jooble without an API key) are not retried and are reported as informational in `/api/health`.

### Request Flow
1. **Client** → `GET /api/jobs?role=backend&location=beograd&work=hybrid&levels=senior&days=7`
2. **API** picks the full or 24h snapshot cache for the role
   - Fresh and no `refresh=true` → filter from cache and return instantly
   - Stale or `refresh=true` → return cached immediately + trigger one background refresh (or the fresh result directly if the refresh finishes synchronously from warm source caches); the client follows up every 2s (up to 15 times) while `refreshing` is true
   - Missing → parallel fetch all 8 sources → clean, filter, dedupe → cache → return
3. **Client** polls every 30s in the 24h view and every 60s otherwise (tab visible only), sending `refresh=true` in the live lane; UI swaps only when the job set changes

Each snapshot keeps up to 500 active jobs from the last 365 days. `/api/jobs` returns every matching job. The default order is local-first (local city jobs, then local listings abroad, then remote boards, newest first inside each group); `sort=newest` orders strictly by posted date and is the default for the 24h view. Estimated Joberty dates sort after real dates. The browser renders results in chunks of 60 instead of dropping the tail.

### Data Quality Rules
- **Expiry:** jobs with `validThrough < now` are dropped when the snapshot is built and again when each response is composed.
- **Dedupe:** key = normalized title + normalized company. Cyrillic/Latin fold together; trailing legal suffixes (`d.o.o.`, `a.d.`, `doo`, `ad`, `llc`, `inc`, `gmbh`, `ltd`, `corp`, `plc`, `co`, `kg`, `rs`, `srbija`, `serbia`) are stripped. Missing/generic companies fall back to `title|id:{job.Id}` so unrelated jobs are never merged. Unlisted companies display as `Firma nije navedena`.
- **Estimated dates:** Joberty exposes only an expiry date, so its posted date is derived from it and marked `postedAtEstimated: true`. The UI shows `≈ Danas` / `≈ Pre 3 dana` and estimated jobs never trigger the „Novo” badge.
- **Salaries:** one Serbian format across boards via `SalaryFormatter` — e.g. `neto 1.200–1.500 EUR / mesec`, `bruto 4.000–4.300 EUR / mesec`, `200.000–300.000 USD / god.`, `od …` / `do …` for single bounds. Unrecognized Jooble text falls back to the raw value.
- **Work mode:** `Remote` = `WorkMode == "Remote"` or remote text in the location; `Hibrid` = `Hybrid`; `Na lokaciji` = explicit `On-site` or a local board (plus Jooble) with no work mode. `Remote` location filter uses the same rule. Cards show `Remote` / `Hibrid` / `Na lokaciji`.
- **Remote eligibility:** `RemoteLocation.Classify` returns `Worldwide` / `Europe` / `Restricted`. Worldwide, Europe/EMEA, Serbia/Balkan, pure remote, and mixed lists containing EMEA pass; country-locked roles and any EU/EEA/EU-work-authorization requirement are rejected (Serbia is not in the EU).

### Source Priority (tiebreaker)
`Infostud > HelloWorld > Joberty > LinkedIn > Jooble > WWR > Remote OK > Jobicy`

---

## Project Structure

```
WebApplication1/
├── Program.cs                    # Minimal API, DI, static files, /api/health
├── Models/JobModels.cs           # JobPosting, JobSearchResponse, SourceHealth, HealthResponse, SourceFetchResult
├── Formatting/
│   └── SalaryFormatter.cs        # FormatRange / Normalize / NormalizeOrRaw → Serbian salary format
├── Roles/
│   ├── RoleCatalog.cs            # 11 Serbian-labeled roles, keyword matching, TechRelevance
│   ├── SeniorityClassifier.cs    # Title/hint level detection incl. Serbian keywords
│   ├── RemoteLocation.cs         # Worldwide / Europe / Restricted classification
│   ├── JobFilters.cs             # Location + work-mode catalogs and matching
│   ├── JobSourceCatalog.cs       # Local source IDs
│   └── SerbianText.cs            # Cyrillic→Latin fold, diacritic stripping, token-safe normalize
├── Services/
│   ├── IJobSource.cs             # Source contract: Id, Label, FetchAsync + optional IFreshJobSource
│   ├── JobSearchService.cs       # Parallel fetch, snapshot rules, cache, SWR refresh, cooldown, health
│   ├── JobDedupe.cs              # Cross-board dedupe key + legal-suffix stripping
│   ├── JobRules.cs               # Pure active/expired and „Novo” rules
│   ├── CacheWarmup.cs            # Pre-fills all roles at startup, refreshes every 4 min
│   ├── HelloWorldSource.cs       # Category pages + JSON-LD detail fetch
│   ├── InfostudSource.cs         # Next.js __NEXT_DATA__ payload
│   ├── JobertySource.cs          # Public JSON API (backend.joberty.com)
│   ├── LinkedInSource.cs         # Guest job cards (5 queries, spaced, 15m cache, 3m fresh + 10m cooldown)
│   ├── JoobleSource.cs           # Official API (requires key)
│   ├── WeWorkRemotelySource.cs   # 7 RSS feeds
│   ├── RemoteOkSource.cs         # Public JSON API
│   └── JobicySource.cs           # Public remote jobs API
└── wwwroot/
    ├── index.html                # Serbian shell, templates, semantic markup
    ├── css/app.css               # Light/dark, accessible contrast, responsive, 40–48px mobile targets
    └── js/
        ├── theme.js              # Pre-paint theme bootstrap (external so CSP allows no inline scripts)
        └── app.js                # Search, filters, Serbian plurals/dates, polling, update
WebApplication1.Tests/            # xUnit tests for pure logic + JobSearchService (358 tests)
serbian-job-finder.slnx           # Solution including app + tests
```

---

## API

| Endpoint | Description |
|----------|-------------|
| `GET /api/roles` | All available role IDs + Serbian labels |
| `GET /api/jobs?role=frontend` | Jobs for role (defaults: all levels, all locations, all work modes, 30 days) |
| `GET /api/jobs?role=backend&location=beograd&work=onsite&levels=junior,medior&days=7` | Filtered (applied server-side from the cached snapshot) |
| `GET /api/jobs?role=frontend&refresh=true` | Trigger a background refresh; returns the cached snapshot immediately with `refreshing: true` (waits only if no snapshot exists yet) |
| `GET /api/health` | In-memory source health (no-store) |

**`/api/jobs` params:**

| Param | Values |
|-------|--------|
| `role` | `all`, `full-stack`, `frontend`, `backend`, `mobile`, `devops`, `qa`, `data`, `security`, `design`, `product` (unknown → `400 {"error":"Nepoznata uloga."}`) |
| `location` | `sve` (default), `beograd`, `novi-sad`, `nis`, `kragujevac`, `remote`, `inostranstvo` (unknown falls back to `sve`) |
| `work` | `sve` (default), `remote`, `hybrid`, `onsite` (unknown falls back to `sve`) |
| `levels` | CSV of `intern`, `junior`, `medior`, `senior` (missing/empty/all four = no filter) |
| `days` | `1`, `7`, `14`, `30` (default), `365`; `1` selects the 24h fresh lane |
| `sort` | `local` (default), `newest`; `newest` orders by posted date across sources (estimated dates last) |
| `refresh` | `true` to trigger a background refresh |

**Job fields:** `id`, `title`, `company`, `location`, `workMode`, `url`, `sourceId`, `sourceLabel`, `postedAt`, `postedAtEstimated`, `validThrough`, `salary`, `tags`, `seniority`, `isNew`.

**`/api/health` response:** `status` is `starting` (no source checked yet), `ok`, or `degraded` (any enabled source currently failing). Each entry in `sources` carries `id`, `label`, `ok`, `enabled`, `count`, `message`, `lastCheckedAt`, `lastSuccessAt`, `successCount`, `failureCount`. A disabled source (Jooble without a key) is `enabled: false`, `ok: true` and does not degrade the overall status. The last failure stays visible until a real fetch succeeds again; cached failure-cooldown results do not overwrite it.

**UI preferences:** `role`, `location`, `work`, `sort`, `levels`, `days` are mirrored into the URL query string and (only preferences) `localStorage` keys `sjf-role`, `sjf-location`, `sjf-work`, `sjf-sort`, `sjf-levels`, `sjf-days`, `sjf-theme`.

---

## Adding a Source

1. Create `NewSource.cs` implementing `IJobSource`: `Id`, `Label`, and `FetchAsync(JobRole, CancellationToken) → Task<SourceFetchResult>`, and cache its results in `IMemoryCache`. Return Serbian user-facing error messages (they are displayed directly in the UI) and use `JobDedupe.UnlistedCompany` for missing companies.
2. If the board can cheaply return only its newest listings, also implement `IFreshJobSource` (`FetchFreshAsync`). The 24h view calls that instead of the full fetch; otherwise it falls back to `FetchAsync`.
3. Register it in `Program.cs` in the position it should occupy in `/api/health` and the source chips: `builder.Services.AddSingleton<IJobSource, NewSource>()`. `JobSearchService` fans out every registered `IJobSource` in parallel; no other backend registration is needed.
4. If it is a Serbian board, add its source ID to `JobSourceCatalog.LocalSourceIds` (`Roles/JobSourceCatalog.cs`) and to `SourcePriority` in `JobSearchService.cs`.
5. Add color variables in `css/app.css` for both `:root` and `[data-theme="dark"]` (`--src-newsource`), plus `.source-chip[...]` and `.source-badge[...]` dot rules.
6. Add the source to the `SOURCES` array in `js/app.js` (used for loading chips; results render all sources returned by the API).
7. Optionally add a link in the footer in `index.html`.
8. Do not add scrapers on speculation — verify the board live first and keep the source count intentional.

---

## Jooble (Optional)

Free API key at [jooble.org/api/about](https://jooble.org/api/about). Add to `appsettings.json` or set the `JOOBLE_API_KEY` environment variable:

```json
"Jooble": { "ApiKey": "your-key" }
```

Without a key, Jooble shows as `isklj.` in the UI, `enabled: false` in `/api/health`, and the other sources still work.

---

## Tests

`WebApplication1.Tests` is an xUnit project (`net10.0`, 358 tests) covering the pure logic - `SerbianText`, `JobDedupe`, `RemoteLocation`, location/work-mode filters, `RoleCatalog` + `TechRelevance` (Latin and Cyrillic), `SeniorityClassifier`, `SalaryFormatter`, `JobRules` (expiry and „Novo” rules) - plus `JobicySource` parsing and `JobSearchService` behavior with fake `IJobSource`s and a manual `TimeProvider`: snapshot quality rules, dedupe priority, local-first and newest-first ordering, the 24h fresh lane vs. the full snapshot, server-side filters and source counts, fresh-cache hits, stale-while-revalidate single-flight refresh, failure cooldown, health states (starting/ok/degraded/disabled), and `RefreshNowAsync`.

```bash
dotnet test serbian-job-finder.slnx
```

---

## Legal

- Public pages/APIs only, light rate, cached
- Jooble via official API with your key
- LinkedIn guest endpoint — personal use only
- Every card links to original posting; no full descriptions stored
- Remote OK used with attribution per their terms
- Read-only: no accounts, database, or application tracking

---

## Tech Stack

- **Backend**: .NET 10, Minimal APIs, `IMemoryCache`, `HttpClient` (HTTP/2, pooled, 4s connect timeout)
- **Frontend**: Vanilla JavaScript (single `/js/app.js`, no build step), CSS custom properties, semantic HTML
- **Parsing**: AngleSharp (HTML), `System.Text.Json` (JSON), LINQ to XML (RSS)
- **Tests**: xUnit, `Microsoft.NET.Test.Sdk`, Coverlet
- **Fonts**: `-apple-system, BlinkMacSystemFont, "SF Pro Text", "Segoe UI Variable", "Segoe UI", system-ui`
