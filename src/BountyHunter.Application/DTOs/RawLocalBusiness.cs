namespace BountyHunter.Application.DTOs;

public sealed record RawLocalBusiness(
    string PlaceId,
    string DisplayName,
    string? FormattedAddress,
    string? NationalPhoneNumber,
    string? WebsiteUri,
    double Rating,
    int UserRatingCount,
    string? GoogleMapsUri);
