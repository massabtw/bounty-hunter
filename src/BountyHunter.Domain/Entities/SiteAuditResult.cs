using BountyHunter.Domain.Enums;

namespace BountyHunter.Domain.Entities;

public sealed class SiteAuditResult
{
    public SiteHealthIssue PrimaryIssue { get; init; } = SiteHealthIssue.Healthy;
    public IReadOnlyList<SiteHealthIssue> Issues { get; init; } = [];
    public int BaseScore { get; init; }
    public string? OriginalUrl { get; init; }
    public string? FinalUrl { get; init; }
    public int? HttpStatusCode { get; init; }
    public int? MobilePerformanceScore { get; init; }
    public string DiagnosticSummary { get; init; } = string.Empty;

    public bool IsHealthy => PrimaryIssue == SiteHealthIssue.Healthy;
}
