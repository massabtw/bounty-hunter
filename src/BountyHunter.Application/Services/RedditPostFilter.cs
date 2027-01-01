using System.Text.RegularExpressions;
using BountyHunter.Application.DTOs;

namespace BountyHunter.Application.Services;

public sealed partial class RedditPostFilter
{
    public static readonly TimeSpan MaxPostAge = TimeSpan.FromHours(4);

    public static readonly string[] BlockedTitleKeywords =
    [
        "video editor",
        "thumbnail",
        "onlyfans",
        "chatter",
        "voice actor",
        "tiktok",
        "ugc",
        "logo design"
    ];

    private static readonly (string Label, Regex Pattern)[] TechnicalSignals =
    [
        ("developer", DeveloperRegex()),
        ("backend", BackendRegex()),
        ("frontend", FrontendRegex()),
        ("api", ApiRegex()),
        ("bot", BotRegex()),
        ("automation", AutomationRegex()),
        ("scraper", ScraperRegex()),
        ("website", WebsiteRegex()),
        ("landing page", LandingPageRegex()),
        ("nextjs", NextJsRegex()),
        ("c#", CSharpRegex()),
        (".net", DotNetRegex()),
        ("postgres", PostgresRegex()),
        ("saas", SaasRegex()),
        ("mvp", MvpRegex()),
        ("telegram", TelegramRegex()),
        ("discord", DiscordRegex()),
        ("ai", AiRegex())
    ];

    public FilterResult Evaluate(RawRedditPost post, DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(post.Title))
            return FilterResult.Reject("Título vazio");

        var title = post.Title;

        if (!title.Contains("[hiring]", StringComparison.OrdinalIgnoreCase))
            return FilterResult.Reject("Não contém [Hiring]");

        if (title.Contains("[for hire]", StringComparison.OrdinalIgnoreCase))
            return FilterResult.Reject("Contém [For Hire]");

        if (post.PublishedAt < utcNow - MaxPostAge)
            return FilterResult.Reject("Post com mais de 4 horas");

        foreach (var blocked in BlockedTitleKeywords)
        {
            if (title.Contains(blocked, StringComparison.OrdinalIgnoreCase))
                return FilterResult.Reject($"Keyword fora de escopo: {blocked}");
        }

        var combined = $"{title}\n{post.Content}";
        var matched = new List<string>();
        var priority = 0;

        foreach (var (label, regex) in TechnicalSignals)
        {
            if (regex.IsMatch(title))
            {
                matched.Add(label);
                priority += 3;
            }
            else if (regex.IsMatch(combined))
            {
                matched.Add(label);
                priority += 1;
            }
        }

        return new FilterResult(true, null, matched, priority);
    }

    public sealed record FilterResult(
        bool Accepted,
        string? RejectReason,
        IReadOnlyList<string> MatchedSignals,
        int PriorityScore)
    {
        public static FilterResult Reject(string reason) => new(false, reason, [], 0);
    }

    [GeneratedRegex(@"\bdeveloper(s|ment)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeveloperRegex();

    [GeneratedRegex(@"\bback[\s-]?end\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BackendRegex();

    [GeneratedRegex(@"\bfront[\s-]?end\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FrontendRegex();

    [GeneratedRegex(@"\bapis?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ApiRegex();

    [GeneratedRegex(@"\bbots?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BotRegex();

    [GeneratedRegex(@"\bautomat(e|ed|ion|ing)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AutomationRegex();

    [GeneratedRegex(@"\bscrap(er|ing|e)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScraperRegex();

    [GeneratedRegex(@"\bwebsites?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WebsiteRegex();

    [GeneratedRegex(@"\blanding\s+pages?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LandingPageRegex();

    [GeneratedRegex(@"\bnext\.?js\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NextJsRegex();

    [GeneratedRegex(@"(?<!\w)c#(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CSharpRegex();

    [GeneratedRegex(@"(?<!\w)\.net\b|\bdotnet\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DotNetRegex();

    [GeneratedRegex(@"\bpostgres(ql)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PostgresRegex();

    [GeneratedRegex(@"\bsaas\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SaasRegex();

    [GeneratedRegex(@"\bmvp\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MvpRegex();

    [GeneratedRegex(@"\btelegram\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TelegramRegex();

    [GeneratedRegex(@"\bdiscord\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiscordRegex();

    [GeneratedRegex(@"\bai\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AiRegex();
}
