using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BountyHunter.Application.Options;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using BountyHunter.Infrastructure.External;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BountyHunter.Tests;

public sealed class GroqTriageServiceTests
{
    [Fact]
    public void ParseTriageJson_HandlesValidAndMarkdownFencedJson_AndClampsScore()
    {
        const string fenced = """
            ```json
            {
              "ai_score": 145,
              "is_scam_or_lowball": false,
              "summary_pt": "Projeto de API .NET + Postgres.",
              "pitch_draft": "Hey, saw your API spec...",
              "follow_up_draft": "Just bumping this up!"
            }
            ```
            """;

        var result = GroqTriageService.ParseTriageJson(fenced);

        Assert.Equal(100, result.AiScore);
        Assert.False(result.IsScamOrLowball);
        Assert.Equal("Projeto de API .NET + Postgres.", result.SummaryPt);
        Assert.Equal("Hey, saw your API spec...", result.PitchDraft);
        Assert.Equal("Just bumping this up!", result.FollowUpDraft);
    }

    [Fact]
    public async Task TriageRedditPostAsync_RetriesOn429WithRetryAfter()
    {
        var attempts = 0;
        var delays = new List<TimeSpan>();

        var handler = new StubHandler(_ =>
        {
            attempts++;
            if (attempts == 1)
            {
                var rateLimit = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                rateLimit.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(2));
                return rateLimit;
            }

            const string groqOk = """
                {
                  "choices": [
                    {
                      "message": {
                        "content": "{\"ai_score\":88,\"is_scam_or_lowball\":false,\"summary_pt\":\"Bot Telegram em C#.\",\"pitch_draft\":\"Hi, quick question about webhooks...\",\"follow_up_draft\":\"Checking in on the bot.\"}"
                      }
                    }
                  ]
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(groqOk, Encoding.UTF8, "application/json")
            };
        });

        var options = Options.Create(new BountyHunterOptions { GroqApiKey = "gsk_test" });
        var factory = new SingleClientFactory(handler);
        var service = new GroqTriageService(
            factory,
            options,
            NullLogger<GroqTriageService>.Instance,
            delayAsync: (ts, _) =>
            {
                delays.Add(ts);
                return Task.CompletedTask;
            });

        var result = await service.TriageRedditPostAsync(
            "[Hiring] C# Telegram Bot",
            "Need webhooks + postgres",
            "https://reddit.com/r/forhire/1",
            "u/test",
            ["c#", "telegram", "bot"]);

        Assert.Equal(2, attempts);
        Assert.Single(delays);
        Assert.Equal(TimeSpan.FromSeconds(2), delays[0]);
        Assert.Equal(88, result.AiScore);
        Assert.False(result.IsScamOrLowball);
    }

    [Fact]
    public void DefaultGroqModel_IsGptOss120b()
    {
        var options = new BountyHunterOptions();
        Assert.Equal("openai/gpt-oss-120b", options.GroqModel);
    }

    [Fact]
    public void LocalPitchAndRegeneratePrompts_ForbidAllTechnicalJargon()
    {
        var localPrompt = GroqTriageService.BuildLocalPitchSystemPrompt();
        var regenPrompt = GroqTriageService.BuildRegeneratePitchSystemPrompt(LeadSource.GooglePlaces);

        foreach (var term in GroqTriageService.ForbiddenLocalPitchTerms)
        {
            Assert.Contains(term, localPrompt, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(term, regenPrompt, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task GenerateLocalPitchAsync_SendsBusinessPainTranslationsWithoutRawEnumJargon()
    {
        string? capturedBody = null;
        var handler = new StubHandler(req =>
        {
            capturedBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            const string groqOk = """
                {
                  "choices": [
                    {
                      "message": {
                        "content": "{\"ai_score\":86,\"summary_pt\":\"Site com problema no celular.\",\"pitch_draft\":\"Olá! Vi a clínica no Google...\",\"follow_up_draft\":\"Passando rapidinho.\"}"
                      }
                    }
                  ]
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(groqOk, Encoding.UTF8, "application/json")
            };
        });

        var options = Options.Create(new BountyHunterOptions { GroqApiKey = "gsk_test" });
        var service = new GroqTriageService(new SingleClientFactory(handler), options, NullLogger<GroqTriageService>.Instance);

        var business = new LocalBusinessCandidate("p1", "Odonto Batel", "Rua A", "41999998888", "http://odontobatel.com.br", 4.8, 120, "https://maps/1");
        var audit = new SiteAuditResult
        {
            PrimaryIssue = SiteHealthIssue.NoHttps,
            Issues = [SiteHealthIssue.NoHttps, SiteHealthIssue.NoViewport],
            BaseScore = 55,
            DiagnosticSummary = "Sem HTTPS; Falta meta tag viewport."
        };

        await service.GenerateLocalPitchAsync(business, "clinica odontologica", audit);

        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody);
        Assert.Equal("openai/gpt-oss-120b", doc.RootElement.GetProperty("model").GetString());

        var userContent = doc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
        Assert.Contains("Site não seguro", userContent);
        Assert.Contains("desconfigurado e ruim de navegar pelo celular", userContent);
        Assert.DoesNotContain("NoViewport", userContent);
        Assert.DoesNotContain("NoHttps", userContent);
        Assert.DoesNotContain("meta tag", userContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PageSpeed", userContent, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://api.groq.com/openai/v1/")
        };
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(fn(request));
    }
}
