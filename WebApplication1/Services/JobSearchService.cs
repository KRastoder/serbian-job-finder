using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

public sealed class JobSearchService
{
    private const int MaxAgeDays = 365;
    private const int MaxSnapshotJobs = 500;

    // A snapshot is "fresh" for two minutes. After that it is still served
    // instantly while a background refresh checks the boards again. The client
    // polls every minute, so users see fresh data without waiting on it.
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(2);
    // The 24h / "Danas" lane is designed to feel live: snapshots are rebuilt
    // every 20 seconds while targeted source caches keep board traffic light.
    private static readonly TimeSpan FreshLaneFor = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(20);
    private static readonly TimeZoneInfo SerbiaTimeZone = ResolveSerbiaTimeZone();
    // A board that just failed is retried after this cooldown, so one dead
    // endpoint cannot stall every role rebuild against the same timeout.
    private static readonly TimeSpan SourceFailureCooldown = TimeSpan.FromMinutes(2);

    private readonly IReadOnlyList<IJobSource> _sources;
    private readonly IMemoryCache _cache;
    private readonly ILogger<JobSearchService> _logger;
    private readonly TimeProvider _time;
    private readonly CancellationToken _stopping;
    private readonly ConcurrentDictionary<string, Lazy<Task<SearchSnapshot>>> _refreshes = new();
    private readonly ConcurrentDictionary<string, SourceHealthState> _health = new(StringComparer.Ordinal);

    public JobSearchService(
        IEnumerable<IJobSource> sources,
        IMemoryCache cache,
        ILogger<JobSearchService> logger,
        TimeProvider timeProvider,
        IHostApplicationLifetime? lifetime = null)
    {
        _sources = sources.ToList();
        _cache = cache;
        _logger = logger;
        _time = timeProvider;
        _stopping = lifetime?.ApplicationStopping ?? CancellationToken.None;
    }

    public async Task<JobSearchResponse> SearchAsync(
        JobRole role,
        IReadOnlySet<string>? levels,
        string? location,
        string? work,
        int days,
        bool forceRefresh,
        bool newestFirst,
        CancellationToken cancellationToken)
    {
        days = Math.Clamp(days, 0, MaxAgeDays);
        var locationId = JobLocationCatalog.NormalizeId(location);
        var workId = WorkModeCatalog.NormalizeId(work);
        var fresh = days <= 1;
        var cacheKey = $"search:v5:{role.Id}:{(fresh ? "fresh" : "full")}";
        var freshFor = fresh ? FreshLaneFor : FreshFor;

        if (_cache.TryGetValue(cacheKey, out SearchSnapshot? cached)
            && cached is not null)
        {
            if (!forceRefresh && _time.GetUtcNow() - cached.FetchedAt < freshFor)
            {
                if (IsRefreshing(cacheKey))
                {
                    // A background refresh is still running from a previous
                    // stale or manual refresh; keep polling clients informed.
                    return Compose(
                        cached, role, levels, locationId, workId, days, newestFirst,
                        cached: true, refreshing: true);
                }

                // Pick up a snapshot that may have just finished refreshing.
                if (_cache.TryGetValue(cacheKey, out SearchSnapshot? latest) && latest is not null)
                {
                    cached = latest;
                }

                return Compose(
                    cached, role, levels, locationId, workId, days, newestFirst,
                    cached: true, refreshing: false);
            }

            // Stale-while-revalidate: return the cached snapshot immediately
            // and let a single background task rebuild it. This also covers
            // explicit refreshes, so a search never waits on slow boards.
            var refresh = StartRefresh(role, cacheKey, fresh);
            Observe(refresh);

            if (refresh.IsCompletedSuccessfully)
            {
                return Compose(
                    refresh.Result, role, levels, locationId, workId, days, newestFirst,
                    cached: false, refreshing: false);
            }

            return Compose(
                cached,
                role,
                levels,
                locationId,
                workId,
                days,
                newestFirst,
                cached: true,
                refreshing: !refresh.IsCompleted);
        }

        var task = StartRefresh(role, cacheKey, fresh);

        try
        {
            var snapshot = await task.WaitAsync(cancellationToken);
            return Compose(
                snapshot, role, levels, locationId, workId, days, newestFirst,
                cached: false, refreshing: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
    }

    /// <summary>
    /// Rebuilds the role snapshot and waits for the result. Used by the
    /// background warmup; HTTP requests use <see cref="SearchAsync"/> so they
    /// never block on a refresh once a snapshot exists.
    /// </summary>
    public async Task<JobSearchResponse> RefreshNowAsync(JobRole role, CancellationToken cancellationToken)
    {
        var cacheKey = $"search:v5:{role.Id}:full";
        var task = StartRefresh(role, cacheKey, fresh: false);
        var snapshot = await task.WaitAsync(cancellationToken);
        return Compose(
            snapshot,
            role,
            null,
            JobLocationCatalog.All,
            WorkModeCatalog.All,
            MaxAgeDays,
            newestFirst: false,
            cached: false,
            refreshing: false);
    }

    /// <summary>
    /// Last observed status of every board, kept in memory by the search
    /// service. Disabled sources (Jooble without an API key) are reported as
    /// informational and do not degrade the overall status.
    /// </summary>
    public HealthResponse GetHealth()
    {
        var now = _time.GetUtcNow();
        var sources = _sources
            .Select(source =>
            {
                if (_health.TryGetValue(source.Id, out var state))
                {
                    return new SourceHealth(
                        source.Id,
                        source.Label,
                        state.Ok,
                        state.Enabled,
                        state.Count,
                        state.Message,
                        state.LastCheckedAt,
                        state.LastSuccessAt,
                        state.SuccessCount,
                        state.FailureCount);
                }

                // Not checked yet; the overall status is "starting" until the
                // first snapshot finishes.
                return new SourceHealth(
                    source.Id,
                    source.Label,
                    Ok: true,
                    Enabled: true,
                    Count: 0,
                    Message: null,
                    LastCheckedAt: null,
                    LastSuccessAt: null,
                    SuccessCount: 0,
                    FailureCount: 0);
            })
            .ToList();

        var anyChecked = sources.Any(source => source.LastCheckedAt is not null);
        var degraded = sources.Any(source => source.Enabled && !source.Ok);
        var status = !anyChecked ? "starting" : degraded ? "degraded" : "ok";

        return new HealthResponse(status, now, sources);
    }

    private bool IsRefreshing(string cacheKey) =>
        _refreshes.TryGetValue(cacheKey, out var refresh)
        && refresh.IsValueCreated
        && !refresh.Value.IsCompleted;

    private Task<SearchSnapshot> StartRefresh(JobRole role, string cacheKey, bool fresh)
    {
        var lazy = _refreshes.GetOrAdd(
            cacheKey,
            _ => new Lazy<Task<SearchSnapshot>>(
                () => RefreshAndCacheAsync(role, cacheKey, fresh),
                LazyThreadSafetyMode.ExecutionAndPublication));

        return lazy.Value;
    }

    private async Task<SearchSnapshot> RefreshAndCacheAsync(JobRole role, string cacheKey, bool fresh)
    {
        try
        {
            var snapshot = await BuildSnapshotAsync(role, fresh, _stopping);
            _cache.Set(cacheKey, snapshot, KeepFor);
            return snapshot;
        }
        finally
        {
            _refreshes.TryRemove(cacheKey, out _);
        }
    }

    private async Task<SearchSnapshot> BuildSnapshotAsync(
        JobRole role,
        bool fresh,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();

        // Registration order is the display order, so health output and source
        // chips stay stable without a second hard-coded source list.
        var fetches = _sources
            .Select(source => SafeFetchAsync(
                source.Id,
                source.Label,
                () => fresh && source is IFreshJobSource freshSource
                    ? freshSource.FetchFreshAsync(role, cancellationToken)
                    : source.FetchAsync(role, cancellationToken),
                cancellationToken))
            .ToArray();

        var results = await Task.WhenAll(fetches);
        var sourceResults = _sources
            .Select((source, index) => (source.Id, source.Label, Result: results[index]))
            .ToList();

        var now = _time.GetUtcNow();
        var cutoff = now.AddDays(-MaxAgeDays);

        var jobs = sourceResults
            .SelectMany(source => source.Result.Jobs)
            // Every card promises a posted date. Listings without one, or
            // older than a year, or past their application deadline are not
            // useful here.
            .Where(job => JobRules.IsActive(job, now, cutoff))
            // General boards occasionally slip a non-technical role into
            // their IT category; the title must still look like a tech role,
            // unless a curated source taxonomy (Infostud position, Joberty
            // domain) already confirmed the listing as IT.
            .Where(job => job.TechVerified || TechRelevance.IsTech(job.Title))
            .GroupBy(JobDedupe.Key, StringComparer.Ordinal)
            .Select(group => group
                .OrderByDescending(job => job.PostedAt ?? DateTimeOffset.MinValue)
                .ThenByDescending(SourcePriority)
                .First())
            .OrderByDescending(LocalRelevance)
            .ThenByDescending(job => job.PostedAt ?? DateTimeOffset.MinValue)
            .ThenByDescending(job => job.ValidThrough ?? DateTimeOffset.MinValue)
            .Take(MaxSnapshotJobs)
            .Select(job => job with
            {
                // Estimated dates (Joberty) must never trigger the "Novo"
                // badge; only a real, recent posted date counts as new.
                IsNew = JobRules.IsNew(job, now)
            })
            .ToList();

        var sources = sourceResults
            .Select(source => BuildStatus(source.Id, source.Label, source.Result))
            .ToList();

        var snapshot = new SearchSnapshot(jobs, sources, now);

        _logger.LogInformation(
            "Search {Role}: {Count} jobs cached in {Elapsed} ms ({Sources})",
            role.Id,
            jobs.Count,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            string.Join(", ", sourceResults.Select(source =>
                $"{source.Label} {source.Result.Jobs.Count}")));

        return snapshot;
    }

    private JobSearchResponse Compose(
        SearchSnapshot snapshot,
        JobRole role,
        IReadOnlySet<string>? levels,
        string locationId,
        string workId,
        int days,
        bool newestFirst,
        bool cached,
        bool refreshing)
    {
        var now = _time.GetUtcNow();
        var cutoff = CutoffFor(now, days);

        // Return the whole filtered snapshot. "newestFirst" is the default:
        // real posted dates lead across every source and estimated dates sort
        // last. "local" keeps the Serbia-first grouping (local city jobs, then
        // local listings abroad, then remote boards, newest first inside each
        // group) for users who explicitly choose it.
        var filtered = snapshot.Jobs
            .Where(job => JobRules.IsActive(job, now, cutoff))
            .Where(job => levels is null || levels.Contains(job.Seniority))
            .Where(job => JobLocationCatalog.Matches(job, locationId))
            .Where(job => WorkModeCatalog.Matches(job, workId))
            // Recompute the rolling 24h "Novo" flag at response time so a
            // cached snapshot never keeps the badge on an older listing.
            .Select(job => job with { IsNew = JobRules.IsNew(job, now) });

        var jobs = (newestFirst
                ? filtered
                    .OrderBy(job => job.PostedAtEstimated)
                    .ThenByDescending(job => job.PostedAt ?? DateTimeOffset.MinValue)
                    .ThenByDescending(LocalRelevance)
                    .ThenByDescending(job => job.ValidThrough ?? DateTimeOffset.MinValue)
                : filtered
                    .OrderByDescending(LocalRelevance)
                    .ThenByDescending(job => job.PostedAt ?? DateTimeOffset.MinValue)
                    .ThenByDescending(job => job.ValidThrough ?? DateTimeOffset.MinValue))
            .ToList();

        // Source chips count every matching listing, not only what fits in a
        // first render batch.
        var sources = snapshot.Sources
            .Select(source => source with
            {
                Count = jobs.Count(job => job.SourceId == source.Id)
            })
            .ToList();

        return new JobSearchResponse(
            role.Id,
            role.Label,
            jobs,
            sources,
            snapshot.FetchedAt,
            cached,
            refreshing);
    }

    private void Observe(Task<SearchSnapshot> task)
    {
        _ = task.ContinueWith(
            completed =>
            {
                var exception = completed.Exception?.GetBaseException();

                if (exception is not null)
                {
                    _logger.LogWarning(exception, "Background job refresh failed");
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task<SourceFetchResult> SafeFetchAsync(
        string sourceId,
        string sourceName,
        Func<Task<SourceFetchResult>> fetch,
        CancellationToken cancellationToken)
    {
        var failureKey = $"source-unavailable:v1:{sourceId}";

        if (_cache.TryGetValue(failureKey, out SourceFetchResult? unavailable)
            && unavailable is not null)
        {
            // The board failed recently; skip it until the cooldown expires
            // instead of paying its timeout on every role rebuild. The last
            // failure stays visible in /api/health until a real fetch succeeds.
            return unavailable;
        }

        var started = Stopwatch.GetTimestamp();

        try
        {
            var result = await fetch();
            var elapsed = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            if (result.Enabled && result.Error is not null)
            {
                _cache.Set(failureKey, result, SourceFailureCooldown);
                _logger.LogInformation(
                    "{Source} unavailable in {Elapsed} ms: {Error}",
                    sourceName,
                    elapsed,
                    result.Error);
            }
            else
            {
                _logger.LogDebug(
                    "{Source} returned {Count} jobs in {Elapsed} ms",
                    sourceName,
                    result.Jobs.Count,
                    elapsed);
            }

            RecordSourceResult(sourceId, result);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "{Source} failed unexpectedly", sourceName);
            var result = SourceFetchResult.Empty(error: $"{sourceName} trenutno nije dostupan.");
            _cache.Set(failureKey, result, SourceFailureCooldown);
            RecordSourceResult(sourceId, result);
            return result;
        }
    }

    private void RecordSourceResult(string sourceId, SourceFetchResult result)
    {
        var now = _time.GetUtcNow();
        var success = result.Enabled && result.Error is null;
        var failure = result.Enabled && result.Error is not null;

        _health.AddOrUpdate(
            sourceId,
            _ => new SourceHealthState(
                Ok: !failure,
                result.Enabled,
                result.Jobs.Count,
                result.Error,
                LastCheckedAt: now,
                LastSuccessAt: success ? now : null,
                SuccessCount: success ? 1 : 0,
                FailureCount: failure ? 1 : 0),
            (_, old) => new SourceHealthState(
                Ok: !failure,
                result.Enabled,
                result.Jobs.Count,
                result.Error,
                LastCheckedAt: now,
                LastSuccessAt: success ? now : old.LastSuccessAt,
                SuccessCount: old.SuccessCount + (success ? 1 : 0),
                FailureCount: old.FailureCount + (failure ? 1 : 0)));
    }

    private static JobSourceStatus BuildStatus(
        string id,
        string label,
        SourceFetchResult result)
    {
        var ok = result.Enabled ? result.Error is null : true;
        return new JobSourceStatus(id, label, ok, result.Enabled, 0, result.Error);
    }

    private static DateTimeOffset CutoffFor(DateTimeOffset now, int days)
    {
        if (days > 0)
        {
            return now.AddDays(-days);
        }

        // days == 0 means "Danas": calendar today in Serbia, not a rolling
        // 24-hour window, so a job posted last night is not counted as today.
        var localNow = TimeZoneInfo.ConvertTime(now, SerbiaTimeZone);
        var localMidnight = DateTime.SpecifyKind(localNow.Date, DateTimeKind.Unspecified);
        var offset = SerbiaTimeZone.GetUtcOffset(localMidnight);
        return new DateTimeOffset(localMidnight, offset).ToUniversalTime();
    }

    private static TimeZoneInfo ResolveSerbiaTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Belgrade");
        }
        catch (Exception exception) when (
            exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone(
                "Europe/Belgrade",
                TimeSpan.FromHours(1),
                "Serbia",
                "Serbia Standard Time");
        }
    }

    private static int LocalRelevance(JobPosting job)
    {
        if (!JobSourceCatalog.IsLocal(job.SourceId))
        {
            return 0;
        }

        // HelloWorld lists roles abroad under "Inostranstvo". Keep them as a
        // fallback, but let jobs based in Serbian cities lead the page.
        return JobLocationCatalog.IsAbroad(job) ? 1 : 2;
    }

    private static int SourcePriority(JobPosting job) => job.SourceId switch
    {
        "infostud" => 8,
        "helloworld" => 7,
        "joberty" => 6,
        "linkedin" => 5,
        "jooble" => 4,
        "wwr" => 3,
        "remoteok" => 2,
        "jobicy" => 1,
        _ => 0
    };

    private sealed record SourceHealthState(
        bool Ok,
        bool Enabled,
        int Count,
        string? Message,
        DateTimeOffset LastCheckedAt,
        DateTimeOffset? LastSuccessAt,
        int SuccessCount,
        int FailureCount);

    private sealed record SearchSnapshot(
        IReadOnlyList<JobPosting> Jobs,
        IReadOnlyList<JobSourceStatus> Sources,
        DateTimeOffset FetchedAt);
}
