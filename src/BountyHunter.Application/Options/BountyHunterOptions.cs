using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace BountyHunter.Application.Options;

public sealed class BountyHunterOptions
{
    public const string SectionName = "BountyHunter";

    public static readonly string[] DefaultRedditFeeds =
    [
        "https://www.reddit.com/r/forhire/.rss",
        "https://www.reddit.com/r/freelance_forhire/new.rss",
        "https://www.reddit.com/r/HIRING/new.rss"
    ];

    public string DatabaseUrl { get; set; } = string.Empty;
    public string GroqApiKey { get; set; } = string.Empty;
    public string GroqModel { get; set; } = "llama-3.3-70b-versatile";
    public string TelegramBotToken { get; set; } = string.Empty;
    public long TelegramAllowedChatId { get; set; }
    public int? TelegramTopicHotId { get; set; }
    public int? TelegramTopicLocalId { get; set; }
    public string SerperApiKey { get; set; } = string.Empty;
    public string PageSpeedApiKey { get; set; } = string.Empty;
    public int RedditPollIntervalMinutes { get; set; } = 5;
    public string RedditUserAgent { get; set; } = "BountyHunterBot/1.0 (by /u/bountyhunter)";
    public string[] RedditFeeds { get; set; } = [.. DefaultRedditFeeds];
    public int MinAlertScore { get; set; } = 70;
    public double LocalMinRating { get; set; } = 4.3;
    public int LocalMinReviews { get; set; } = 25;
    public string OfferContext { get; set; } = string.Empty;

    public static BountyHunterOptions BindFromConfiguration(IConfiguration config)
    {
        var section = config.GetSection(SectionName);
        var options = new BountyHunterOptions();
        section.Bind(options);

        options.DatabaseUrl = GetString(config, "DATABASE_URL", options.DatabaseUrl);
        options.GroqApiKey = GetString(config, "GROQ_API_KEY", options.GroqApiKey);
        options.GroqModel = GetString(config, "GROQ_MODEL", options.GroqModel);
        options.TelegramBotToken = GetString(config, "TELEGRAM_BOT_TOKEN", options.TelegramBotToken);
        options.TelegramAllowedChatId = GetLong(config, "TELEGRAM_ALLOWED_CHAT_ID", options.TelegramAllowedChatId);
        options.TelegramTopicHotId = GetNullableInt(config, "TELEGRAM_TOPIC_HOT_ID", options.TelegramTopicHotId);
        options.TelegramTopicLocalId = GetNullableInt(config, "TELEGRAM_TOPIC_LOCAL_ID", options.TelegramTopicLocalId);
        options.SerperApiKey = GetString(config, "SERPER_API_KEY", options.SerperApiKey);
        options.PageSpeedApiKey = GetString(config, "PAGESPEED_API_KEY", options.PageSpeedApiKey);
        options.RedditPollIntervalMinutes = Math.Max(1, GetInt(config, "REDDIT_POLL_INTERVAL_MINUTES", options.RedditPollIntervalMinutes));
        options.RedditUserAgent = GetString(config, "REDDIT_USER_AGENT", options.RedditUserAgent);
        options.MinAlertScore = Math.Clamp(GetInt(config, "MIN_ALERT_SCORE", options.MinAlertScore), 0, 100);
        options.LocalMinRating = Math.Clamp(GetDouble(config, "LOCAL_MIN_RATING", options.LocalMinRating), 0.0, 5.0);
        options.LocalMinReviews = Math.Max(0, GetInt(config, "LOCAL_MIN_REVIEWS", options.LocalMinReviews));
        options.OfferContext = GetString(config, "OFFER_CONTEXT", options.OfferContext);

        var feedsRaw = config["REDDIT_FEEDS"];
        if (!string.IsNullOrWhiteSpace(feedsRaw))
        {
            var parsed = feedsRaw
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(u => Uri.TryCreate(u, UriKind.Absolute, out _))
                .ToArray();
            if (parsed.Length > 0)
            {
                options.RedditFeeds = parsed;
            }
        }

        if (options.RedditFeeds.Length == 0)
        {
            options.RedditFeeds = [.. DefaultRedditFeeds];
        }

        return options;
    }

    private static string GetString(IConfiguration config, string key, string fallback)
    {
        var value = config[key];
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static int GetInt(IConfiguration config, string key, int fallback) =>
        int.TryParse(config[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static int? GetNullableInt(IConfiguration config, string key, int? fallback)
    {
        var value = config[key];
        if (string.IsNullOrWhiteSpace(value))
            return fallback;
        return int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private static long GetLong(IConfiguration config, string key, long fallback) =>
        long.TryParse(config[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static double GetDouble(IConfiguration config, string key, double fallback) =>
        double.TryParse(config[key], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
}
