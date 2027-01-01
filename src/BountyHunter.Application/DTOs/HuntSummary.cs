namespace BountyHunter.Application.DTOs;

public sealed record HuntSummary(
    string Niche,
    string Location,
    int TotalFound,
    int FilteredByReputation,
    int SkippedDuplicate,
    int DiscardedHealthy,
    int LeadsApproved);
