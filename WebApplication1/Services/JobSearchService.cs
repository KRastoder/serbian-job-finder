using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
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

    private static readonly HashSet<string> LocalSourceIds =
        new(StringComparer.Ordinal) { "infostud", "helloworld", "joberty", "linkedin", "mojposao", "bumeran", "jobar", "poslovinfo" };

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
    private readonly MojPosaoSource _mojPosao;
    private readonly BumeranSource _bumeran;
    private readonly JobarSource _jobar;
    private readonly PosloviInfoSource _posloviInfo;
    private readonly IMemoryCache _cache;
    private readonly ILogger<JobSearchService> _logger;
    private readonly ConcurrentDictionary<string, Lazy<Task<SearchSnapshot>>> _refreshes = new();

    public JobSearchService(
        HelloWorldSource helloWorld,
        InfostudSource infostud,
        JobertySource joberty,
        LinkedInSource linkedIn,
        JoobleSource jooble,
        WeWorkRemotelySource weWorkRemotely,
        RemoteOkSource remoteOk,
        JobicySource jobicy,
        MojPosaoSource mojPosao,
        BumeranSource bumeran,
        JobarSource jobar,
        PosloviInfoSource posloviInfo,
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
        _mojPosao = mojPosao;
        _bumeran = bumeran;
        _jobar = jobar;
        _posloviInfo = posloviInfo;
        _cache = cache;
        _logger = logger;
    }

    public async Task<JobSearchResponse> SearchAsync(
        JobRole role,
        IReadOnlySet<string>? levels,
        int days,
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        days = Math.Clamp(days, 1, MaxAgeDays);
        var cacheKey = $"search:v3:{role.Id}";

        if (_cache.TryGetValue(cacheKey, out SearchSnapshot? cached)
            && cached is not null)
        {
            if (!forceRefresh && DateTimeOffset.UtcNow - cached.FetchedAt < FreshFor)
            {
                if (IsRefreshing(role.Id))
                {
                    // A background refresh is still running from a previous
                    // stale or manual refresh; keep polling clients informed.
                    return Compose(cached, role, levels, days, cached: true, refreshing: true);
                }

                // Pick up a snapshot that may have just finished refreshing.
                if (_cache.TryGetValue(cacheKey, out SearchSnapshot? latest) && latest is not null)
                {
                    cached = latest;
                }

                return Compose(cached, role, levels, days, cached: true, refreshing: false);
            }

            // Stale-while-revalidate: return the cached snapshot immediately
            // and let a single background task rebuild it. This also covers
            // explicit refreshes, so a search never waits on slow boards.
            var refresh = StartRefresh(role, cacheKey);
            Observe(refresh);

            if (refresh.IsCompletedSuccessfully)
            {
                return Compose(refresh.Result, role, levels, days, cached: false, refreshing: false);
            }

            return Compose(
                cached,
                role,
                levels,
                days,
                cached: true,
                refreshing: !refresh.IsCompleted);
        }

        var task = StartRefresh(role, cacheKey);

        try
        {
            var snapshot = await task.WaitAsync(cancellationToken);
            return Compose(snapshot, role, levels, days, cached: false, refreshing: false);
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
        var cacheKey = $"search:v3:{role.Id}";
        var task = StartRefresh(role, cacheKey);
        var snapshot = await task.WaitAsync(cancellationToken);
        return Compose(snapshot, role, null, MaxAgeDays, cached: false, refreshing: false);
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

        var mojPosaoTask = SafeFetchAsync(
            "mojposao",
            "MojPosao",
            () => _mojPosao.FetchAsync(role, cancellationToken),
            cancellationToken);

        var bumeranTask = SafeFetchAsync(
            "bumeran",
            "Bumeran",
            () => _bumeran.FetchAsync(role, cancellationToken),
            cancellationToken);

        var jobarTask = SafeFetchAsync(
            "jobar",
            "Jobar",
            () => _jobar.FetchAsync(role, cancellationToken),
            cancellationToken);

        var posloviInfoTask = SafeFetchAsync(
            "poslovinfo",
            "PosloviInfo",
            () => _posloviInfo.FetchAsync(role, cancellationToken),
            cancellationToken);

        var results = await Task.WhenAll(
            helloWorldTask,
            infostudTask,
            jobertyTask,
            linkedInTask,
            joobleTask,
            weWorkRemotelyTask,
            remoteOkTask,
            jobicyTask,
            mojPosaoTask,
            bumeranTask,
            jobarTask,
            posloviInfoTask);

        var sourceResults = new (string Id, string Label, SourceFetchResult Result)[]
        {
            ("helloworld", "HelloWorld", results[0]),
            ("infostud", "Infostud", results[1]),
            ("joberty", "Joberty", results[2]),
            ("linkedin", "LinkedIn", results[3]),
            ("jooble", "Jooble", results[4]),
            ("wwr", "We Work Remotely", results[5]),
            ("remoteok", "Remote OK", results[6]),
            ("jobicy", "Jobicy", results[7]),
            ("mojposao", "MojPosao", results[8]),
            ("bumeran", "Bumeran", results[9]),
            ("jobar", "Jobar", results[10]),
            ("poslovinfo", "PosloviInfo", results[11])
        };

        var cutoff = DateTimeOffset.UtcNow.AddDays(-MaxAgeDays);
        var now = DateTimeOffset.UtcNow;

        var jobs = sourceResults
            .SelectMany(source => source.Result.Jobs)
            // Every card promises a posted date. Listings without one, and
            // listings older than a year, are not useful here.
            .Where(job => job.PostedAt is { } postedAt && postedAt >= cutoff)
            // General boards occasionally slip a non-technical role into
            // their IT category; the title must still look like a tech role.
            .Where(job => TechRelevance.IsTech(job.Title))
            .GroupBy(DedupKey, StringComparer.Ordinal)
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
                IsNew = job.PostedAt is { } postedAt
                    && postedAt >= now.AddDays(-3)
            })
            .ToList();

        var sources = sourceResults
            .Select(source => BuildStatus(source.Id, source.Label, source.Result))
            .ToList();

        var snapshot = new SearchSnapshot(jobs, sources, now);

        _logger.LogInformation(
            "Search {Role}: {Count} jobs cached in {Elapsed} ms (HelloWorld {HelloWorld}, Infostud {Infostud}, Joberty {Joberty}, LinkedIn {LinkedIn}, Jooble {Jooble}, WWR {Wwr}, RemoteOK {RemoteOk}, Jobicy {Jobicy}, MojPosao {MojPosao}, Bumeran {Bumeran}, Jobar {Jobar}, PosloviInfo {PosloviInfo})",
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
            results[7].Jobs.Count,
            results[8].Jobs.Count,
            results[9].Jobs.Count,
            results[10].Jobs.Count,
            results[11].Jobs.Count);

        return snapshot;
    }

    private static JobSearchResponse Compose(
        SearchSnapshot snapshot,
        JobRole role,
        IReadOnlySet<string>? levels,
        int days,
        bool cached,
        bool refreshing)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-days);

        var filtered = snapshot.Jobs
            .Where(job => job.PostedAt is { } postedAt && postedAt >= cutoff)
            .Where(job => levels is null || levels.Contains(job.Seniority))
            .ToList();

        // Local Serbian boards get the first 85 slots. Remote roles fill the
        // rest, so the page stays local-first without hiding remote work when
        // there are only a handful of local matches.
        var local = filtered
            .Where(job => IsLocalSource(job.SourceId))
            .OrderByDescending(LocalRelevance)
            .ThenByDescending(job => job.PostedAt ?? DateTimeOffset.MinValue)
            .Take(LocalResponseJobs)
            .ToList();

        var remote = filtered
            .Where(job => !IsLocalSource(job.SourceId))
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
            // instead of paying its timeout on every role rebuild.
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

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "{Source} failed unexpectedly", sourceName);
            var result = SourceFetchResult.Empty(error: $"{sourceName} failed unexpectedly.");
            _cache.Set(failureKey, result, SourceFailureCooldown);
            return result;
        }
    }

    private static JobSourceStatus BuildStatus(
        string id,
        string label,
        SourceFetchResult result)
    {
        var ok = result.Enabled ? result.Error is null : true;
        return new JobSourceStatus(id, label, ok, result.Enabled, 0, result.Error);
    }

    private static bool IsLocalSource(string sourceId) =>
        LocalSourceIds.Contains(sourceId);

    private static int LocalRelevance(JobPosting job)
    {
        if (!IsLocalSource(job.SourceId))
        {
            return 0;
        }

        // HelloWorld lists roles abroad under "Inostranstvo". Keep them as a
        // fallback, but let jobs based in Serbian cities lead the page.
        return job.Location?.Contains("inostranstvo", StringComparison.OrdinalIgnoreCase) == true
            ? 1
            : 2;
    }

    private static int SourcePriority(JobPosting job) => job.SourceId switch
    {
        "infostud" => 12,
        "helloworld" => 11,
        "joberty" => 10,
        "linkedin" => 9,
        "mojposao" => 8,
        "bumeran" => 7,
        "jobar" => 6,
        "poslovinfo" => 5,
        "jooble" => 4,
        "wwr" => 3,
        "remoteok" => 2,
        "jobicy" => 1,
        _ => 0
    };

    private static string DedupKey(JobPosting job)
    {
        // The same posting is syndicated across boards with different
        // location/work-mode formatting. Treat a matching title and company as
        // one role; the freshest posting wins, then the preferred source.
        return $"{NormalizeKey(job.Title)}|{NormalizeKey(job.Company)}";
    }

    private static string NormalizeKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark
                && char.IsLetterOrDigit(character))
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private sealed record SearchSnapshot(
        IReadOnlyList<JobPosting> Jobs,
        IReadOnlyList<JobSourceStatus> Sources,
        DateTimeOffset FetchedAt);
}
