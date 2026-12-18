using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;
using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class JobSearchServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly JobRole AllRole = RoleCatalog.Resolve("all")!;
    private static readonly JobRole FrontendRole = RoleCatalog.Resolve("frontend")!;

    [Fact]
    public async Task SearchAsync_BuildsSnapshot_AppliesQualityRulesDedupeAndLocalFirstOrder()
    {
        var time = new ManualTimeProvider(Now);
        var infostud = Source(
            "infostud",
            "Infostud",
            Job("infostud:acme", "Senior Backend Engineer", "Acme d.o.o.", "infostud",
                location: "Beograd", workMode: "On-site", seniority: "senior"),
            Job("infostud:expired", "Backend Engineer", "Expired Co", "infostud",
                validThrough: Now.AddMinutes(-1)),
            Job("infostud:old", "Backend Engineer", "Old Co", "infostud",
                postedAt: Now.AddDays(-400)),
            Job("infostud:nontech", "Prodavac u prodavnici", "Retail Co", "infostud"),
            Job("infostud:estimated", "Software Engineer", "Estimated Co", "infostud",
                postedAt: Now.AddHours(-2), estimated: true));

        var wwr = Source(
            "wwr",
            "We Work Remotely",
            Job("wwr:acme", "Senior Backend Engineer", "Acme LLC", "wwr",
                postedAt: Now.AddHours(-1), location: "Worldwide", workMode: "Remote", seniority: "senior"),
            Job("wwr:globex", "Frontend Engineer", "Globex", "wwr",
                postedAt: Now.AddHours(-3), location: "Worldwide", workMode: "Remote"));

        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), infostud, wwr);

        var result = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.False(result.Cached);
        Assert.False(result.Refreshing);
        Assert.Equal("all", result.Role);
        Assert.Equal(Now, result.FetchedAt);

        // Local jobs lead, the duplicate Acme listing collapses onto the
        // higher-priority Infostud row, and expired/old/non-tech rows are gone.
        Assert.Equal(
            ["infostud:acme", "infostud:estimated", "wwr:globex"],
            result.Jobs.Select(job => job.Id));

        var acme = result.Jobs[0];
        Assert.Equal("infostud", acme.SourceId);
        Assert.True(acme.IsNew);

        var estimated = result.Jobs[1];
        Assert.False(estimated.IsNew);

        Assert.Equal(["infostud", "wwr"], result.Sources.Select(source => source.Id));
        Assert.Equal([2, 1], result.Sources.Select(source => source.Count));
        Assert.All(result.Sources, source => Assert.True(source.Ok));
    }

    [Fact]
    public async Task SearchAsync_AppliesLevelLocationWorkAndDateFiltersAndRecountsSources()
    {
        var time = new ManualTimeProvider(Now);
        var infostud = Source(
            "infostud",
            "Infostud",
            Job("infostud:senior", "Senior Backend Engineer", "Acme", "infostud",
                postedAt: Now.AddDays(-1), location: "Beograd", workMode: "On-site", seniority: "senior"),
            Job("infostud:medior", "Medior Backend Engineer", "Beta", "infostud",
                postedAt: Now.AddDays(-1), location: "Beograd", workMode: "Hybrid", seniority: "medior"),
            Job("infostud:too-old", "Senior Backend Engineer", "Old Co", "infostud",
                postedAt: Now.AddDays(-10), location: "Beograd", workMode: "On-site", seniority: "senior"));

        var wwr = Source(
            "wwr",
            "We Work Remotely",
            Job("wwr:senior", "Senior Frontend Engineer", "Globex", "wwr",
                postedAt: Now.AddDays(-1), location: "Worldwide", workMode: "Remote", seniority: "senior"));

        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), infostud, wwr);

        var beogradSenior = await service.SearchAsync(
            AllRole,
            new HashSet<string> { "senior" },
            "beograd",
            "sve",
            7,
            forceRefresh: false,
            newestFirst: false,
            CancellationToken.None);

        Assert.Equal(["infostud:senior"], beogradSenior.Jobs.Select(job => job.Id));
        Assert.Equal([1, 0], beogradSenior.Sources.Select(source => source.Count));

        var remoteSenior = await service.SearchAsync(
            AllRole,
            new HashSet<string> { "senior" },
            "remote",
            "remote",
            7,
            forceRefresh: false,
            newestFirst: false,
            CancellationToken.None);

        Assert.Equal(["wwr:senior"], remoteSenior.Jobs.Select(job => job.Id));
        Assert.Equal([0, 1], remoteSenior.Sources.Select(source => source.Count));
    }

    [Fact]
    public async Task SearchAsync_FirstRequestWaitsAndLaterRequestsAreServedFromCache()
    {
        var time = new ManualTimeProvider(Now);
        var source = Source(
            "infostud",
            "Infostud",
            Job("infostud:1", "Backend Engineer", "Acme", "infostud"));
        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), source);

        var first = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.False(first.Cached);
        Assert.False(first.Refreshing);
        Assert.Single(first.Jobs);
        Assert.Equal(1, source.Calls);

        time.Advance(TimeSpan.FromSeconds(30));

        var second = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.True(second.Cached);
        Assert.False(second.Refreshing);
        Assert.Single(second.Jobs);
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task SearchAsync_StaleSnapshot_ReturnsCachedImmediatelyAndRefreshesOnce()
    {
        var time = new ManualTimeProvider(Now);
        var gate = new TaskCompletionSource<SourceFetchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondCallStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;

        var firstJob = Job("infostud:1", "Backend Engineer", "Acme", "infostud");
        var secondJob = Job("infostud:2", "Frontend Engineer", "Globex", "infostud");
        var source = new FakeJobSource("infostud", "Infostud", (_, _) =>
        {
            var call = Interlocked.Increment(ref calls);

            if (call == 1)
            {
                return Task.FromResult(new SourceFetchResult([firstJob]));
            }

            secondCallStarted.TrySetResult();
            return gate.Task;
        });

        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), source);

        var initial = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);
        Assert.Single(initial.Jobs);

        time.Advance(TimeSpan.FromMinutes(3));

        var stale = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.True(stale.Cached);
        Assert.True(stale.Refreshing);
        Assert.Equal(["infostud:1"], stale.Jobs.Select(job => job.Id));

        await secondCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // A second caller while the refresh is running joins the same refresh.
        var duringRefresh = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.True(duringRefresh.Cached);
        Assert.True(duringRefresh.Refreshing);
        Assert.Equal(2, calls);

        gate.SetResult(new SourceFetchResult([firstJob, secondJob]));

        var refreshed = await WaitForAsync(async () =>
        {
            var response = await service.SearchAsync(
                AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);
            return response.Jobs.Count == 2 ? response : null;
        });

        Assert.False(refreshed.Refreshing);
        Assert.Equal(["infostud:1", "infostud:2"], refreshed.Jobs.Select(job => job.Id));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task SearchAsync_FailedSource_IsCooledDownAndHealthStaysDegraded()
    {
        var time = new ManualTimeProvider(Now);
        var failing = new FakeJobSource(
            "infostud",
            "Infostud",
            (_, _) => Task.FromResult(SourceFetchResult.Empty(error: "Infostud trenutno nije dostupan.")));
        var healthy = Source(
            "wwr",
            "We Work Remotely",
            Job("wwr:1", "Frontend Engineer", "Globex", "wwr",
                location: "Worldwide", workMode: "Remote"));
        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), failing, healthy);

        var first = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.Single(first.Jobs);
        Assert.Equal(1, failing.Calls);
        Assert.Equal(1, healthy.Calls);

        var health = service.GetHealth();
        Assert.Equal("degraded", health.Status);
        Assert.Equal(Now, health.CheckedAt);

        var infostudHealth = health.Sources[0];
        Assert.False(infostudHealth.Ok);
        Assert.True(infostudHealth.Enabled);
        Assert.Equal("Infostud trenutno nije dostupan.", infostudHealth.Message);
        Assert.Equal(Now, infostudHealth.LastCheckedAt);
        Assert.Null(infostudHealth.LastSuccessAt);
        Assert.Equal(0, infostudHealth.SuccessCount);
        Assert.Equal(1, infostudHealth.FailureCount);

        Assert.True(health.Sources[1].Ok);
        Assert.Equal(1, health.Sources[1].SuccessCount);

        time.Advance(TimeSpan.FromSeconds(30));

        // Building another role's snapshot inside the cooldown must skip the
        // failed board instead of paying its timeout again.
        await service.SearchAsync(
            FrontendRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.Equal(1, failing.Calls);
        Assert.Equal(2, healthy.Calls);

        var afterCooldownSkip = service.GetHealth();
        Assert.Equal(1, afterCooldownSkip.Sources[0].FailureCount);
        Assert.Equal("degraded", afterCooldownSkip.Status);
    }

    [Fact]
    public async Task SearchAsync_ThrownSourceException_BecomesSerbianFailureAndDegradesHealth()
    {
        var time = new ManualTimeProvider(Now);
        var throwing = new FakeJobSource(
            "infostud",
            "Infostud",
            (_, _) => throw new InvalidOperationException("socket closed"));
        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), throwing);

        var result = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.Empty(result.Jobs);
        var source = Assert.Single(result.Sources);
        Assert.False(source.Ok);
        Assert.Equal("Infostud trenutno nije dostupan.", source.Message);

        var health = service.GetHealth();
        Assert.Equal("degraded", health.Status);
        Assert.Equal("Infostud trenutno nije dostupan.", health.Sources[0].Message);
        Assert.Equal(1, health.Sources[0].FailureCount);
    }

    [Fact]
    public void GetHealth_ReportsStartingUntilSourcesAreChecked()
    {
        var time = new ManualTimeProvider(Now);
        var source = Source(
            "infostud",
            "Infostud",
            Job("infostud:1", "Backend Engineer", "Acme", "infostud"));
        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), source);

        var health = service.GetHealth();

        Assert.Equal("starting", health.Status);
        Assert.Equal(Now, health.CheckedAt);
        var entry = Assert.Single(health.Sources);
        Assert.Equal("infostud", entry.Id);
        Assert.Equal("Infostud", entry.Label);
        Assert.True(entry.Ok);
        Assert.True(entry.Enabled);
        Assert.Null(entry.LastCheckedAt);
        Assert.Equal(0, entry.SuccessCount);
        Assert.Equal(0, entry.FailureCount);
    }

    [Fact]
    public async Task SearchAsync_DisabledSourceDoesNotDegradeHealth()
    {
        var time = new ManualTimeProvider(Now);
        var disabled = new FakeJobSource(
            "jooble",
            "Jooble",
            (_, _) => Task.FromResult(SourceFetchResult.Empty(enabled: false, error: "Dodaj API ključ.")));
        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), disabled);

        var result = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        var status = Assert.Single(result.Sources);
        Assert.False(status.Enabled);
        Assert.True(status.Ok);

        var health = service.GetHealth();
        Assert.Equal("ok", health.Status);
        var entry = Assert.Single(health.Sources);
        Assert.False(entry.Enabled);
        Assert.True(entry.Ok);
        Assert.Equal("Dodaj API ključ.", entry.Message);
        Assert.Equal(Now, entry.LastCheckedAt);
        Assert.Null(entry.LastSuccessAt);
        Assert.Equal(0, entry.SuccessCount);
        Assert.Equal(0, entry.FailureCount);
    }

    [Fact]
    public async Task RefreshNowAsync_RebuildsSnapshotAndUpdatesCache()
    {
        var time = new ManualTimeProvider(Now);
        var version = 0;
        var firstJob = Job("infostud:1", "Backend Engineer", "Acme", "infostud");
        var secondJob = Job("infostud:2", "Frontend Engineer", "Globex", "infostud");
        var source = new FakeJobSource(
            "infostud",
            "Infostud",
            (_, _) => Task.FromResult(new SourceFetchResult(
                Volatile.Read(ref version) == 0 ? [firstJob] : [firstJob, secondJob])));
        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), source);

        var initial = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);
        Assert.Single(initial.Jobs);

        Volatile.Write(ref version, 1);
        var refreshed = await service.RefreshNowAsync(AllRole, CancellationToken.None);

        Assert.False(refreshed.Cached);
        Assert.False(refreshed.Refreshing);
        Assert.Equal(["infostud:1", "infostud:2"], refreshed.Jobs.Select(job => job.Id));
        Assert.Equal(2, source.Calls);

        var cached = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);
        Assert.True(cached.Cached);
        Assert.Equal(2, cached.Jobs.Count);
        Assert.Equal(2, source.Calls);
    }

    [Fact]
    public async Task SearchAsync_24hView_UsesFreshLaneAndSeparateSnapshotFromFullView()
    {
        var time = new ManualTimeProvider(Now);
        var fullJob = Job("infostud:full", "Older Backend Engineer", "Acme", "infostud",
            postedAt: Now.AddDays(-2));
        var freshJob = Job("infostud:fresh", "Same Day Backend Engineer", "Acme", "infostud",
            postedAt: Now.AddHours(-1));

        var source = new FakeJobSource(
            "infostud",
            "Infostud",
            (_, _) => Task.FromResult(new SourceFetchResult([fullJob])),
            (_, _) => Task.FromResult(new SourceFetchResult([freshJob])));
        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), source);

        var fresh = await service.SearchAsync(
            AllRole, null, null, null, 1, forceRefresh: false, newestFirst: true, CancellationToken.None);

        Assert.Equal(["infostud:fresh"], fresh.Jobs.Select(job => job.Id));
        Assert.Equal(0, source.Calls);
        Assert.Equal(1, source.FreshCalls);

        var full = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.Equal(["infostud:full"], full.Jobs.Select(job => job.Id));
        Assert.Equal(1, source.Calls);
        Assert.Equal(1, source.FreshCalls);

        // Back to the 24h view: it must still have its own warm snapshot.
        var freshAgain = await service.SearchAsync(
            AllRole, null, null, null, 1, forceRefresh: false, newestFirst: true, CancellationToken.None);

        Assert.True(freshAgain.Cached);
        Assert.Equal(["infostud:fresh"], freshAgain.Jobs.Select(job => job.Id));
        Assert.Equal(1, source.FreshCalls);
    }

    [Fact]
    public async Task SearchAsync_Dedupe_PrefersRealDateThenNewerDateThenPriorityThenRicherMetadata()
    {
        var time = new ManualTimeProvider(Now);
        var wwr = Source(
            "wwr",
            "We Work Remotely",
            Job("wwr:acme-real", "Backend Engineer", "Acme LLC", "wwr",
                postedAt: Now.AddHours(-8), location: "Worldwide", workMode: "Remote"));
        var joberty = Source(
            "joberty",
            "Joberty",
            Job("joberty:acme-estimated", "Backend Engineer", "Acme d.o.o.", "joberty",
                postedAt: Now.AddHours(-1), location: "Beograd", estimated: true));
        var infostud = Source(
            "infostud",
            "Infostud",
            Job("infostud:beta-older", "Frontend Engineer", "Beta", "infostud",
                postedAt: Now.AddHours(-4)),
            Job("infostud:delta-priority", "Data Engineer", "Delta", "infostud",
                postedAt: Now.AddHours(-2)));
        var startit = Source(
            "startit",
            "Startit",
            Job("startit:beta-newer", "Frontend Engineer", "Beta", "startit",
                postedAt: Now.AddHours(-2)),
            Job("startit:gamma", "QA Engineer", "Gamma", "startit",
                postedAt: Now.AddHours(-2)),
            Job("startit:delta-priority-other", "Data Engineer", "Delta", "startit",
                postedAt: Now.AddHours(-2))
                with
                {
                    Salary = "neto 2.000 EUR / mesec",
                    Tags = ["SQL", "Python"],
                    Location = "Beograd",
                    WorkMode = "Remote",
                    TechVerified = true
                },
            Job("startit:epsilon-plain", "Platform Engineer", "Epsilon", "startit",
                postedAt: Now.AddHours(-2), location: null)
                with { Tags = ["Linux"] },
            Job("startit:epsilon-rich", "Platform Engineer", "Epsilon", "startit",
                postedAt: Now.AddHours(-2))
                with
                {
                    Salary = "neto 2.500 EUR / mesec",
                    Tags = ["Linux", "Go"],
                    Location = "Beograd",
                    WorkMode = "Hybrid",
                    TechVerified = true
                });
        var jooble = Source(
            "jooble",
            "Jooble",
            Job("jooble:gamma", "QA Engineer", "Gamma", "jooble",
                postedAt: Now.AddHours(-2)));
        var service = CreateService(
            time,
            new MemoryCache(new MemoryCacheOptions()),
            wwr,
            joberty,
            infostud,
            startit,
            jooble);

        var result = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: true, CancellationToken.None);
        var ids = result.Jobs.Select(job => job.Id).ToHashSet();

        // Real date beats estimated date (even an older, lower-priority one).
        Assert.Contains("wwr:acme-real", ids);
        Assert.DoesNotContain("joberty:acme-estimated", ids);
        // Newer real date beats higher source priority.
        Assert.Contains("startit:beta-newer", ids);
        Assert.DoesNotContain("infostud:beta-older", ids);
        // At the same date, source priority beats richer metadata.
        Assert.Contains("infostud:delta-priority", ids);
        Assert.DoesNotContain("startit:delta-priority-other", ids);
        // Source priority applies across boards too.
        Assert.Contains("startit:gamma", ids);
        Assert.DoesNotContain("jooble:gamma", ids);
        // Within the same priority, the richer record supplies the metadata.
        Assert.Contains("startit:epsilon-rich", ids);
        Assert.DoesNotContain("startit:epsilon-plain", ids);
        Assert.Equal(
            "neto 2.500 EUR / mesec",
            result.Jobs.Single(job => job.Id == "startit:epsilon-rich").Salary);
    }

    [Fact]
    public async Task SearchAsync_NewestFirst_OrdersRealRecentJobsFirstAndEstimatedLast()
    {
        var time = new ManualTimeProvider(Now);
        var remote = Source(
            "wwr",
            "We Work Remotely",
            Job("wwr:new", "Remote Frontend Engineer", "Globex", "wwr",
                postedAt: Now.AddMinutes(-30), location: "Worldwide", workMode: "Remote"));
        var local = Source(
            "infostud",
            "Infostud",
            Job("infostud:local", "Local Backend Engineer", "Acme", "infostud",
                postedAt: Now.AddHours(-2), location: "Beograd", workMode: "On-site"));
        var estimated = Source(
            "joberty",
            "Joberty",
            Job("joberty:estimated", "Estimated Software Engineer", "Beta", "joberty",
                postedAt: Now.AddMinutes(-10), location: "Beograd", estimated: true));
        var service = CreateService(
            time, new MemoryCache(new MemoryCacheOptions()), remote, local, estimated);

        var newest = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: true, CancellationToken.None);

        Assert.Equal(
            ["wwr:new", "infostud:local", "joberty:estimated"],
            newest.Jobs.Select(job => job.Id));

        var localFirst = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.Equal(
            ["joberty:estimated", "infostud:local", "wwr:new"],
            localFirst.Jobs.Select(job => job.Id));
    }

    [Fact]
    public async Task SearchAsync_DanasView_UsesLiveLaneAndSerbianCalendarDayCutoff()
    {
        var time = new ManualTimeProvider(Now);
        var today = Job("infostud:today", "Backend Engineer", "Acme", "infostud",
            postedAt: Now.AddHours(-12));
        var yesterday = Job("infostud:yesterday", "Backend Engineer", "Beta", "infostud",
            postedAt: Now.AddHours(-14));

        var source = new FakeJobSource(
            "infostud",
            "Infostud",
            (_, _) => Task.FromResult(new SourceFetchResult([today, yesterday])),
            (_, _) => Task.FromResult(new SourceFetchResult([today, yesterday])));
        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), source);

        var result = await service.SearchAsync(
            AllRole, null, null, null, 0, forceRefresh: false, newestFirst: true, CancellationToken.None);

        Assert.Equal(["infostud:today"], result.Jobs.Select(job => job.Id));
        Assert.Equal(0, source.Calls);
        Assert.Equal(1, source.FreshCalls);
    }

    [Fact]
    public async Task SearchAsync_RecomputesIsNewFlagAtResponseTime()
    {
        var time = new ManualTimeProvider(Now);
        var job = Job("infostud:1", "Backend Engineer", "Acme", "infostud",
            postedAt: Now.AddHours(-1));
        var service = CreateService(
            time,
            new MemoryCache(new MemoryCacheOptions()),
            Source("infostud", "Infostud", job));

        var first = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.True(Assert.Single(first.Jobs).IsNew);

        time.Advance(TimeSpan.FromHours(24));

        var later = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.False(Assert.Single(later.Jobs).IsNew);
    }

    [Fact]
    public async Task RefreshNow_SourceFailure_KeepsLastGoodJobsAndDegradesHealth()
    {
        var time = new ManualTimeProvider(Now);
        var calls = 0;
        var job = Job("infostud:1", "Backend Engineer", "Acme", "infostud");
        var source = new FakeJobSource("infostud", "Infostud", (_, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                return Task.FromResult(new SourceFetchResult([job]));
            }

            return Task.FromResult(
                SourceFetchResult.Empty(error: "Infostud trenutno nije dostupan."));
        });
        var service = CreateService(time, new MemoryCache(new MemoryCacheOptions()), source);

        var first = await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);
        Assert.Single(first.Jobs);

        var refreshed = await service.RefreshNowAsync(AllRole, CancellationToken.None);

        // The failed board keeps its previous jobs instead of silently
        // removing them, but the source chip still reports the outage.
        Assert.Equal("infostud:1", Assert.Single(refreshed.Jobs).Id);
        var status = Assert.Single(refreshed.Sources);
        Assert.False(status.Ok);
        Assert.Equal("Infostud trenutno nije dostupan.", status.Message);
        Assert.Equal(1, status.Count);

        var health = service.GetHealth();
        Assert.Equal("degraded", health.Status);
        Assert.Equal(1, health.Sources[0].SuccessCount);
        Assert.Equal(1, health.Sources[0].FailureCount);
        Assert.Equal(Now, health.Sources[0].LastSuccessAt);
    }

    [Fact]
    public async Task WasRequestedWithin_TracksOnlyRecentlyUsedRoles()
    {
        var time = new ManualTimeProvider(Now);
        var service = CreateService(
            time,
            new MemoryCache(new MemoryCacheOptions()),
            Source("infostud", "Infostud", Job("infostud:1", "Backend Engineer", "Acme", "infostud")));

        Assert.False(service.WasRequestedWithin(AllRole, TimeSpan.FromMinutes(15)));

        await service.SearchAsync(
            AllRole, null, null, null, 7, forceRefresh: false, newestFirst: true, CancellationToken.None);

        Assert.True(service.WasRequestedWithin(AllRole, TimeSpan.FromMinutes(15)));
        Assert.False(service.WasRequestedWithin(FrontendRole, TimeSpan.FromMinutes(15)));

        time.Advance(TimeSpan.FromMinutes(16));

        Assert.False(service.WasRequestedWithin(AllRole, TimeSpan.FromMinutes(15)));
    }

    [Fact]
    public async Task GetSnapshotFetchedAt_ReportsPerLaneTimestamps()
    {
        var time = new ManualTimeProvider(Now);
        var service = CreateService(
            time,
            new MemoryCache(new MemoryCacheOptions()),
            Source("infostud", "Infostud", Job("infostud:1", "Backend Engineer", "Acme", "infostud")));

        Assert.Null(service.GetSnapshotFetchedAt(AllRole, fresh: false));

        await service.SearchAsync(
            AllRole, null, null, null, 30, forceRefresh: false, newestFirst: false, CancellationToken.None);

        Assert.Equal(Now, service.GetSnapshotFetchedAt(AllRole, fresh: false));
        Assert.Null(service.GetSnapshotFetchedAt(AllRole, fresh: true));
    }

    private static JobSearchService CreateService(
        ManualTimeProvider time,
        IMemoryCache cache,
        params IJobSource[] sources) =>
        new(sources, cache, NullLogger<JobSearchService>.Instance, time);

    private static FakeJobSource Source(string id, string label, params JobPosting[] jobs) =>
        new(id, label, (_, _) => Task.FromResult(new SourceFetchResult(jobs)));

    private static JobPosting Job(
        string id,
        string title,
        string company,
        string sourceId,
        DateTimeOffset? postedAt = null,
        string? location = "Beograd",
        string? workMode = null,
        string seniority = "medior",
        DateTimeOffset? validThrough = null,
        bool estimated = false,
        bool techVerified = false) => new()
    {
        Id = id,
        Title = title,
        Company = company,
        Location = location,
        WorkMode = workMode,
        Url = $"https://example.com/jobs/{id}",
        SourceId = sourceId,
        SourceLabel = sourceId switch
        {
            "infostud" => "Infostud",
            "helloworld" => "HelloWorld",
            "joberty" => "Joberty",
            "linkedin" => "LinkedIn",
            "startit" => "Startit",
            "wwr" => "We Work Remotely",
            "jooble" => "Jooble",
            "remoteok" => "Remote OK",
            "jobicy" => "Jobicy",
            _ => sourceId
        },
        PostedAt = postedAt ?? Now.AddHours(-1),
        PostedAtEstimated = estimated,
        ValidThrough = validThrough,
        Seniority = seniority,
        TechVerified = techVerified
    };

    private static async Task<T> WaitForAsync<T>(Func<Task<T?>> probe, int timeoutMs = 2_000)
        where T : class
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

        while (true)
        {
            var value = await probe();

            if (value is not null)
            {
                return value;
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Condition was not met before the timeout.");
            }

            await Task.Delay(10);
        }
    }

    private sealed class FakeJobSource : IJobSource, IFreshJobSource
    {
        private readonly Func<JobRole, CancellationToken, Task<SourceFetchResult>> _fetch;
        private readonly Func<JobRole, CancellationToken, Task<SourceFetchResult>>? _fetchFresh;
        private int _calls;
        private int _freshCalls;

        public FakeJobSource(
            string id,
            string label,
            Func<JobRole, CancellationToken, Task<SourceFetchResult>> fetch,
            Func<JobRole, CancellationToken, Task<SourceFetchResult>>? fetchFresh = null)
        {
            Id = id;
            Label = label;
            _fetch = fetch;
            _fetchFresh = fetchFresh;
        }

        public string Id { get; }

        public string Label { get; }

        public int Calls => Volatile.Read(ref _calls);

        public int FreshCalls => Volatile.Read(ref _freshCalls);

        public Task<SourceFetchResult> FetchAsync(JobRole role, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return _fetch(role, cancellationToken);
        }

        public Task<SourceFetchResult> FetchFreshAsync(JobRole role, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _freshCalls);
            return (_fetchFresh ?? _fetch)(role, cancellationToken);
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _utcTicks;

        public ManualTimeProvider(DateTimeOffset now)
        {
            _utcTicks = now.UtcTicks;
        }

        public override DateTimeOffset GetUtcNow() =>
            new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

        public void Advance(TimeSpan delta) =>
            Interlocked.Add(ref _utcTicks, delta.Ticks);
    }
}
