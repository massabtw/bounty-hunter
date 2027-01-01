using BountyHunter.Domain.Entities;

namespace BountyHunter.Domain.Interfaces;

public interface IAiTriageService
{
    Task<AiTriageResult> TriageRedditPostAsync(
        string title,
        string body,
        string? url,
        string? author,
        IReadOnlyList<string> matchedSignals,
        CancellationToken ct = default);

    Task<AiTriageResult> GenerateLocalPitchAsync(
        LocalBusinessCandidate business,
        string niche,
        SiteAuditResult audit,
        CancellationToken ct = default);

    Task<string> RegeneratePitchAsync(Lead lead, CancellationToken ct = default);
}
