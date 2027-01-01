using BountyHunter.Application.Interfaces;
using BountyHunter.Application.UseCases;

namespace BountyHunter.Host.Workers;

public sealed class FollowUpReminderWorker(
    IServiceScopeFactory scopeFactory,
    ILeadStateCache stateCache,
    ILogger<FollowUpReminderWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("FollowUpReminderWorker iniciado (intervalo: {Interval} min).", Interval.TotalMinutes);

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await RunCycleAsync(stoppingToken);

        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunCycleAsync(stoppingToken);
        }
    }

    private async Task RunCycleAsync(CancellationToken ct)
    {
        var nextDue = stateCache.GetNextFollowUpDueAt();
        if (nextDue is null || nextDue.Value > DateTimeOffset.UtcNow)
        {
            logger.LogDebug("Nenhum follow-up vencido em memória (próximo: {NextDue}). Pulando consulta ao banco.", nextDue);
            return;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var useCase = scope.ServiceProvider.GetRequiredService<ProcessFollowUpsUseCase>();
            await useCase.ExecuteAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Encerramento normal
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Erro inesperado durante ciclo do FollowUpReminderWorker.");
        }
    }
}
