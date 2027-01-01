using System.Net;
using System.Net.Http.Headers;
using System.Text;
using BountyHunter.Application.Options;
using BountyHunter.Infrastructure.External;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BountyHunter.Tests;

public sealed class RedditRssCollectorTests
{
    private const string SampleAtomFeed = """
        <?xml version="1.0" encoding="UTF-8"?>
        <feed xmlns="http://www.w3.org/2005/Atom">
          <title>forhire</title>
          <entry>
            <id>t3_abc123</id>
            <title>[Hiring] C# .NET API Developer</title>
            <link href="https://www.reddit.com/r/forhire/comments/abc123/hiring/"/>
            <author><name>/u/client1</name></author>
            <updated>2027-01-01T19:00:00Z</updated>
            <content type="html">&lt;p&gt;Budget &lt;b&gt;$1500&lt;/b&gt;&lt;/p&gt;</content>
          </entry>
        </feed>
        """;

    [Fact]
    public async Task CollectAsync_Waits3SecondsSequentiallyBetweenFeeds_AndSendsAcceptHeader()
    {
        var delays = new List<TimeSpan>();
        var acceptHeaders = new List<string>();
        var calls = 0;

        var handler = new StubHandler(req =>
        {
            calls++;
            acceptHeaders.Add(req.Headers.Accept.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(SampleAtomFeed, Encoding.UTF8, "application/atom+xml")
            };
        });

        var options = Options.Create(new BountyHunterOptions
        {
            RedditUserAgent = "windows:bountyhunter:v1.0 (by /u/test)",
            RedditFeeds =
            [
                "https://www.reddit.com/r/forhire/.rss",
                "https://www.reddit.com/r/freelance_forhire/new.rss",
                "https://www.reddit.com/r/HIRING/new.rss"
            ]
        });

        var collector = new RedditRssCollector(
            new SingleClientFactory(handler),
            options,
            NullLogger<RedditRssCollector>.Instance,
            delayAsync: (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

        var posts = await collector.CollectAsync();

        Assert.Equal(3, calls);
        Assert.Equal(3, posts.Count);
        Assert.Equal(2, delays.Count);
        Assert.All(delays, d => Assert.Equal(TimeSpan.FromSeconds(3), d));
        Assert.All(acceptHeaders, h => Assert.Contains("application/atom+xml", h));
        Assert.All(acceptHeaders, h => Assert.Contains("application/rss+xml", h));
    }

    [Fact]
    public async Task CollectAsync_Retries429WithRetryAfter_AndSucceeds()
    {
        var delays = new List<TimeSpan>();
        var attempts = 0;

        var handler = new StubHandler(_ =>
        {
            attempts++;
            if (attempts == 1)
            {
                var rateLimit = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                rateLimit.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
                return rateLimit;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(SampleAtomFeed, Encoding.UTF8, "application/atom+xml")
            };
        });

        var options = Options.Create(new BountyHunterOptions
        {
            RedditFeeds = ["https://www.reddit.com/r/forhire/.rss"]
        });

        var collector = new RedditRssCollector(
            new SingleClientFactory(handler),
            options,
            NullLogger<RedditRssCollector>.Instance,
            delayAsync: (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

        var posts = await collector.CollectAsync();

        Assert.Equal(2, attempts);
        Assert.Single(delays);
        Assert.Equal(TimeSpan.FromSeconds(7), delays[0]);
        Assert.Single(posts);
        Assert.Equal("t3_abc123", posts[0].ExternalId);
    }

    [Fact]
    public async Task CollectAsync_SkipsPersistent429And404Gracefully_AndContinuesRemainingFeeds()
    {
        var handler = new StubHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("rate-limited"))
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            if (url.Contains("not-found"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(SampleAtomFeed, Encoding.UTF8, "application/atom+xml")
            };
        });

        var options = Options.Create(new BountyHunterOptions
        {
            RedditFeeds =
            [
                "https://www.reddit.com/r/rate-limited/.rss",
                "https://www.reddit.com/r/not-found/.rss",
                "https://www.reddit.com/r/forhire/.rss"
            ]
        });

        var collector = new RedditRssCollector(
            new SingleClientFactory(handler),
            options,
            NullLogger<RedditRssCollector>.Instance,
            delayAsync: (_, _) => Task.CompletedTask);

        var posts = await collector.CollectAsync();

        Assert.Single(posts);
        Assert.Equal("t3_abc123", posts[0].ExternalId);
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(fn(request));
    }
}
