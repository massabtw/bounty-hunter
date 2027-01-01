namespace BountyHunter.Domain.Entities;

public sealed record LocalBusinessCandidate(
    string PlaceId,
    string DisplayName,
    string? FormattedAddress,
    string? NationalPhoneNumber,
    string? WebsiteUri,
    double Rating,
    int UserRatingCount,
    string? GoogleMapsUri);
