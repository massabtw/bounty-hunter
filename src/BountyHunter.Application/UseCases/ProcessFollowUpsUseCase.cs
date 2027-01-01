using BountyHunter.Application.Interfaces;
using BountyHunter.Domain.Enums;
using BountyHunter.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace BountyHunter.Application.UseCases;

public sealed class ProcessFollowUpsUseCase(
    ILeadStateCache stateCache,
    ILeadRepository leadRepository,
    INotifierService notifierService,
    ILogger<ProcessFollowUpsUseCase> logger)
{
    public async Task<int> ExecuteAsync(CancellationToken ct = default)
    {
        var dueLeads = await leadRepository.GetDueFollowUpsAsync(DateTimeOffset.UtcNow, ct);
        var sent = 0;

        foreach (var lead in dueLeads)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                await notifierService.SendFollowUpAlertAsync(lead, ct);
                await leadRepository.UpdateStatusAsync(lead.Id, LeadStatus.FollowUpSent, ct);
                sent++;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Erro ao enviar lembrete de follow-up para o lead {LeadId}.", lead.Id);
            }
        }

        var nextDue = await leadRepository.GetNextFollowUpDueAtAsync(ct);
        stateCache.SetNextFollowUpDueAt(nextDue);

        if (sent > 0)
        {
            logger.LogInformation("Follow-ups enviados: {Sent}/{Total}. Próximo follow-up: {NextDue}.", sent, dueLeads.Count, nextDue);
        }

        return sent;
    }
}
