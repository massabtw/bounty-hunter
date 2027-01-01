using BountyHunter.Application.Interfaces;
using BountyHunter.Application.Options;
using BountyHunter.Application.Services;
using BountyHunter.Application.UseCases;
using BountyHunter.Domain.Interfaces;
using BountyHunter.Host.Configuration;
using BountyHunter.Host.Workers;
using BountyHunter.Infrastructure.External;
using BountyHunter.Infrastructure.Persistence;
using BountyHunter.Infrastructure.Telegram;
using Microsoft.Extensions.Options;
using Npgsql;
using Telegram.Bot;

DotEnvLoader.Load();

var builder = WebApplication.CreateBuilder(args);

var portEnv = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(portEnv) && int.TryParse(portEnv.Trim(), out var port) && port is > 0 and <= 65535)
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}
else if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) &&
         !args.Any(a => a.StartsWith("--urls", StringComparison.OrdinalIgnoreCase)))
{
    builder.WebHost.UseUrls("http://0.0.0.0:8080");
}

var bhOptions = BountyHunterOptions.BindFromConfiguration(builder.Configuration);
builder.Services.AddSingleton(Options.Create(bhOptions));

if (string.IsNullOrWhiteSpace(bhOptions.DatabaseUrl))
{
    throw new InvalidOperationException(
        "DATABASE_URL não configurada. Copie .env.example para .env e informe sua connection string PostgreSQL.");
}

var normalizedDbUrl = ConnectionStringNormalizer.Normalize(bhOptions.DatabaseUrl);
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(normalizedDbUrl));
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddScoped<ILeadRepository, LeadRepository>();

// HTTP Clients (preferência IPv4 via SocketsHttpHandler)
builder.Services.AddHttpClient(GroqTriageService.HttpClientName, client =>
{
    client.BaseAddress = new Uri("https://api.groq.com/openai/v1/");
    client.Timeout = TimeSpan.FromSeconds(30);
}).ConfigurePrimaryHttpMessageHandler(() => Ipv4HttpHandlerFactory.Create());

builder.Services.AddHttpClient(RedditRssCollector.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
}).ConfigurePrimaryHttpMessageHandler(() => Ipv4HttpHandlerFactory.Create());

builder.Services.AddHttpClient(SerperPlacesClient.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
}).ConfigurePrimaryHttpMessageHandler(() => Ipv4HttpHandlerFactory.Create());

builder.Services.AddHttpClient(SiteAuditorService.SiteAuditClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.TryAddWithoutValidation(
        "User-Agent",
        "Mozilla/5.0 (Linux; Android 13) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Mobile Safari/537.36");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = true,
    MaxAutomaticRedirections = 5
});

builder.Services.AddHttpClient(SiteAuditorService.PageSpeedClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
});

// Telegram (preferência IPv4 com timeout de 100s para Long Polling)
if (!string.IsNullOrWhiteSpace(bhOptions.TelegramBotToken))
{
    builder.Services.AddSingleton<ITelegramBotClient>(_ =>
    {
        var telegramHttpClient = new HttpClient(Ipv4HttpHandlerFactory.Create())
        {
            Timeout = TimeSpan.FromSeconds(100)
        };
        return new TelegramBotClient(bhOptions.TelegramBotToken, telegramHttpClient);
    });
}
else
{
    builder.Services.AddSingleton<ITelegramBotClient>(_ => null!);
}

builder.Services.AddSingleton<INotifierService, TelegramNotifierService>();

// External services, state cache & domain filters
builder.Services.AddSingleton<ILeadStateCache, InMemoryLeadStateCache>();
builder.Services.AddSingleton<RedditPostFilter>();
builder.Services.AddScoped<IAiTriageService, GroqTriageService>();
builder.Services.AddScoped<IRedditRssCollector, RedditRssCollector>();
builder.Services.AddScoped<ILocalPlacesService, SerperPlacesClient>();
builder.Services.AddScoped<ISiteAuditorService, SiteAuditorService>();

// Use Cases
builder.Services.AddScoped<ProcessRedditFeedsUseCase>();
builder.Services.AddScoped<HuntLocalBusinessesUseCase>();
builder.Services.AddScoped<RegeneratePitchUseCase>();
builder.Services.AddScoped<ProcessFollowUpsUseCase>();

// Background Workers
builder.Services.AddHostedService<TelegramBotBackgroundService>();
builder.Services.AddHostedService<RedditPollingWorker>();
builder.Services.AddHostedService<FollowUpReminderWorker>();

var app = builder.Build();

// Idempotent DB migration & in-memory cache warm-up on startup
using (var scope = app.Services.CreateScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    await initializer.InitializeAsync();

    var repo = scope.ServiceProvider.GetRequiredService<ILeadRepository>();
    var stateCache = scope.ServiceProvider.GetRequiredService<ILeadStateCache>();
    var existingIds = await repo.GetAllExternalIdsAsync();
    var nextFollowUp = await repo.GetNextFollowUpDueAtAsync();
    stateCache.Seed(existingIds, nextFollowUp);

    app.Logger.LogInformation(
        "Cache em memória inicializado: {Count} external_ids carregados; próximo follow-up: {NextFollowUp}.",
        stateCache.ExternalIdCount,
        nextFollowUp?.ToString("O") ?? "nenhum");
}

app.MapGet("/ping", () => Results.Ok(new { status = "ok" }));

app.MapGet("/health", async (ILeadRepository repository, CancellationToken ct) =>
{
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));

    try
    {
        var dbOk = await repository.CheckConnectivityAsync(timeoutCts.Token);
        return dbOk
            ? Results.Ok(new { status = "healthy", database = "ok", timestampUtc = DateTimeOffset.UtcNow })
            : Results.Json(new { status = "unhealthy", database = "down", timestampUtc = DateTimeOffset.UtcNow }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception ex)
    {
        return Results.Json(
            new { status = "unhealthy", database = "error", error = ex.Message, timestampUtc = DateTimeOffset.UtcNow },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.Run();
