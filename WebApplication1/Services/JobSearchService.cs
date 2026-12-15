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

    // A snapshot is "fresh" for two minutes. After that it is still served
    // instantly while a background refresh checks the boards again. The client
    // polls every minute, so users see fresh data without waiting on it.
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(20);

    private readonly HelloWorldSource _helloWorld;
    private readonly InfostudSource _infostud;
    private readonly JoobleSource _jooble;
    private readonly WeWorkRemotelySource _weWorkRemotely;
    private readonly RemoteOkSource _remoteOk;
    private readonly JobicySource _jobicy;
    private readonly IMemoryCache _cache;
    private readonly ILogger<JobSearchService> _logger;
    private readonly ConcurrentDictionary<string, Lazy<Task<SearchSnapshot>>> _refreshes = new();

    public JobSearchService(
        HelloWorldSource helloWorld,
        InfostudSource infostud,
        JoobleSource jooble,
        WeWorkRemotelySource weWorkRemotely,
        RemoteOkSource remoteOk,
        JobicySource jobicy,
        IMemoryCache cache,
        ILogger<JobSearchService> logger)
    {
        _helloWorld = helloWorld;
        _infostud = infostud;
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
        int days,
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        days = Math.Clamp(days, 1, MaxAgeDays);
        var cacheKey = $"search:v3:{role.Id}";

        if (!forceRefresh
            && _cache.TryGetValue(cacheKey, out SearchSnapshot? cached)
            && cached is not null)
        {
            if (DateTimeOffset.UtcNow - cached.FetchedAt < FreshFor)
            {
                return Compose(cached, role, levels, days, cached: true, refreshing: false);
            }

            // Stale-while-revalidate: return the previous snapshot immediately
            // and let a single background task check the boards again.
            var refresh = StartRefresh(role, cacheKey);
            Observe(refresh);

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
            "HelloWorld",
            () => _helloWorld.FetchAsync(role, cancellationToken),
            cancellationToken);

        var infostudTask = SafeFetchAsync(
            "Infostud",
            () => _infostud.FetchAsync(role, cancellationToken),
            cancellationToken);

        var joobleTask = SafeFetchAsync(
            "Jooble",
            () => _jooble.FetchAsync(role, cancellationToken),
            cancellationToken);

        var weWorkRemotelyTask = SafeFetchAsync(
            "We Work Remotely",
            () => _weWorkRemotely.FetchAsync(role, cancellationToken),
            cancellationToken);

        var remoteOkTask = SafeFetchAsync(
            "Remote OK",
            () => _remoteOk.FetchAsync(role, cancellationToken),
            cancellationToken);

        var jobicyTask = SafeFetchAsync(
            "Jobicy",
            () => _jobicy.FetchAsync(role, cancellationToken),
            cancellationToken);

        var results = await Task.WhenAll(
            helloWorldTask,
            infostudTask,
            joobleTask,
            weWorkRemotelyTask,
            remoteOkTask,
            jobicyTask);

        var sourceResults = new (string Id, string Label, SourceFetchResult Result)[]
        {
            ("helloworld", "HelloWorld", results[0]),
            ("infostud", "Infostud", results[1]),
            ("jooble", "Jooble", results[2]),
            ("wwr", "We Work Remotely", results[3]),
            ("remoteok", "Remote OK", results[4]),
            ("jobicy", "Jobicy", results[5])
        };

        var cutoff = DateTimeOffset.UtcNow.AddDays(-MaxAgeDays);
        var now = DateTimeOffset.UtcNow;

        var jobs = sourceResults
            .SelectMany(source => source.Result.Jobs)
            // Every card promises a posted date. Listings without one, and
            // listings older than a year, are not useful here.
            .Where(job => job.PostedAt is { } postedAt && postedAt >= cutoff)
            .GroupBy(DedupKey, StringComparer.Ordinal)
            .Select(group => group
                .OrderByDescending(job => job.PostedAt.HasValue)
                .ThenByDescending(SourcePriority)
                .First())
            .OrderByDescending(job => job.PostedAt ?? DateTimeOffset.MinValue)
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
            "Search {Role}: {Count} jobs cached in {Elapsed} ms (HelloWorld {HelloWorld}, Infostud {Infostud}, Jooble {Jooble}, WWR {Wwr}, RemoteOK {RemoteOk}, Jobicy {Jobicy})",
            role.Id,
            jobs.Count,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            results[0].Jobs.Count,
            results[1].Jobs.Count,
            results[2].Jobs.Count,
            results[3].Jobs.Count,
            results[4].Jobs.Count,
            results[5].Jobs.Count);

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

        var jobs = snapshot.Jobs
            .Where(job => job.PostedAt is { } postedAt && postedAt >= cutoff)
            .Where(job => levels is null || levels.Contains(job.Seniority))
            .Take(MaxResponseJobs)
            .ToList();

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
        string sourceName,
        Func<Task<SourceFetchResult>> fetch,
        CancellationToken cancellationToken)
    {
        try
        {
            return await fetch();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "{Source} failed unexpectedly", sourceName);
            return SourceFetchResult.Empty(error: $"{sourceName} failed unexpectedly.");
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

    private static int SourcePriority(JobPosting job) => job.SourceId switch
    {
        "infostud" => 6,
        "helloworld" => 5,
        "jooble" => 4,
        "wwr" => 3,
        "remoteok" => 2,
        "jobicy" => 1,
        _ => 0
    };

    private static string DedupKey(JobPosting job)
    {
        // The same posting is syndicated across boards with different
        // location/work-mode formatting. Treat a matching title, company and
        // posting date as one role.
        var postedDate = job.PostedAt?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ?? string.Empty;

        return $"{NormalizeKey(job.Title)}|{NormalizeKey(job.Company)}|{postedDate}";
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
