using BountyHunter.Application.Options;
using BountyHunter.Application.UseCases;
using Microsoft.Extensions.Options;

namespace BountyHunter.Host.Workers;

public sealed class RedditPollingWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<BountyHunterOptions> options,
    ILogger<RedditPollingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, options.Value.RedditPollIntervalMinutes));
        logger.LogInformation("RedditPollingWorker iniciado (intervalo: {Interval} min).", interval.TotalMinutes);

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await RunCycleAsync(stoppingToken);

        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunCycleAsync(stoppingToken);
        }
    }

    private async Task RunCycleAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var useCase = scope.ServiceProvider.GetRequiredService<ProcessRedditFeedsUseCase>();
            await useCase.ExecuteAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Encerramento normal
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Erro inesperado durante ciclo do RedditPollingWorker.");
        }
    }
}
