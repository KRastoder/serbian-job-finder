using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// Fills the cache right after startup so every role feels instant, then keeps
/// the radar warm in the background. The default view is warmed first; later
/// passes refresh every role without ever blocking page requests.
/// </summary>
public sealed class CacheWarmup : BackgroundService
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan RolePause = TimeSpan.FromMilliseconds(600);
    // Keep the default role hot permanently. Other roles stay warm only while
    // visitors are actually using them, so eleven full snapshots do not get
    // rebuilt every cycle for roles nobody asked for.
    private static readonly TimeSpan ActiveRoleWindow = TimeSpan.FromMinutes(15);

    private readonly JobSearchService _search;
    private readonly ILogger<CacheWarmup> _logger;

    public CacheWarmup(JobSearchService search, ILogger<CacheWarmup> logger)
    {
        _search = search;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Let the server finish binding and the static files settle first.
            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);

            await SafeWarmAsync("initial warmup", stoppingToken);

            using var timer = new PeriodicTimer(RefreshInterval);

            // Keep the cache hot while the app runs. Visitors keep getting the
            // cached snapshot while these refreshes rebuild it in the background.
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await SafeWarmAsync("periodic warmup", stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task SafeWarmAsync(string pass, CancellationToken stoppingToken)
    {
        try
        {
            var roleCount = await WarmAsync(stoppingToken);
            _logger.LogInformation(
                "Warmup: {Pass} finished for {RoleCount} active roles",
                pass,
                roleCount);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // One failed pass must never stop the background service; the next
            // timer tick retries and on-demand requests still build snapshots.
            _logger.LogWarning(exception, "Warmup pass failed: {Pass}", pass);
        }
    }

    private async Task<int> WarmAsync(CancellationToken stoppingToken)
    {
        var roles = RoleCatalog.Roles
            .Where(role => role.Id == "all" || _search.WasRequestedWithin(role, ActiveRoleWindow))
            .OrderByDescending(role => role.Id == "all")
            .ToList();

        foreach (var role in roles)
        {
            try
            {
                // RefreshNowAsync awaits the rebuild, so each pass leaves every
                // role snapshot warm before moving on to the next one.
                var result = await _search.RefreshNowAsync(role, stoppingToken);

                _logger.LogDebug(
                    "Warmup: {Count} jobs cached for {Role}",
                    result.Jobs.Count,
                    role.Label);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Warmup failed for {Role}", role.Label);
            }

            await Task.Delay(RolePause, stoppingToken);
        }

        return roles.Count;
    }
}
