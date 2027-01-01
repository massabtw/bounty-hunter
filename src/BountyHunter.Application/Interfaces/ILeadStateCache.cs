namespace BountyHunter.Application.Interfaces;

public interface ILeadStateCache
{
    void Seed(IEnumerable<string> externalIds, DateTimeOffset? nextFollowUpDueAt);
    bool ContainsExternalId(string externalId);
    void AddExternalId(string externalId);
    int ExternalIdCount { get; }
    DateTimeOffset? GetNextFollowUpDueAt();
    void NotifyFollowUpScheduled(DateTimeOffset dueAt);
    void SetNextFollowUpDueAt(DateTimeOffset? nextDueAt);
}
