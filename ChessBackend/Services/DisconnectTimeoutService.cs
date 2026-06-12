using System.Collections.Concurrent;
using ChessBackend.Data;
using ChessBackend.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ChessBackend.Hubs;

namespace ChessBackend.Services;

public class DisconnectTimeoutService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<DisconnectTimeoutService> _logger;
    private readonly TimeSpan _checkInterval = TimeSpan.FromSeconds(10);
    private readonly TimeSpan _heartbeatTimeout = TimeSpan.FromSeconds(15);
    private readonly TimeSpan _disconnectTimeout = TimeSpan.FromMinutes(2);
    private readonly TimeSpan _maxActiveAge;
    private readonly ConcurrentDictionary<(Guid GameId, int PlayerId), byte> _timeoutNotified = new();

    public DisconnectTimeoutService(
        IServiceProvider serviceProvider,
        ILogger<DisconnectTimeoutService> logger,
        IConfiguration configuration)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _maxActiveAge = TimeSpan.FromHours(configuration.GetValue("GameCleanup:ActiveGameMaxHours", 2));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("DisconnectTimeoutService started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckDisconnectedGames();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking disconnected games");
            }

            await Task.Delay(_checkInterval, stoppingToken);
        }
    }

    private async Task CheckDisconnectedGames()
    {
        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
        var hubContext = scope.ServiceProvider.GetRequiredService<IHubContext<ChessHub>>();

        var now = DateTime.UtcNow;
        var minStartedAt = now - _maxActiveAge;
        var heartbeatThreshold = now - _heartbeatTimeout;
        var timeoutThreshold = now - _disconnectTimeout;

        var games = await context.Games
            .Where(g => g.Status == GameStatus.Active &&
                        (g.StartedAt ?? g.CreatedAt) >= minStartedAt &&
                        (g.WhitePlayerLastSeen != null || g.BlackPlayerLastSeen != null))
            .ToListAsync();

        if (games.Count == 0)
        {
            return;
        }

        var changed = false;

        foreach (var game in games)
        {
            changed |= await CheckPlayerDisconnect(
                game, game.WhitePlayerId, game.WhitePlayerLastSeen,
                game.WhitePlayerConnected, heartbeatThreshold, timeoutThreshold,
                hubContext, connected => game.WhitePlayerConnected = connected);

            changed |= await CheckPlayerDisconnect(
                game, game.BlackPlayerId, game.BlackPlayerLastSeen,
                game.BlackPlayerConnected, heartbeatThreshold, timeoutThreshold,
                hubContext, connected => game.BlackPlayerConnected = connected);
        }

        if (changed)
        {
            await context.SaveChangesAsync();
        }
    }

    private async Task<bool> CheckPlayerDisconnect(
        Game game,
        int playerId,
        DateTime? lastSeen,
        bool isConnected,
        DateTime heartbeatThreshold,
        DateTime timeoutThreshold,
        IHubContext<ChessHub> hubContext,
        Action<bool> setConnected)
    {
        if (!lastSeen.HasValue)
        {
            return false;
        }

        var changed = false;

        if (lastSeen.Value < heartbeatThreshold && isConnected)
        {
            setConnected(false);
            changed = true;
            await hubContext.Clients.Group(game.Id.ToString())
                .SendAsync("PlayerDisconnected", new { playerId });
            _logger.LogDebug("Player {PlayerId} marked as disconnected in game {GameId}", playerId, game.Id);
        }

        if (lastSeen.Value < timeoutThreshold && !isConnected)
        {
            if (_timeoutNotified.TryAdd((game.Id, playerId), 0))
            {
                await hubContext.Clients.Group(game.Id.ToString())
                    .SendAsync("OpponentDisconnectedTimeout", new { disconnectedPlayerId = playerId });
            }
        }

        return changed;
    }
}
