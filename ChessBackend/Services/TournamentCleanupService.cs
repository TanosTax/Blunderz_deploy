using ChessBackend.Data;
using ChessBackend.Models;
using Microsoft.EntityFrameworkCore;

namespace ChessBackend.Services;

/// <summary>
/// Background service that automatically cleans up completed tournaments after a specified period.
/// </summary>
public class TournamentCleanupService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<TournamentCleanupService> _logger;
    private readonly TimeSpan _checkInterval;
    private readonly TimeSpan _cleanupDelay;
    private readonly bool _enabled;

    public TournamentCleanupService(
        IServiceProvider serviceProvider,
        ILogger<TournamentCleanupService> logger,
        IConfiguration configuration)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;

        _enabled = configuration.GetValue("TournamentCleanup:Enabled", true);
        var checkIntervalHours = configuration.GetValue("TournamentCleanup:CheckIntervalHours", 1);
        var cleanupDelayDays = configuration.GetValue("TournamentCleanup:CleanupDelayDays", 1);

        _checkInterval = TimeSpan.FromHours(checkIntervalHours);
        _cleanupDelay = TimeSpan.FromDays(cleanupDelayDays);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enabled)
        {
            _logger.LogInformation("TournamentCleanupService is disabled in configuration");
            return;
        }

        _logger.LogInformation(
            "TournamentCleanupService started - will check every {Interval} and delete tournaments {Delay} after completion",
            _checkInterval, _cleanupDelay);

        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CleanupOldTournaments();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cleaning up old tournaments");
            }

            await Task.Delay(_checkInterval, stoppingToken);
        }
    }

    private async Task CleanupOldTournaments()
    {
        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ChessDbContext>();

        var cleanupThreshold = DateTime.UtcNow - _cleanupDelay;

        var deleted = await context.Tournaments
            .Where(t =>
                (t.Status == TournamentStatus.Completed || t.Status == TournamentStatus.Cancelled) &&
                t.CompletedAt.HasValue &&
                t.CompletedAt.Value < cleanupThreshold)
            .ExecuteDeleteAsync();

        if (deleted > 0)
        {
            _logger.LogInformation("Deleted {Count} old tournaments", deleted);
        }
    }
}
