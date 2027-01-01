using BountyHunter.Domain.Enums;

namespace BountyHunter.Domain.Entities;

public sealed class Lead
{
    public Guid Id { get; set; }
    public string ExternalId { get; set; } = string.Empty;
    public LeadSource Source { get; set; }
    public LeadStatus Status { get; set; } = LeadStatus.New;
    public string Title { get; set; } = string.Empty;
    public string? Url { get; set; }
    public string? ContactInfo { get; set; }
    public string? RawContent { get; set; }
    public int AiScore { get; set; }
    public string? SummaryPt { get; set; }
    public string? PitchDraft { get; set; }
    public string? FollowUpDraft { get; set; }
    public long? TelegramMessageId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ContactedAt { get; set; }
    public DateTimeOffset? FollowUpDueAt { get; set; }
}
