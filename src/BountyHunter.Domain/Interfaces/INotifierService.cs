using BountyHunter.Domain.Entities;

namespace BountyHunter.Domain.Interfaces;

public interface INotifierService
{
    Task<long?> SendLeadAlertAsync(Lead lead, CancellationToken ct = default);
    Task SendFollowUpAlertAsync(Lead lead, CancellationToken ct = default);
    Task SendTextMessageAsync(string text, int? topicId = null, CancellationToken ct = default);
}
