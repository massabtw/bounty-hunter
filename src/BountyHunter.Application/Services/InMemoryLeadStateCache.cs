using System.Collections.Concurrent;
using BountyHunter.Application.Interfaces;

namespace BountyHunter.Application.Services;

public sealed class InMemoryLeadStateCache : ILeadStateCache
{
    private readonly ConcurrentDictionary<string, byte> _externalIds = new(StringComparer.Ordinal);
    private readonly object _sync = new();
    private DateTimeOffset? _nextFollowUpDueAt;

    public int ExternalIdCount => _externalIds.Count;

    public void Seed(IEnumerable<string> externalIds, DateTimeOffset? nextFollowUpDueAt)
    {
        _externalIds.Clear();
        foreach (var id in externalIds)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                _externalIds.TryAdd(id, 0);
            }
        }

        lock (_sync)
        {
            _nextFollowUpDueAt = nextFollowUpDueAt;
        }
    }

    public bool ContainsExternalId(string externalId) =>
        !string.IsNullOrWhiteSpace(externalId) && _externalIds.ContainsKey(externalId);

    public void AddExternalId(string externalId)
    {
        if (!string.IsNullOrWhiteSpace(externalId))
        {
            _externalIds.TryAdd(externalId, 0);
        }
    }

    public DateTimeOffset? GetNextFollowUpDueAt()
    {
        lock (_sync)
        {
            return _nextFollowUpDueAt;
        }
    }

    public void NotifyFollowUpScheduled(DateTimeOffset dueAt)
    {
        lock (_sync)
        {
            if (_nextFollowUpDueAt is null || dueAt < _nextFollowUpDueAt.Value)
            {
                _nextFollowUpDueAt = dueAt;
            }
        }
    }

    public void SetNextFollowUpDueAt(DateTimeOffset? nextDueAt)
    {
        lock (_sync)
        {
            _nextFollowUpDueAt = nextDueAt;
        }
    }
}
