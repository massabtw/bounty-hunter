using BountyHunter.Application.DTOs;
using BountyHunter.Application.Services;

namespace BountyHunter.Tests;

public sealed class RedditPostFilterTests
{
    private readonly RedditPostFilter _filter = new();
    private readonly DateTimeOffset _now = new(2027, 1, 1, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Evaluate_AcceptsValidHiringPost_AndDetectsSignals()
    {
        var post = new RawRedditPost(
            "r1",
            "[Hiring] Need a C# / .NET developer to build a Telegram bot and API",
            "https://reddit.com/r/forhire/1",
            "client1",
            "We need Postgres integration and automation scripts. Budget $1500.",
            _now.AddMinutes(-30));

        var result = _filter.Evaluate(post, _now);

        Assert.True(result.Accepted);
        Assert.Contains("c#", result.MatchedSignals);
        Assert.Contains(".net", result.MatchedSignals);
        Assert.Contains("developer", result.MatchedSignals);
        Assert.Contains("telegram", result.MatchedSignals);
        Assert.Contains("bot", result.MatchedSignals);
        Assert.Contains("api", result.MatchedSignals);
        Assert.Contains("postgres", result.MatchedSignals);
        Assert.Contains("automation", result.MatchedSignals);
        Assert.True(result.PriorityScore > 0);
    }

    [Fact]
    public void Evaluate_RejectsForHirePost()
    {
        var post = new RawRedditPost(
            "r2",
            "[For Hire] Senior .NET developer available",
            "https://reddit.com/r/forhire/2",
            "dev1",
            "I build APIs and websites.",
            _now.AddMinutes(-10));

        var result = _filter.Evaluate(post, _now);

        Assert.False(result.Accepted);
    }

    [Fact]
    public void Evaluate_RejectsHiringAndForHireMixedPost()
    {
        var post = new RawRedditPost(
            "r3",
            "[Hiring] / [For Hire] Something weird",
            "https://reddit.com/r/forhire/3",
            "u",
            "body",
            _now.AddMinutes(-10));

        var result = _filter.Evaluate(post, _now);

        Assert.False(result.Accepted);
    }

    [Fact]
    public void Evaluate_RejectsStalePostOlderThan4Hours()
    {
        var post = new RawRedditPost(
            "r4",
            "[Hiring] Next.js developer for SaaS MVP",
            "https://reddit.com/r/forhire/4",
            "u",
            "Budget $2000",
            _now.AddHours(-4).AddMinutes(-1));

        var result = _filter.Evaluate(post, _now);

        Assert.False(result.Accepted);
    }

    [Theory]
    [InlineData("[Hiring] Video editor for YouTube channel")]
    [InlineData("[Hiring] Need thumbnail designer ASAP")]
    [InlineData("[Hiring] OnlyFans chatter needed")]
    [InlineData("[Hiring] Voice actor for commercial")]
    [InlineData("[Hiring] TikTok creator for brand")]
    [InlineData("[Hiring] UGC creator wanted")]
    [InlineData("[Hiring] Logo design for startup")]
    public void Evaluate_RejectsBlockedKeywords(string title)
    {
        var post = new RawRedditPost("r5", title, "https://reddit.com/r/forhire/5", "u", "body", _now.AddMinutes(-5));

        var result = _filter.Evaluate(post, _now);

        Assert.False(result.Accepted);
    }

    [Fact]
    public void Evaluate_DoesNotMatchAiInsideOrdinaryWords()
    {
        var post = new RawRedditPost(
            "r6",
            "[Hiring] Assistant to wait for email replies",
            "https://reddit.com/r/forhire/6",
            "u",
            "Please send mail daily to our main inbox.",
            _now.AddMinutes(-15));

        var result = _filter.Evaluate(post, _now);

        Assert.True(result.Accepted);
        Assert.DoesNotContain("ai", result.MatchedSignals);
    }

    [Fact]
    public void Evaluate_MatchesStandaloneAiToken()
    {
        var post = new RawRedditPost(
            "r7",
            "[Hiring] AI agent engineer",
            "https://reddit.com/r/forhire/7",
            "u",
            "Build an LLM workflow.",
            _now.AddMinutes(-15));

        var result = _filter.Evaluate(post, _now);

        Assert.True(result.Accepted);
        Assert.Contains("ai", result.MatchedSignals);
    }
}
