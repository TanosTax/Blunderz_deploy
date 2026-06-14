using ChessBackend.Data;
using ChessBackend.Interfaces;
using ChessBackend.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Env из docker-compose / .env перебивает appsettings.json
var connectionString = ResolveConnectionString(builder);
var csb = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
Console.WriteLine($"[DB] Connecting to {csb.Host}:{csb.Port}/{csb.Database} as {csb.Username}");

builder.Services.AddDbContext<ChessDbContext>(options =>
    options.UseNpgsql(connectionString));



// Register services
builder.Services.AddScoped<IEloCalculatorService, EloCalculatorService>();
builder.Services.AddScoped<IGameService, GameService>();
builder.Services.AddScoped<IMatchmakingService, MatchmakingService>();
builder.Services.AddScoped<IPuzzleService, PuzzleService>();
builder.Services.AddSingleton<IStockfishService, StockfishService>();
builder.Services.AddScoped<AICoachService>();
builder.Services.AddScoped<TournamentService>();
builder.Services.AddHttpClient<AICoachService>()
    .ConfigureHttpClient(client =>
    {
        client.Timeout = TimeSpan.FromMinutes(5);
    });
builder.Services.AddHostedService<DisconnectTimeoutService>();
builder.Services.AddHostedService<StaleGameCleanupService>();
builder.Services.AddHostedService<TournamentRoundSchedulerService>();
builder.Services.AddHostedService<TournamentCleanupService>();

// Configure CORS for Telegram Mini App
// Configure CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("TelegramPolicy", policy =>
    {
        policy.WithOrigins(
                "https://web.telegram.org",
                "https://*.telegram.org",
                "http://localhost:5173",
                "http://localhost:5174",
                "http://localhost",        // ДОБАВИТЬ ЭТО
                "http://localhost:80",     // ДОБАВИТЬ ЭТО
                "http://localhost:5000"    // ДОБАВИТЬ ЭТО ДЛЯ ТЕСТОВ
              )
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

// Add SignalR
builder.Services.AddSignalR();

var app = builder.Build();

// Apply migrations automatically on startup
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
    await dbContext.Database.MigrateAsync();
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors("TelegramPolicy");

app.UseAuthorization();
app.MapControllers();
app.MapHub<ChessBackend.Hubs.ChessHub>("/hubs/chess");

// Health check endpoint
app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }));

app.Run();

static string ResolveConnectionString(WebApplicationBuilder builder)
{
    var fromEnv =
        Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
        ?? Environment.GetEnvironmentVariable("DefaultConnection");
    if (!string.IsNullOrWhiteSpace(fromEnv))
        return fromEnv;

    var dockerHost = Environment.GetEnvironmentVariable("POSTGRES_HOST");
    var password = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD");

    if (!string.IsNullOrWhiteSpace(dockerHost))
    {
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("POSTGRES_PASSWORD is required when POSTGRES_HOST is set (check .env and docker-compose).");

        Console.WriteLine("[DB] Using POSTGRES_PASSWORD from environment");
        return $"Host={dockerHost};Port=5432;Database=chessdb;Username=postgres;Password={password}";
    }

    Console.WriteLine("[DB] Using appsettings fallback (local development)");
    return builder.Configuration.GetConnectionString("DefaultConnection")
        ?? "Host=localhost;Database=chessdb;Username=postgres;Password=postgres123";
}
