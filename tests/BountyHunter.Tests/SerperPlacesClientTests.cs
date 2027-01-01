using System.Net;
using System.Text;
using System.Text.Json;
using BountyHunter.Application.Options;
using BountyHunter.Infrastructure.External;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BountyHunter.Tests;

public sealed class SerperPlacesClientTests
{
    [Fact]
    public void ParsePlacesResponse_MapsAllFields_AndSupportsStringAndNumericCid()
    {
        const string json = """
            {
              "places": [
                {
                  "title": "Odonto Batel",
                  "address": "Rua Emiliano Perneta, 100 - Curitiba",
                  "rating": 4.8,
                  "ratingCount": 142,
                  "phoneNumber": "(41) 99999-8888",
                  "website": "https://instagram.com/odontobatel",
                  "cid": "123456789012345"
                },
                {
                  "title": "Clínica Sorriso",
                  "address": "Av. Batel, 500 - Curitiba",
                  "rating": 4.6,
                  "ratingCount": 40,
                  "cid": 987654321098765
                }
              ]
            }
            """;

        var places = SerperPlacesClient.ParsePlacesResponse(json);

        Assert.Equal(2, places.Count);

        var first = places[0];
        Assert.Equal("123456789012345", first.PlaceId);
        Assert.Equal("Odonto Batel", first.DisplayName);
        Assert.Equal("Rua Emiliano Perneta, 100 - Curitiba", first.FormattedAddress);
        Assert.Equal(4.8, first.Rating);
        Assert.Equal(142, first.UserRatingCount);
        Assert.Equal("(41) 99999-8888", first.NationalPhoneNumber);
        Assert.Equal("https://instagram.com/odontobatel", first.WebsiteUri);
        Assert.Equal("https://www.google.com/maps?cid=123456789012345", first.GoogleMapsUri);

        var second = places[1];
        Assert.Equal("987654321098765", second.PlaceId);
        Assert.Equal("https://www.google.com/maps?cid=987654321098765", second.GoogleMapsUri);
    }

    [Fact]
    public void ParsePlacesResponse_WithoutCid_GeneratesDeterministicSha256AndSearchUrl()
    {
        const string json = """
            {
              "places": [
                {
                  "title": "Estética Luz",
                  "address": "Rua XV, 200",
                  "rating": 4.5,
                  "ratingCount": 31
                }
              ]
            }
            """;

        var firstRun = SerperPlacesClient.ParsePlacesResponse(json);
        var secondRun = SerperPlacesClient.ParsePlacesResponse(json);

        Assert.Single(firstRun);
        var expectedId = SerperPlacesClient.ComputeDeterministicId("Estética Luz", "Rua XV, 200");
        Assert.Equal(64, expectedId.Length);
        Assert.Equal(expectedId, firstRun[0].PlaceId);
        Assert.Equal(firstRun[0].PlaceId, secondRun[0].PlaceId);
        Assert.StartsWith("https://www.google.com/maps/search/?api=1&query=", firstRun[0].GoogleMapsUri);
        Assert.Contains("Est%C3%A9tica", firstRun[0].GoogleMapsUri);
    }

    [Fact]
    public async Task SearchAsync_SendsExpectedEndpointHeaderAndPayload()
    {
        HttpRequestMessage? captured = null;
        string? capturedBody = null;

        var handler = new CaptureHandler(async req =>
        {
            captured = req;
            capturedBody = await req.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "places": [] }""", Encoding.UTF8, "application/json")
            };
        });

        var client = new SerperPlacesClient(
            new SingleClientFactory(handler),
            Options.Create(new BountyHunterOptions { SerperApiKey = "serper_test_key" }),
            NullLogger<SerperPlacesClient>.Instance);

        var results = await client.SearchAsync("clinica odontologica", "batel curitiba");

        Assert.Empty(results);
        Assert.NotNull(captured);
        Assert.Equal(HttpMethod.Post, captured.Method);
        Assert.Equal("https://google.serper.dev/places", captured.RequestUri!.ToString());
        Assert.True(captured.Headers.TryGetValues("X-API-KEY", out var keys));
        Assert.Equal("serper_test_key", keys.Single());

        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("clinica odontologica batel curitiba", doc.RootElement.GetProperty("q").GetString());
        Assert.Equal("br", doc.RootElement.GetProperty("gl").GetString());
        Assert.Equal("pt-br", doc.RootElement.GetProperty("hl").GetString());
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class CaptureHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => fn(request);
    }
}
