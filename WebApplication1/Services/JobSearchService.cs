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
    private const int MaxResponseJobs = 120;
    private const int LocalResponseJobs = 85;

    private static readonly (string Id, string Label)[] SourceDefinitions =
    [
        ("helloworld", "HelloWorld"),
        ("infostud", "Infostud"),
        ("joberty", "Joberty"),
        ("linkedin", "LinkedIn"),
        ("jooble", "Jooble"),
        ("wwr", "We Work Remotely"),
        ("remoteok", "Remote OK"),
        ("jobicy", "Jobicy")
    ];

    // A snapshot is "fresh" for two minutes. After that it is still served
    // instantly while a background refresh checks the boards again. The client
    // polls every minute, so users see fresh data without waiting on it.
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(20);
    // A board that just failed is retried after this cooldown, so one dead
    // endpoint cannot stall every role rebuild against the same timeout.
    private static readonly TimeSpan SourceFailureCooldown = TimeSpan.FromMinutes(2);

    private readonly HelloWorldSource _helloWorld;
    private readonly InfostudSource _infostud;
    private readonly JobertySource _joberty;
    private readonly LinkedInSource _linkedIn;
    private readonly JoobleSource _jooble;
    private readonly WeWorkRemotelySource _weWorkRemotely;
    private readonly RemoteOkSource _remoteOk;
    private readonly JobicySource _jobicy;
    private readonly IMemoryCache _cache;
    private readonly ILogger<JobSearchService> _logger;
    private readonly ConcurrentDictionary<string, Lazy<Task<SearchSnapshot>>> _refreshes = new();
    private readonly ConcurrentDictionary<string, SourceHealthState> _health = new(StringComparer.Ordinal);

    public JobSearchService(
        HelloWorldSource helloWorld,
        InfostudSource infostud,
        JobertySource joberty,
        LinkedInSource linkedIn,
        JoobleSource jooble,
        WeWorkRemotelySource weWorkRemotely,
        RemoteOkSource remoteOk,
        JobicySource jobicy,
        IMemoryCache cache,
        ILogger<JobSearchService> logger)
    {
        _helloWorld = helloWorld;
        _infostud = infostud;
        _joberty = joberty;
        _linkedIn = linkedIn;
        _jooble = jooble;
        _weWorkRemotely = weWorkRemotely;
        _remoteOk = remoteOk;
        _jobicy = jobicy;
        _cache = cache;
        _logger = logger;
    }

    public async Task<JobSearchResponse> SearchAsync(
        JobRole role,
        IReadOnlySet<string>? levels,
        string? location,
        string? work,
        int days,
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        days = Math.Clamp(days, 1, MaxAgeDays);
        var locationId = JobLocationCatalog.NormalizeId(location);
        var workId = WorkModeCatalog.NormalizeId(work);
        var cacheKey = $"search:v4:{role.Id}";

        if (_cache.TryGetValue(cacheKey, out SearchSnapshot? cached)
            && cached is not null)
        {
            if (!forceRefresh && DateTimeOffset.UtcNow - cached.FetchedAt < FreshFor)
            {
                if (IsRefreshing(role.Id))
                {
                    // A background refresh is still running from a previous
                    // stale or manual refresh; keep polling clients informed.
                    return Compose(
                        cached, role, levels, locationId, workId, days, cached: true, refreshing: true);
                }

                // Pick up a snapshot that may have just finished refreshing.
                if (_cache.TryGetValue(cacheKey, out SearchSnapshot? latest) && latest is not null)
                {
                    cached = latest;
                }

                return Compose(
                    cached, role, levels, locationId, workId, days, cached: true, refreshing: false);
            }

            // Stale-while-revalidate: return the cached snapshot immediately
            // and let a single background task rebuild it. This also covers
            // explicit refreshes, so a search never waits on slow boards.
            var refresh = StartRefresh(role, cacheKey);
            Observe(refresh);

            if (refresh.IsCompletedSuccessfully)
            {
                return Compose(
                    refresh.Result, role, levels, locationId, workId, days, cached: false, refreshing: false);
            }

            return Compose(
                cached,
                role,
                levels,
                locationId,
                workId,
                days,
                cached: true,
                refreshing: !refresh.IsCompleted);
        }

        var task = StartRefresh(role, cacheKey);

        try
        {
            var snapshot = await task.WaitAsync(cancellationToken);
            return Compose(
                snapshot, role, levels, locationId, workId, days, cached: false, refreshing: false);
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
        var cacheKey = $"search:v4:{role.Id}";
        var task = StartRefresh(role, cacheKey);
        var snapshot = await task.WaitAsync(cancellationToken);
        return Compose(
            snapshot,
            role,
            null,
            JobLocationCatalog.All,
            WorkModeCatalog.All,
            MaxAgeDays,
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
        var now = DateTimeOffset.UtcNow;
        var sources = SourceDefinitions
            .Select(definition =>
            {
                if (_health.TryGetValue(definition.Id, out var state))
                {
                    return new SourceHealth(
                        definition.Id,
                        definition.Label,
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
                    definition.Id,
                    definition.Label,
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

    private bool IsRefreshing(string roleId) =>
        _refreshes.TryGetValue(roleId, out var refresh)
        && refresh.IsValueCreated
        && !refresh.Value.IsCompleted;

    private Task<SearchSnapshot> StartRefresh(JobRole role, string cacheKey)
    {
        var lazy = _refreshes.GetOrAdd(
            role.Id,
            _ => new Lazy<Task<SearchSnapshot>>(
                () => RefreshAndCacheAsync(role, cacheKey),
                LazyThreadSafetyMode.ExecutionAndPublication));

        return lazy.Value;
    }

    private async Task<SearchSnapshot> RefreshAndCacheAsync(JobRole role, string cacheKey)
    {
        try
        {
            var snapshot = await BuildSnapshotAsync(role, CancellationToken.None);
            _cache.Set(cacheKey, snapshot, KeepFor);
            return snapshot;
        }
        finally
        {
            _refreshes.TryRemove(role.Id, out _);
        }
    }

    private async Task<SearchSnapshot> BuildSnapshotAsync(
        JobRole role,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();

        var helloWorldTask = SafeFetchAsync(
            "helloworld",
            "HelloWorld",
            () => _helloWorld.FetchAsync(role, cancellationToken),
            cancellationToken);

        var infostudTask = SafeFetchAsync(
            "infostud",
            "Infostud",
            () => _infostud.FetchAsync(role, cancellationToken),
            cancellationToken);

        var jobertyTask = SafeFetchAsync(
            "joberty",
            "Joberty",
            () => _joberty.FetchAsync(role, cancellationToken),
            cancellationToken);

        var linkedInTask = SafeFetchAsync(
            "linkedin",
            "LinkedIn",
            () => _linkedIn.FetchAsync(role, cancellationToken),
            cancellationToken);

        var joobleTask = SafeFetchAsync(
            "jooble",
            "Jooble",
            () => _jooble.FetchAsync(role, cancellationToken),
            cancellationToken);

        var weWorkRemotelyTask = SafeFetchAsync(
            "wwr",
            "We Work Remotely",
            () => _weWorkRemotely.FetchAsync(role, cancellationToken),
            cancellationToken);

        var remoteOkTask = SafeFetchAsync(
            "remoteok",
            "Remote OK",
            () => _remoteOk.FetchAsync(role, cancellationToken),
            cancellationToken);

        var jobicyTask = SafeFetchAsync(
            "jobicy",
            "Jobicy",
            () => _jobicy.FetchAsync(role, cancellationToken),
            cancellationToken);

        var results = await Task.WhenAll(
            helloWorldTask,
            infostudTask,
            jobertyTask,
            linkedInTask,
            joobleTask,
            weWorkRemotelyTask,
            remoteOkTask,
            jobicyTask);

        var sourceResults = new (string Id, string Label, SourceFetchResult Result)[]
        {
            ("helloworld", "HelloWorld", results[0]),
            ("infostud", "Infostud", results[1]),
            ("joberty", "Joberty", results[2]),
            ("linkedin", "LinkedIn", results[3]),
            ("jooble", "Jooble", results[4]),
            ("wwr", "We Work Remotely", results[5]),
            ("remoteok", "Remote OK", results[6]),
            ("jobicy", "Jobicy", results[7])
        };

        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddDays(-MaxAgeDays);

        var jobs = sourceResults
            .SelectMany(source => source.Result.Jobs)
            // Every card promises a posted date. Listings without one, or
            // older than a year, or past their application deadline are not
            // useful here.
            .Where(job => JobRules.IsActive(job, now, cutoff))
            // General boards occasionally slip a non-technical role into
            // their IT category; the title must still look like a tech role.
            .Where(job => TechRelevance.IsTech(job.Title))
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
            "Search {Role}: {Count} jobs cached in {Elapsed} ms (HelloWorld {HelloWorld}, Infostud {Infostud}, Joberty {Joberty}, LinkedIn {LinkedIn}, Jooble {Jooble}, WWR {Wwr}, RemoteOK {RemoteOk}, Jobicy {Jobicy})",
            role.Id,
            jobs.Count,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            results[0].Jobs.Count,
            results[1].Jobs.Count,
            results[2].Jobs.Count,
            results[3].Jobs.Count,
            results[4].Jobs.Count,
            results[5].Jobs.Count,
            results[6].Jobs.Count,
            results[7].Jobs.Count);

        return snapshot;
    }

    private static JobSearchResponse Compose(
        SearchSnapshot snapshot,
        JobRole role,
        IReadOnlySet<string>? levels,
        string locationId,
        string workId,
        int days,
        bool cached,
        bool refreshing)
    {
        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddDays(-days);

        var filtered = snapshot.Jobs
            .Where(job => JobRules.IsActive(job, now, cutoff))
            .Where(job => levels is null || levels.Contains(job.Seniority))
            .Where(job => JobLocationCatalog.Matches(job, locationId))
            .Where(job => WorkModeCatalog.Matches(job, workId))
            .ToList();

        // Local Serbian boards get the first 85 slots. Remote roles fill the
        // rest, so the page stays local-first without hiding remote work when
        // there are only a handful of local matches.
        var local = filtered
            .Where(job => JobSourceCatalog.IsLocal(job.SourceId))
            .OrderByDescending(LocalRelevance)
            .ThenByDescending(job => job.PostedAt ?? DateTimeOffset.MinValue)
            .Take(LocalResponseJobs)
            .ToList();

        var remote = filtered
            .Where(job => !JobSourceCatalog.IsLocal(job.SourceId))
            .OrderByDescending(job => job.PostedAt ?? DateTimeOffset.MinValue)
            .Take(MaxResponseJobs - local.Count)
            .ToList();

        var jobs = local.Concat(remote).ToList();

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
        var now = DateTimeOffset.UtcNow;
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
