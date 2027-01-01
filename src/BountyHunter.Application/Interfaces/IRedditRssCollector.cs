using BountyHunter.Application.DTOs;

namespace BountyHunter.Application.Interfaces;

public interface IRedditRssCollector
{
    Task<IReadOnlyList<RawRedditPost>> CollectAsync(CancellationToken ct = default);
}
