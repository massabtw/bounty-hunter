using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BountyHunter.Application.Options;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BountyHunter.Infrastructure.External;

public sealed class SerperPlacesClient(
    IHttpClientFactory httpClientFactory,
    IOptions<BountyHunterOptions> options,
    ILogger<SerperPlacesClient> logger) : ILocalPlacesService
{
    public const string HttpClientName = "SerperPlaces";
    public const string EndpointUrl = "https://google.serper.dev/places";

    public async Task<IReadOnlyList<LocalBusinessCandidate>> SearchAsync(
        string niche,
        string location,
        CancellationToken ct = default)
    {
        var apiKey = options.Value.SerperApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("SERPER_API_KEY não configurada.");
        }

        var client = httpClientFactory.CreateClient(HttpClientName);
        var query = $"{niche.Trim()} {location.Trim()}";
        var payload = JsonSerializer.Serialize(new
        {
            q = query,
            gl = "br",
            hl = "pt-br"
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, EndpointUrl)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("X-API-KEY", apiKey);

        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var err = await response.Content.ReadAsStringAsync(ct);
            logger.LogError("Serper Places API retornou HTTP {StatusCode}: {Body}", (int)response.StatusCode, err);
            throw new HttpRequestException($"Serper Places API retornou HTTP {(int)response.StatusCode}.", null, response.StatusCode);
        }

        var json = await response.Content.ReadAsStringAsync(ct);
        return ParsePlacesResponse(json);
    }

    public static IReadOnlyList<LocalBusinessCandidate> ParsePlacesResponse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("places", out var places) || places.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<LocalBusinessCandidate>();
        foreach (var place in places.EnumerateArray())
        {
            var title = place.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String
                ? titleEl.GetString()?.Trim()
                : null;

            if (string.IsNullOrWhiteSpace(title))
                continue;

            var address = place.TryGetProperty("address", out var addrEl) && addrEl.ValueKind == JsonValueKind.String
                ? addrEl.GetString()?.Trim()
                : null;

            var cid = ReadCid(place);
            var externalId = !string.IsNullOrWhiteSpace(cid)
                ? cid
                : ComputeDeterministicId(title, address);

            var phone = place.TryGetProperty("phoneNumber", out var phoneEl) && phoneEl.ValueKind == JsonValueKind.String
                ? phoneEl.GetString()?.Trim()
                : null;

            var website = place.TryGetProperty("website", out var webEl) && webEl.ValueKind == JsonValueKind.String
                ? webEl.GetString()?.Trim()
                : null;

            var rating = place.TryGetProperty("rating", out var ratingEl) && ratingEl.TryGetDouble(out var r)
                ? r
                : 0.0;

            var ratingCount = place.TryGetProperty("ratingCount", out var countEl) && countEl.TryGetInt32(out var c)
                ? c
                : 0;

            var mapsUri = !string.IsNullOrWhiteSpace(cid)
                ? $"https://www.google.com/maps?cid={Uri.EscapeDataString(cid)}"
                : $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString($"{title} {address}".Trim())}";

            list.Add(new LocalBusinessCandidate(externalId, title, address, phone, website, rating, ratingCount, mapsUri));
        }

        return list;
    }

    public static string ComputeDeterministicId(string title, string? address)
    {
        var input = $"{title}|{address ?? string.Empty}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string? ReadCid(JsonElement place)
    {
        if (!place.TryGetProperty("cid", out var cidEl))
            return null;

        var raw = cidEl.ValueKind switch
        {
            JsonValueKind.String => cidEl.GetString()?.Trim(),
            JsonValueKind.Number => cidEl.GetRawText().Trim(),
            _ => null
        };

        return string.IsNullOrWhiteSpace(raw) ? null : raw;
    }
}
