namespace BountyHunter.Domain.Entities;

public sealed record AiTriageResult(
    int AiScore,
    bool IsScamOrLowball,
    string SummaryPt,
    string PitchDraft,
    string FollowUpDraft);
