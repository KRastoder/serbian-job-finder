# Serbian Job Finder

A minimal, fast job search for IT roles in Serbia. One page — pick a role, level, and freshness — get live results from 12 Serbian and remote sources.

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
| **12 Sources** | 8 Serbian boards (Infostud, HelloWorld, Joberty, LinkedIn, MojPosao, Bumeran, Jobar, PosloviInfo) + 4 remote (Jooble, We Work Remotely, Remote OK, Jobicy) |
| **Smart Filters** | Role, seniority (intern/junior/medior/senior), posted within (24h – 1 year) |
| **Live Updates** | Auto-refresh every minute; manual **Update** button with stale-while-revalidate |
| **Dark/Light Mode** | System-aware, persisted, no gradients — clean editorial design |
| **Instant Filtering** | 365-day snapshot cached per role; level/date filters apply client-side |
| **Deduplication** | Same title + company = one card; freshest date wins, preferred source as tiebreaker |

---

## Architecture

### Why No Database?
The app answers *"what's fresh right now?"* — live public data. A database adds writes, migrations, and stale rows without speed gains. Instead: **short-lived in-memory caches** per source (4–30 min) + a 2-minute **combined role snapshot** (kept 20 min). Background refresh keeps it warm.

### Cache Layers
```
┌─────────────────────────────────────────────────────────────┐
│  Combined Role Snapshot (2 min fresh / 20 min TTL)          │
│  ├── Infostud (5 min)      ├── HelloWorld (4 min + 12h)    │
│  ├── Joberty (10 min)      ├── LinkedIn (30 min)           │
│  ├── WeWorkRemotely (10m)  ├── Remote OK (4 min)           │
│  ├── Jobicy (10 min)       ├── Jooble (on-demand)          │
│  ├── MojPosao (5 min)      ├── Bumeran (5 min)             │
│  ├── Jobar (5 min)         └── PosloviInfo (5 min)         │
└─────────────────────────────────────────────────────────────┘
```

### Request Flow
1. **Client** → `GET /api/jobs?role=backend&levels=senior&days=7`
2. **API** checks combined snapshot cache
   - Fresh (< 2 min) → return instantly
   - Stale → return cached + trigger background refresh
   - Missing → parallel fetch all 12 sources → dedupe → cache → return
3. **Client** polls every 60s (tab visible only); UI swaps only when job set changes

### Source Priority (tiebreaker)
`Infostud > HelloWorld > Joberty > LinkedIn > MojPosao > Bumeran > Jobar > PosloviInfo > Jooble > WWR > Remote OK > Jobicy`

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
│   ├── JobSearchService.cs    # Orchestrates parallel fetch, dedupe, snapshot cache
│   ├── CacheWarmup.cs         # Pre-fills all roles at startup, refreshes every 4 min
│   ├── HelloWorldSource.cs    # Category pages + JSON-LD detail fetch
│   ├── InfostudSource.cs      # Next.js __NEXT_DATA__ payload
│   ├── JobertySource.cs       # Public JSON API (backend.joberty.com)
│   ├── LinkedInSource.cs      # Guest job cards (5 queries, spaced, 30m cache)
│   ├── JoobleSource.cs        # Official API (requires key)
│   ├── WeWorkRemotelySource.cs# 7 RSS feeds
│   ├── RemoteOkSource.cs      # Public JSON API
│   ├── JobicySource.cs        # Public remote jobs API
│   ├── MojPosaoSource.cs      # HTML scraping (category pages)
│   ├── BumeranSource.cs       # HTML scraping
│   ├── JobarSource.cs         # HTML scraping
│   └── PosloviInfoSource.cs   # HTML scraping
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
| `GET /api/jobs?role=backend&levels=junior,medior&days=7` | Filtered |
| `GET /api/jobs?role=frontend&refresh=true` | Bypass combined cache, rebuild from source caches |

**Params:** `role` (id), `levels` (csv), `days` (1/7/14/30/365), `refresh` (bool)

---

## Adding a Source

1. Create `NewSource.cs` implementing `FetchAsync(JobRole, CancellationToken) → Task<SourceFetchResult>`
2. Register in `Program.cs`: `builder.Services.AddSingleton<NewSource>()`
3. Add to `JobSearchService` constructor + `BuildSnapshotAsync` parallel fetch
4. Add source ID to `LocalSourceIds` if Serbian board
5. Add color variables in `css/app.css` (`--src-newsource`)
6. Add chip in `js/app.ts` `SOURCES` array

---

## Jooble (Optional)

Free API key at [jooble.org/api/about](https://jooble.org/api/about). Add to `appsettings.json` or env:

```json
"Jooble": { "ApiKey": "your-key" }
```

---

## Legal

- Public pages/APIs only, light rate, cached
- Jooble via official API with your key
- LinkedIn guest endpoint — personal use only
- Every card links to original posting; no full descriptions stored
- Remote OK used with attribution per their terms

---

## Tech Stack

- **Backend**: .NET 10, Minimal APIs, `IMemoryCache`, `HttpClient` (HTTP/2, pooled)
- **Frontend**: Vanilla ES modules, CSS custom properties, semantic HTML
- **Parsing**: AngleSharp (HTML), `System.Text.Json` (JSON), LINQ to XML (RSS)
- **Fonts**: `-apple-system, BlinkMacSystemFont, "SF Pro Text", "Segoe UI Variable", Inter, system-ui`