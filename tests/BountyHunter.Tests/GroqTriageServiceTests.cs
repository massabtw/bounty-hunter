using System.Net;
using System.Net.Http.Headers;
using System.Text;
using BountyHunter.Application.Options;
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
