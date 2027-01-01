using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Interfaces;

namespace BountyHunter.Application.UseCases;

public sealed class RegeneratePitchUseCase(
    ILeadRepository leadRepository,
    IAiTriageService aiTriageService)
{
    public async Task<Lead?> ExecuteAsync(Guid leadId, CancellationToken ct = default)
    {
        var lead = await leadRepository.GetByIdAsync(leadId, ct);
        if (lead is null)
            return null;

        var newPitch = await aiTriageService.RegeneratePitchAsync(lead, ct);
        await leadRepository.UpdatePitchDraftAsync(lead.Id, newPitch, ct);
        lead.PitchDraft = newPitch;

        return lead;
    }
}
