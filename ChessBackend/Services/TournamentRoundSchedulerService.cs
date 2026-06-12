using ChessBackend.Data;
using ChessBackend.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChessBackend.Services;

public class TournamentRoundSchedulerService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<TournamentRoundSchedulerService> _logger;
    private static readonly TimeSpan MaxIdleDelay = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MinPollDelay = TimeSpan.FromSeconds(5);

    public TournamentRoundSchedulerService(IServiceProvider serviceProvider, ILogger<TournamentRoundSchedulerService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var nextDelay = MaxIdleDelay;

            try
            {
                nextDelay = await ProcessDueRounds(stoppingToken);
            }
            catch (PostgresException ex) when (ex.SqlState == "42P01")
            {
                nextDelay = TimeSpan.FromSeconds(30);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Tournament scheduler error");
                nextDelay = TimeSpan.FromSeconds(30);
            }

            await Task.Delay(nextDelay, stoppingToken);
        }
    }

    private async Task<TimeSpan> ProcessDueRounds(CancellationToken stoppingToken)
    {
        await using var scope = _serviceProvider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
        var tournamentService = scope.ServiceProvider.GetRequiredService<TournamentService>();

        var now = DateTime.UtcNow;
        var due = await context.Tournaments
            .Where(t => t.Status == TournamentStatus.InProgress && t.RoundReadyAt != null && t.RoundReadyAt <= now)
            .OrderBy(t => t.RoundReadyAt)
            .Take(20)
            .ToListAsync(stoppingToken);

        foreach (var t in due)
        {
            var nextRound = t.CurrentRound + 1;
            _logger.LogInformation("Generating next round {Round} for tournament {TournamentId}", nextRound, t.Id);

            t.RoundReadyAt = null;
            t.CurrentRound = nextRound;
            await context.SaveChangesAsync(stoppingToken);

            await tournamentService.GenerateRoundAsync(t.Id, nextRound);
        }

        if (due.Count > 0)
        {
            return MinPollDelay;
        }

        var nextReadyAt = await context.Tournaments
            .Where(t => t.Status == TournamentStatus.InProgress && t.RoundReadyAt != null)
            .OrderBy(t => t.RoundReadyAt)
            .Select(t => t.RoundReadyAt)
            .FirstOrDefaultAsync(stoppingToken);

        if (nextReadyAt == null)
        {
            return MaxIdleDelay;
        }

        var untilNext = nextReadyAt.Value - now;
        if (untilNext <= TimeSpan.Zero)
        {
            return MinPollDelay;
        }

        return untilNext < MaxIdleDelay ? untilNext : MaxIdleDelay;
    }
}
