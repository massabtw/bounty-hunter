namespace BountyHunter.Application.DTOs;

public sealed record RawRedditPost(
    string ExternalId,
    string Title,
    string Url,
    string? Author,
    string Content,
    DateTimeOffset PublishedAt);
