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

            await WarmAsync(forceRefresh: false, stoppingToken);
            _logger.LogInformation("Warmup: every role is ready");

            using var timer = new PeriodicTimer(RefreshInterval);

            // Keep the cache hot while the app runs. Each pass starts from the
            // cached result, so visitors never wait for these refreshes.
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await WarmAsync(forceRefresh: true, stoppingToken);
                _logger.LogInformation("Warmup: refreshed every role");
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception exception)
        {
            // A failed warmup must never stop the app; the API will retry on demand.
            _logger.LogWarning(exception, "Cache warmup failed");
        }
    }

    private async Task WarmAsync(bool forceRefresh, CancellationToken stoppingToken)
    {
        var roles = RoleCatalog.Roles
            .OrderByDescending(role => role.Id == "all")
            .ToList();

        foreach (var role in roles)
        {
            try
            {
                var result = await _search.SearchAsync(
                    role,
                    levels: null,
                    days: 365,
                    forceRefresh,
                    stoppingToken);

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
    }
}
