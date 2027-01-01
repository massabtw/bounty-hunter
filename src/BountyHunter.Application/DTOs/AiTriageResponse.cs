namespace BountyHunter.Application.DTOs;

public sealed record AiTriageResponse(
    int AiScore,
    bool IsScamOrLowball,
    string SummaryPt,
    string PitchDraft,
    string FollowUpDraft);
