using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PIMExplorer.Services;

/// <summary>
/// Periodically refreshes the shared in-memory CatalogService snapshot (default: every 5 minutes).
/// </summary>
public class CatalogRefreshHostedService : BackgroundService
{
    private readonly CatalogService _catalogService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<CatalogRefreshHostedService> _logger;

    public CatalogRefreshHostedService(
        CatalogService catalogService,
        IConfiguration configuration,
        ILogger<CatalogRefreshHostedService> logger)
    {
        _catalogService = catalogService;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _catalogService.RefreshAsync(stoppingToken);

        int intervalMinutes = _configuration.GetValue("Catalog:RefreshIntervalMinutes", 5);
        if (intervalMinutes < 1) intervalMinutes = 5;

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(intervalMinutes));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await _catalogService.RefreshAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd cyklicznego odświeżania katalogu w tle.");
            }
        }
    }
}
