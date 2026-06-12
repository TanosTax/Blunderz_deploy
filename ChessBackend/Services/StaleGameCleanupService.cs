using ChessBackend.Data;
using ChessBackend.Models;
using Microsoft.EntityFrameworkCore;

namespace ChessBackend.Services;

/// <summary>
/// Removes stale games so they don't accumulate and burden background polling.
/// Active games are deleted after max play time (blitz won't exceed a few hours).
/// </summary>
public class StaleGameCleanupService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<StaleGameCleanupService> _logger;
    private readonly bool _enabled;
    private readonly TimeSpan _checkInterval;
    private readonly TimeSpan _activeMaxAge;
    private readonly TimeSpan _pendingMaxAge;
    private readonly TimeSpan? _abandonedMaxAge;

    public StaleGameCleanupService(
        IServiceProvider serviceProvider,
        ILogger<StaleGameCleanupService> logger,
        IConfiguration configuration)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;

        _enabled = configuration.GetValue("GameCleanup:Enabled", true);
        _checkInterval = TimeSpan.FromMinutes(configuration.GetValue("GameCleanup:CheckIntervalMinutes", 30));
        _activeMaxAge = TimeSpan.FromHours(configuration.GetValue("GameCleanup:ActiveGameMaxHours", 2));
        _pendingMaxAge = TimeSpan.FromHours(configuration.GetValue("GameCleanup:PendingGameMaxHours", 1));
        var abandonedDays = configuration.GetValue("GameCleanup:DeleteAbandonedAfterDays", 7);
        _abandonedMaxAge = abandonedDays > 0 ? TimeSpan.FromDays(abandonedDays) : null;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enabled)
        {
            _logger.LogInformation("StaleGameCleanupService is disabled");
            return;
        }

        _logger.LogInformation(
            "StaleGameCleanupService started — check every {Interval}, delete active after {ActiveMax}, pending after {PendingMax}",
            _checkInterval, _activeMaxAge, _pendingMaxAge);

        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CleanupStaleGames();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cleaning up stale games");
            }

            await Task.Delay(_checkInterval, stoppingToken);
        }
    }

    private async Task CleanupStaleGames()
    {
        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
        var now = DateTime.UtcNow;

        var activeThreshold = now - _activeMaxAge;
        var deletedActive = await context.Games
            .Where(g => g.Status == GameStatus.Active &&
                        (g.StartedAt ?? g.CreatedAt) < activeThreshold)
            .ExecuteDeleteAsync();

        var pendingThreshold = now - _pendingMaxAge;
        var deletedPending = await context.Games
            .Where(g => g.Status == GameStatus.Pending && g.CreatedAt < pendingThreshold)
            .ExecuteDeleteAsync();

        var deletedAbandoned = 0;
        if (_abandonedMaxAge.HasValue)
        {
            var abandonedThreshold = now - _abandonedMaxAge.Value;
            deletedAbandoned = await context.Games
                .Where(g => g.Status == GameStatus.Abandoned &&
                            (g.CompletedAt ?? g.StartedAt ?? g.CreatedAt) < abandonedThreshold)
                .ExecuteDeleteAsync();
        }

        if (deletedActive > 0 || deletedPending > 0 || deletedAbandoned > 0)
        {
            _logger.LogInformation(
                "Deleted stale games: {Active} active, {Pending} pending, {Abandoned} abandoned",
                deletedActive, deletedPending, deletedAbandoned);
        }
    }
}
