using BountyHunter.Domain.Entities;

namespace BountyHunter.Domain.Interfaces;

public interface ISiteAuditorService
{
    Task<SiteAuditResult> AuditAsync(string? websiteUri, CancellationToken ct = default);
}
