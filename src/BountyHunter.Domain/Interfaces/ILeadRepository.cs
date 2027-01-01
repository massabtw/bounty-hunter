using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;

namespace BountyHunter.Domain.Interfaces;

public interface ILeadRepository
{
    Task<bool> ExistsByExternalIdAsync(string externalId, CancellationToken ct = default);
    Task<Guid?> InsertAsync(Lead lead, CancellationToken ct = default);
    Task<Lead?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task UpdateTelegramMessageIdAsync(Guid id, long messageId, CancellationToken ct = default);
    Task MarkContactedAsync(Guid id, DateTimeOffset contactedAt, DateTimeOffset followUpDueAt, CancellationToken ct = default);
    Task UpdateStatusAsync(Guid id, LeadStatus status, CancellationToken ct = default);
    Task SnoozeFollowUpAsync(Guid id, DateTimeOffset newDueAt, CancellationToken ct = default);
    Task UpdatePitchDraftAsync(Guid id, string pitchDraft, CancellationToken ct = default);
    Task<IReadOnlyList<Lead>> GetDueFollowUpsAsync(DateTimeOffset asOfUtc, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetAllExternalIdsAsync(CancellationToken ct = default);
    Task<DateTimeOffset?> GetNextFollowUpDueAtAsync(CancellationToken ct = default);
    Task<LeadStats> GetStatsAsync(DateTimeOffset sinceUtc, CancellationToken ct = default);
    Task<bool> CheckConnectivityAsync(CancellationToken ct = default);
}
