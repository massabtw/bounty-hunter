namespace BountyHunter.Domain.Entities;

public sealed record LeadStats(
    int FoundLast7Days,
    int Contacted,
    int PendingFollowUps,
    int Won,
    int Lost);
