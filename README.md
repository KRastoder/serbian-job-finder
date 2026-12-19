# Serbian Job Finder

A minimal, fast job search for IT roles in Serbia — read-only, single page, Serbian-only UI (Latin script). Pick a role, location, work mode, level, and freshness; get live results from 9 job boards: 5 Serbian/local (Infostud, HelloWorld, Joberty, LinkedIn, Startit) and 4 remote feeds (Jooble, We Work Remotely, Remote OK, Jobicy). No accounts, no database, no saved/applied tracking; every card links straight to the original posting.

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
| **9 Sources** | 5 local (Infostud, HelloWorld, Joberty, LinkedIn, Startit) + 4 remote (Jooble, We Work Remotely, Remote OK, Jobicy) |
| **Serbia-Native Filters** | Role, city (`Beograd`, `Novi Sad`, `Niš`, `Kragujevac`, `Subotica`, `Čačak`, `Kraljevo`, `Novi Pazar`, `Pančevo`, `Zrenjanin`, `Šabac`, `Užice`), `Remote`, `Inostranstvo`; work mode `Remote` / `Hibrid` / `Na lokaciji`; level; posted today (`Danas`), 7 days (default), 14 days, 30 days, or 1 year |
| **Smart Matching** | Cyrillic ↔ Latin transliteration and diacritic folding for titles, skills, cities, levels, and dedupe |
| **Live Updates** | Defaults to the newest-first last 7 days. The `Danas` live lane keeps an SSE channel open so the server pushes a lightweight “snapshot ready” event; polling drops to a 120s fallback. Other views refresh every minute. Polls are conditional (`If-None-Match` → `304`) and responses are Brotli/Gzip-compressed. **Osveži** answers instantly from cache and refreshes in the background; **Novo** marks jobs newly arriving since the previous poll or really posted in the last 24h (estimated dates never count). When arrivals land while you are scrolled deep in the feed, they wait behind a **„N novih pozicija · Prikaži”** pill instead of shifting the list under you. The browser caches the last 5 query results (data + per-query ETag), renders a cached query immediately, reconciles refreshed cards/day rules in place, and pauses timers/SSE while the tab is hidden |
| **Snappy Client** | First batch is 20 cards; further batches load 30 at a time. Refreshes reuse existing DOM nodes via per-card signatures instead of rebuilding the list, day-rule counts update in place, CSS uses `content-visibility: auto` plus containment for off-screen rows, card entrance animations and loading-chip pulsing are removed, and the freshness label ticks every 5s only while visible |
| **Serbian UX** | Latin-script labels, Serbian pluralization (`1 pozicija`, `2 pozicije`, `5 pozicija`), deterministic dates (`Danas`, `Juče`, `Pre 3 dana`, `Do 15. jan.`), Serbian month/weekday names, one-click empty-state recovery buttons. Filters apply live (debounced) as soon as any control changes; level pills include a `Svi nivoi` reset and selecting one level switches to just that level. Newest-first results are grouped under sticky day rules (`Danas`, `Juče`, `17. decembar`); the rail’s primary button is `Osveži pretragu` because filters already apply themselves |
| **Editorial „Redakcija” UI** | Newspaper-editorial look: self-hosted Newsreader serif headlines on warm paper (light) or a night desk (dark), red signal accent, masthead with Serbian dateline, numbered filter rubrics, source ledger, ruled job listings instead of floating cards, and a colophon footer. System-aware theme, persisted via `localStorage` (`sjf-theme`), respects `prefers-reduced-motion` |
| **Server-Side Filtering** | Separate full (365-day) and live (`Danas` / 24h) snapshots cached per role; level, date, location, and work-mode filters are applied server-side from the cached snapshot |
| **Trustworthy Data** | Expired postings hidden, normalized dedupe across legal suffixes with real-date/newer-date/source-priority/richer-metadata winner selection, estimated Joberty dates clamped to first-seen and shown as `≈` (never „Novo”), normalized Serbian salaries (`neto 1.200–1.500 EUR / mesec`), Serbian wall-clock dates normalized through `Europe/Belgrade` |
| **Remote Eligibility** | Worldwide / Europe / EMEA remote roles are kept; country-locked and EU-only / EU-work-authorization roles are filtered out |
| **Health Endpoint** | `GET /api/health` reports per-source status, counts, and failure history from memory; unknown `/api/*` routes return a JSON 404 instead of the SPA shell |

### „Redakcija” UI Notes
- **Masthead & dateline:** `posao.` with a red period that pulses while the live SSE stream is open; the results top line shows `Beograd · subota, 19. decembar 2026.` and a `Srbija + remote · IT oglasi` edition tag.
- **Source ledger:** compact source chips with per-source counts and status (`isklj.` for disabled, error accent on failure) sit between rules above the listings.
- **Listings:** ruled rows with serif monograms, source/location overline, serif job title with an underline sweep on hover, quiet `#` skill tags, salary/deadline meta, and a stamp-style `Otvori oglas ↗` action. `NOVO` stamps mark fresh arrivals; results render 20 cards first and then add 30 per **Prikaži još** click, with incremental card/day-rule updates on refresh and `content-visibility: auto` off-screen skipping.
- **Cached queries & visibility:** switching back to a recent query (up to 5 keys) paints its last result immediately while revalidating with that query’s ETag; a 304 keeps the displayed cards and re-arms that query’s polling or live stream, and a failed cached revalidation keeps the previous results with an error toast. When the tab becomes hidden, polling timers, the 5s freshness tick and the SSE connection pause; becoming visible resumes them (reconnecting SSE or refreshing immediately if the next poll was due). An unparseable or missing `fetchedAt` shows `Vreme osvežavanja nije poznato` instead of a false relative time; browsers without `AbortSignal.timeout`/`any` still get the same 25s timeout through a linked `AbortController`.
- **Live lanes:** the rail `Osveži pretragu` and header `Osveži` controls fetch immediately; filter changes trigger a debounced search and return to the top of the results. In the live `Danas` lane the status square and brand period turn red; polling-only views show the red square without animation.
- **Deferred arrivals:** on quiet auto-refreshes only, if there are new jobs, the filter sheet is closed, and the reader is scrolled past ~520px, the new payload waits behind the fixed pill. Header counts and freshness still update; clicking the pill renders the pending jobs with fresh-row washes and scrolls to the results heading. Manual refresh or filter changes render immediately.
- **Mobile (`≤ 900px`):** the rail collapses into a sticky desk bar (brand, `Filteri` with active-filter count, theme toggle). The shared form nodes move into a native `<dialog>` bottom sheet, with `Prikaži N pozicija/pozicije/pozicija` reflecting live counts and switching to `Primenjujem filtere…` while a filter search is running; opening the sheet moves focus to the first filter control, and closing returns the same form nodes to the rail so listeners and preferences survive. At `≤ 600px` the desk bar is 56px, day rules stick below it, and source chips scroll horizontally.
- **Accessibility:** skip link to the listings, semantic landmarks, focus-visible rings, `role="status"` live regions, modal dialog focus handling, 40–46px touch targets on mobile, and a global `prefers-reduced-motion` rule.

---

## Architecture

### Why No Database?
The app answers *"what's fresh right now?"* — live public data. A database adds writes, migrations, and stale rows without speed gains. Instead: **short-lived in-memory caches** per source + a **combined role snapshot** (20s fresh for the live `Danas` / 24h lane, 2 min for the full view, kept 20 min). Background refresh and startup warmup keep it warm. Warmup always refreshes the default `all` role and only keeps other roles hot while visitors are using them (15-minute activity window). If a board fails, its last successful result (up to 30 minutes old) keeps serving so jobs do not vanish during a short outage.

### Cache Layers
```
┌──────────────────────────────────────────────────────────────────┐
│  Full Snapshot (2 min fresh / 20 min TTL)                        │
│  └── sources use their regular, broader query and cache          │
│                                                                  │
│  Live "Danas" / 24h Snapshot (20s fresh / 20 min TTL)            │
│  └── sources with IFreshJobSource fetch a targeted newest query  │
│                                                                  │
│  Per-source caches                                               │
│  ├── Infostud (2 min / fresh 60s)  ├── HelloWorld (2 min, RSS 60s,│
│  ├── Joberty (90s + first-seen)    │     fresh 60s, details 12h) │
│  ├── LinkedIn (15m / fresh 3m +    ├── Startit (2 min)           │
│  │     10m cooldown)               ├── WeWorkRemotely (2m/45s)   │
│  ├── Remote OK (60s)               ├── Jobicy (90s)              │
│  └── Jooble (90s per role)                                       │
└──────────────────────────────────────────────────────────────────┘
```
The live lane asks only for recent listings: Infostud uses `vreme_postavljanja=7` for both the IT (5) and design (8) categories, paginating past page one when the window exceeds 30 jobs, with a 60s cache; HelloWorld reads just the newest page of each role category plus the RSS feed (15 items with real `pubDate` values), merges listing metadata with RSS dates, and fetches 12 details with 60s listing/RSS caches; LinkedIn sends one broad newest query (`keywords=&location=Serbia&f_TPR=r86400&sortBy=DD&start=0`) with a 3m cache instead of per-role probes or bulk pagination; We Work Remotely reads only its main feed with a 45s cache. Startit has no separate fresh implementation, so the live lane falls back to its normal fetch (listing page + WordPress dates, 2m cache). A source that errors is skipped for 2 minutes (failure cooldown) instead of stalling every role rebuild against its timeout, and keeps serving its last successful jobs (up to 30 minutes old) while `/api/health` marks it degraded. Disabled sources (Jooble without an API key) are not retried and are reported as informational in `/api/health`.

The full lane also reads Infostud's adjacent design category (`categories=8`), filtered through the shared taxonomy because it also carries non-IT creative and retail roles; category 8 is optional, so a design-page failure still returns IT results without caching a partial pass. HelloWorld paginates category pages (up to 3 pages per category and at most 4 extra listing requests) only while fewer than its 24-detail budget of relevant cards has been collected, and its fresh lane merges RSS dates into listing cards. LinkedIn's full lane keeps its five spaced role queries (`developer`, `engineer`, `data`, `designer`, `manager`) and 15-minute cache.

The HTTP layer is equally lazy: `/api/jobs` returns a weak `ETag` built from the query signature, snapshot timestamp, response flags, and per-job `Novo` flags; a matching `If-None-Match` gets `304 Not Modified` with no body. Matching uses RFC weak comparison, so the exact `W/"…"` tag, a bare `"…"` tag, any comma-separated list containing it, or `*` all revalidate. Brotli/Gzip compression shrinks full responses. Static assets carry explicit `Cache-Control`: `index.html` is `no-cache`, self-hosted `.woff2` fonts are immutable for a year, and unhashed CSS/JS/favicon keep a 5-minute window. Unknown `/api/*` routes return JSON `404 {"error":"Nepoznata API ruta."}` with `no-store` instead of the SPA shell. The live lane also subscribes to `/api/jobs/stream` (Server-Sent Events): the server publishes only `{ fetchedAt }` when a snapshot finishes, and the browser fetches only then. A `PeriodicTimer` drives the 10s keep-alive pings without allocating a new delay task per loop. If the stream drops, adaptive polling resumes with jitter and exponential backoff (15s live / 60s otherwise, up to 120s; reconnect delays grow 5s → 10s → 20s → 40s and cap at 60s).

### Request Flow
1. **Client** → `GET /api/jobs?role=backend&location=beograd&work=hybrid&levels=senior&days=7`
2. **API** picks the full or live snapshot cache for the role (`days=0` / `days=1`)
   - Fresh and no `refresh=true` → filter from cache and return instantly
   - Stale or `refresh=true` → return cached immediately + trigger one background refresh (or the fresh result directly if the refresh finishes synchronously from warm source caches); the client follows up every 2s (up to 15 times) while `refreshing` is true
   - Missing → parallel fetch all 9 sources → clean, filter, dedupe → cache → return
3. **Client** keeps an SSE subscription in the live `Danas` / 24h lane; the server pushes `{ fetchedAt }` when a rebuild finishes and the client fetches only then. A 120s fallback poll, plus 15s / 60s adaptive polling with jitter and backoff when the stream is unavailable, keeps the UI fresh. Polls send `If-None-Match` and skip rendering on `304`; when the job set changes the client reconciles cards and day rules in place instead of rebuilding the list. Hidden tabs pause polling timers, the freshness tick and SSE, then resume on visibility.

Each snapshot keeps up to 500 active jobs from the last 365 days. `/api/jobs` returns every matching job. The default order is newest-first: real posted dates across all sources lead, estimated Joberty dates sort last. `sort=local` switches to the Serbia-first grouping (local city jobs, then local listings abroad, then remote boards, newest first inside each group). The default window is 7 days; `days=0` means calendar today in Serbia and `days=1` means the rolling last 24 hours. The browser paints the first 20 results and appends 30 per click instead of dropping the tail, caches the last 5 queries (data + per-query ETag) for instant revisits, and revalidates them conditionally.

### Data Quality Rules
- **Expiry:** jobs with `validThrough < now` are dropped when the snapshot is built and again when each response is composed.
- **Dedupe:** key = normalized title + normalized company. Cyrillic/Latin fold together; trailing legal suffixes (`d.o.o.`, `a.d.`, `doo`, `ad`, `llc`, `inc`, `gmbh`, `ltd`, `corp`, `plc`, `co`, `kg`, `rs`, `srbija`, `serbia`) are stripped. Missing/generic companies fall back to `title|id:{job.Id}` so unrelated jobs are never merged. Unlisted companies display as `Firma nije navedena`. When duplicates meet, the winner is chosen by: real posted date over estimated, then newer posted date, then source priority, then richer metadata (salary, more tags, location, work mode, `TechVerified`) so salary/tags/location are not discarded.
- **Serbian dates:** offset-less or date-only values from Serbian boards (Infostud, HelloWorld JSON-LD, Startit listing/deadlines) are normalized through `Europe/Belgrade` (`SerbiaTime`), preserving explicit offsets and UTC/RSS/WordPress `date_gmt` instants. Startit listings carry only an application deadline, so the posted date comes from the WordPress REST API (with RSS `pubDate` fallback) and the deadline is resolved to the local calendar day, rolling into the next year when needed.
- **Estimated dates:** Joberty exposes only an expiry date, so its posted date is derived from it (`expiresAt - 30 days`) and marked `postedAtEstimated: true`. The source remembers the first-seen timestamp per listing in memory and clamps any later estimate to it, so the date never drifts forward across refreshes. The UI shows `≈ Danas` / `≈ Pre 3 dana` and estimated jobs never trigger the „Novo” badge (`IsNew` also rejects estimated dates). The badge only marks real posted dates from the last 24h (recomputed on each response) or jobs that arrived since the previous poll.
- **Salaries:** one Serbian format across boards via `SalaryFormatter` — e.g. `neto 1.200–1.500 EUR / mesec`, `bruto 4.000–4.300 EUR / mesec`, `200.000–300.000 USD / god.`, `od …` / `do …` for single bounds. HelloWorld reads JSON-LD `baseSalary` (values are cents, converted to whole units) plus card/detail text for qualifier, unit and period; Startit/PHP/other text salaries use the shared parser. Unrecognized Jooble text falls back to the raw value.
- **Work mode:** `Remote` = `WorkMode == "Remote"` or remote text in the location; `Hibrid` = `Hybrid`; `Na lokaciji` = explicit `On-site` or a local board (plus Jooble) with no work mode. HelloWorld parses `city | mode` location strings and JSON-LD `TELECOMMUTE`; Infostud uses `workFromHome`/`hybridWork` flags and strips the mode suffix from the city; Startit detects mode text in its location meta. `Remote` location filter uses the same rule. Cards show `Remote` / `Hibrid` / `Na lokaciji`.
- **Remote eligibility:** `RemoteLocation.Classify` returns `Worldwide` / `Europe` / `Restricted`. Worldwide, Europe/EMEA, Serbia/Balkan, pure remote, and mixed lists containing EMEA pass; country-locked roles and any EU/EEA/EU-work-authorization requirement are rejected (Serbia is not in the EU).

### Source Priority (tiebreaker)
`Infostud > HelloWorld > Joberty > LinkedIn > Startit > Jooble > WWR > Remote OK > Jobicy`

---

## Project Structure

```
WebApplication1/
├── Program.cs                    # Minimal API, DI, compression, ETag/304, SSE, /api/health
├── Models/JobModels.cs           # JobPosting, JobSearchResponse, SourceHealth, HealthResponse, SourceFetchResult
├── Formatting/
│   └── SalaryFormatter.cs        # FormatRange / Normalize / NormalizeOrRaw → Serbian salary format
├── Roles/
│   ├── RoleCatalog.cs            # 11 Serbian-labeled roles, keyword matching, TechRelevance
│   ├── SeniorityClassifier.cs    # Title/hint level detection incl. Serbian keywords
│   ├── RemoteLocation.cs         # Worldwide / Europe / Restricted classification
│   ├── JobFilters.cs             # Location + work-mode catalogs and matching (12 cities + Remote/Inostranstvo)
│   ├── JobSourceCatalog.cs       # Local source IDs
│   ├── SerbiaTime.cs             # Europe/Belgrade wall-clock parsing and Serbia local day boundaries
│   └── SerbianText.cs            # Cyrillic→Latin fold, diacritic stripping, token-safe normalize
├── Services/
│   ├── IJobSource.cs             # Source contract: Id, Label, FetchAsync + optional IFreshJobSource
│   ├── JobSearchService.cs       # Parallel fetch, snapshot rules, cache, SWR refresh, last-good fallback, cooldown, health
│   ├── JobSnapshotHub.cs         # In-memory SSE fan-out per role and lane
│   ├── JobResponseETag.cs        # Weak ETag + RFC weak If-None-Match matching
│   ├── SourceHost.cs             # HTTP(S) host allow-list for links parsed from source pages
│   ├── JobDedupe.cs              # Cross-board dedupe key + legal-suffix stripping
│   ├── JobRules.cs               # Pure active/expired and „Novo” rules
│   ├── CacheWarmup.cs            # Keeps `all` hot and refreshes recently used roles every 4 min
│   ├── HelloWorldSource.cs       # Paginated category pages + RSS fresh lane + JSON-LD detail/salary fetch
│   ├── InfostudSource.cs         # Next.js __NEXT_DATA__ payload (IT + design categories, paginated)
│   ├── JobertySource.cs          # Public JSON API (backend.joberty.com) with first-seen date clamping
│   ├── LinkedInSource.cs         # Guest job cards (broad fresh query, 5 spaced full queries, 15m cache, 3m fresh + 10m cooldown)
│   ├── StartitPosloviSource.cs   # Startit Poslovi listing cards + WordPress REST/RSS dates
│   ├── JoobleSource.cs           # Official API (requires key)
│   ├── WeWorkRemotelySource.cs   # 7 category RSS feeds + main feed for the live lane
│   ├── RemoteOkSource.cs         # Public JSON API
│   └── JobicySource.cs           # Public remote jobs API
└── wwwroot/
    ├── index.html                # Serbian editorial shell, job/skeleton templates, filter <dialog>
    ├── favicon.svg               # Paper tile, serif “p”, red period
    ├── fonts/                    # Self-hosted Newsreader Variable: latin + latin-ext, normal + italic
    ├── css/app.css               # „Redakcija” tokens, light/dark, ruled listings, responsive + reduced motion
    └── js/
        ├── theme.js              # Pre-paint theme bootstrap (external so CSP allows no inline scripts)
        └── app.js                # Search, filters, day groups, pending-arrivals pill, filter sheet, SSE + polling, ETag
WebApplication1.Tests/            # xUnit tests for pure logic, source parsers + JobSearchService (497 tests)
serbian-job-finder.slnx           # Solution including app + tests
```

---

## API

| Endpoint | Description |
|----------|-------------|
| `GET /api/roles` | All available role IDs + Serbian labels |
| `GET /api/jobs?role=frontend` | Jobs for role (defaults: all levels, all locations, all work modes, 7 days, newest-first) |
| `GET /api/jobs?role=backend&location=beograd&work=onsite&levels=junior,medior&days=7` | Filtered (applied server-side from the cached snapshot) |
| `GET /api/jobs?role=frontend&refresh=true` | Trigger a background refresh; returns the cached snapshot immediately with `refreshing: true` (waits only if no snapshot exists yet) |
| `GET /api/jobs/stream?role=all&days=0` | Server-Sent Events for the live lane: sends `event: snapshot` with `{ fetchedAt }` when a rebuild finishes, plus `: ping` keep-alives every 10s |
| `GET /api/health` | In-memory source health (no-store) |
| `GET /api/*` (unknown) | `404 {"error":"Nepoznata API ruta."}` JSON with `no-store` (never the SPA shell) |

`/api/jobs` responses carry a weak `ETag`; send it back as `If-None-Match` (exact tag, bare strong form, comma-separated list, or `*`) to get `304 Not Modified` when the snapshot and query have not changed. Weak comparison ignores the `W/` prefix, so proxies that normalize validators do not force a full re-download.

**`/api/jobs` params:**

| Param | Values |
|-------|--------|
| `role` | `all`, `full-stack`, `frontend`, `backend`, `mobile`, `devops`, `qa`, `data`, `security`, `design`, `product` (unknown → `400 {"error":"Nepoznata uloga."}`) |
| `location` | `sve` (default), `beograd`, `novi-sad`, `nis`, `kragujevac`, `subotica`, `cacak`, `kraljevo`, `novi-pazar`, `pancevo`, `zrenjanin`, `sabac`, `uzice`, `remote`, `inostranstvo` (unknown falls back to `sve`) |
| `work` | `sve` (default), `remote`, `hybrid`, `onsite` (unknown falls back to `sve`) |
| `levels` | CSV of `intern`, `junior`, `medior`, `senior` (missing/empty/all four = no filter) |
| `days` | `0` (calendar today in Serbia), `1` (rolling 24h), `7` (default), `14`, `30`, `365`; `0` and `1` select the live fresh lane |
| `sort` | `newest` (default), `local`; `newest` orders by real posted date across sources (estimated dates last); `local` groups Serbian city jobs first |
| `refresh` | `true` to trigger a background refresh |

**Job fields:** `id`, `title`, `company`, `location`, `workMode`, `url`, `sourceId`, `sourceLabel`, `postedAt`, `postedAtEstimated`, `validThrough`, `salary`, `tags`, `seniority`, `isNew`.

**`/api/health` response:** `status` is `starting` (no source checked yet), `ok`, or `degraded` (any enabled source currently failing). Each entry in `sources` carries `id`, `label`, `ok`, `enabled`, `count`, `message`, `lastCheckedAt`, `lastSuccessAt`, `successCount`, `failureCount`. A disabled source (Jooble without a key) is `enabled: false`, `ok: true` and does not degrade the overall status. A board in failure cooldown or serving its last-good jobs still reports `ok: false`; the last failure stays visible until a real fetch succeeds again.

**UI preferences:** `role`, `location`, `work`, `sort`, `levels`, `days` are mirrored into the URL query string and (only preferences) `localStorage` keys `sjf-role`, `sjf-location`, `sjf-work`, `sjf-sort`, `sjf-levels`, `sjf-days`, `sjf-prefs-version`, `sjf-theme`. Changing any filter stores it and runs the search automatically after a 220 ms debounce, so rapid taps coalesce into one request. Older stored `Mesec` / `Lokalno prvo` defaults are ignored once so visitors pick up the newer 7-day newest-first defaults while keeping their role, location, work and level choices. The freshness control is a single 5-way row (`Danas`, `7 dana`, `14 dana`, `30 dana`, `Godina`); a legacy `days=1` (`24 sata`) URL or saved value is mapped to `Danas` (`days=0`), while the API still accepts `days=1` for rolling-24h callers.

---

## Adding a Source

1. Create `NewSource.cs` implementing `IJobSource`: `Id`, `Label`, and `FetchAsync(JobRole, CancellationToken) → Task<SourceFetchResult>`, and cache its results in `IMemoryCache`. Return Serbian user-facing error messages (they are displayed directly in the UI) and use `JobDedupe.UnlistedCompany` for missing companies.
2. If the board can cheaply return only its newest listings, also implement `IFreshJobSource` (`FetchFreshAsync`). The live `Danas` / 24h lane calls that instead of the full fetch; otherwise it falls back to `FetchAsync`.
3. Register it in `Program.cs` in the position it should occupy in `/api/health` and the source chips: `builder.Services.AddSingleton<IJobSource, NewSource>()`. `JobSearchService` fans out every registered `IJobSource` in parallel; no other backend registration is needed.
4. If it is a Serbian board, add its source ID to `JobSourceCatalog.LocalSourceIds` (`Roles/JobSourceCatalog.cs`) and to `SourcePriority` in `JobSearchService.cs`.
5. Add color variables in `css/app.css` for both `:root` and `[data-theme="dark"]` (`--src-newsource`), plus `.source-chip[...]` and `.source-badge[...]` dot rules.
6. Add the source to the `SOURCES` array in `js/app.js` (used for loading chips; results render all sources returned by the API).
7. Optionally add a link in the footer in `index.html`.
8. Validate links parsed from HTML with `SourceHost.IsAllowed(uri, "example.rs")` so a malformed or injected card can only send visitors to the board’s own HTTP(S) hosts.
9. Do not add scrapers on speculation — verify the board live first and keep the source count intentional.

---

## Jooble (Optional)

Free API key at [jooble.org/api/about](https://jooble.org/api/about). Add to `appsettings.json` or set the `JOOBLE_API_KEY` environment variable:

```json
"Jooble": { "ApiKey": "your-key" }
```

Without a key, Jooble shows as `isklj.` in the UI, `enabled: false` in `/api/health`, and the other sources still work.

---

## Tests

`WebApplication1.Tests` is an xUnit project (`net10.0`, 497 tests) covering the pure logic - `SerbianText`, `JobDedupe`, `RemoteLocation`, location/work-mode filters, `RoleCatalog` + `TechRelevance` (Latin and Cyrillic), `RoleTaxonomy`, `SeniorityClassifier`, `SalaryFormatter`, `JobRules` (expiry and 24h „Novo” rules), `SerbiaTime` - plus source parsers (`JobicySource`, `HelloWorldSource` pagination/RSS/salary/detail + inline date fallback and source-host allow-list, `InfostudSource` category/pagination/timezone behavior + source-host allow-list, `LinkedInSource` fresh query + link host allow-list, `JobertySource` first-seen clamping and estimated dates, `StartitPosloviSource` listings/WordPress dates/deadlines), `SourceHost`, `JobResponseETag` (weak comparison, lists, wildcard), `JobSnapshotHub`, and `JobSearchService` behavior with fake `IJobSource`s and a manual `TimeProvider`: snapshot quality rules, dedupe priority, local-first and newest-first ordering, the live `Danas` / 24h lane vs. the full snapshot, Serbian calendar-day cutoff, response-time `isNew` recomputation, server-side filters and source counts, fresh-cache hits, stale-while-revalidate single-flight refresh, last-good fallback on source failure, failure cooldown, active-role tracking, per-lane snapshot timestamps, health states (starting/ok/degraded/disabled), and `RefreshNowAsync`.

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
- **Fonts**: Self-hosted `Newsreader` Variable (latin + latin-ext, normal + italic, ~194 KB) for editorial serif headlines and job titles; system UI sans for controls. No external font requests
