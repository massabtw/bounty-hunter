using System.Net;
using System.ServiceModel.Syndication;
using System.Text.RegularExpressions;
using System.Xml;
using BountyHunter.Application.DTOs;
using BountyHunter.Application.Interfaces;
using BountyHunter.Application.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BountyHunter.Infrastructure.External;

public sealed partial class RedditRssCollector : IRedditRssCollector
{
    public const string HttpClientName = "Reddit";
    public const string AcceptHeaderValue = "application/atom+xml, application/rss+xml, application/xml";
    public static readonly TimeSpan InterFeedDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan DefaultRetryAfterDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MinRetryAfterDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxRetryAfterDelay = TimeSpan.FromSeconds(30);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly BountyHunterOptions _options;
    private readonly ILogger<RedditRssCollector> _logger;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;

    public RedditRssCollector(
        IHttpClientFactory httpClientFactory,
        IOptions<BountyHunterOptions> options,
        ILogger<RedditRssCollector> logger,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
        _delayAsync = delayAsync ?? Task.Delay;
    }

    public async Task<IReadOnlyList<RawRedditPost>> CollectAsync(CancellationToken ct = default)
    {
        var client = _httpClientFactory.CreateClient(HttpClientName);
        var results = new List<RawRedditPost>();
        var feeds = _options.RedditFeeds;

        for (var i = 0; i < feeds.Length; i++)
        {
            ct.ThrowIfCancellationRequested();

            if (i > 0)
            {
                await _delayAsync(InterFeedDelay, ct);
            }

            var feedUrl = feeds[i];
            try
            {
                var posts = await FetchFeedAsync(client, feedUrl, ct);
                results.AddRange(posts);
            }
            catch (XmlException ex)
            {
                _logger.LogWarning(ex, "Feed Reddit {FeedUrl} retornou conteúdo não-XML (possível redirect para login).", feedUrl);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Falha ao coletar feed Reddit {FeedUrl}.", feedUrl);
            }
        }

        return results;
    }

    private async Task<List<RawRedditPost>> FetchFeedAsync(HttpClient client, string feedUrl, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, feedUrl);
            request.Headers.TryAddWithoutValidation("User-Agent", _options.RedditUserAgent);
            request.Headers.TryAddWithoutValidation("Accept", AcceptHeaderValue);

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                if (attempt == 0)
                {
                    var retryDelay = ComputeRetryAfterDelay(response);
                    _logger.LogWarning(
                        "Feed Reddit {FeedUrl} retornou HTTP 429. Aguardando {Delay}s antes de tentar novamente.",
                        feedUrl, retryDelay.TotalSeconds);
                    await _delayAsync(retryDelay, ct);
                    continue;
                }

                _logger.LogWarning("Feed Reddit {FeedUrl} permaneceu em HTTP 429 após retry. Ignorando neste ciclo.", feedUrl);
                return [];
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Feed Reddit {FeedUrl} retornou HTTP {StatusCode}.", feedUrl, (int)response.StatusCode);
                return [];
            }

            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri is not null && finalUri.AbsolutePath.StartsWith("/login", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Feed Reddit {FeedUrl} redirecionou para página de login ({FinalUri}). Ignorando neste ciclo.", feedUrl, finalUri);
                return [];
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var xmlReader = XmlReader.Create(stream, new XmlReaderSettings
            {
                Async = true,
                DtdProcessing = DtdProcessing.Ignore,
                IgnoreComments = true
            });

            var feed = SyndicationFeed.Load(xmlReader);
            if (feed is null)
                return [];

            var posts = new List<RawRedditPost>();
            foreach (var item in feed.Items)
            {
                var externalId = !string.IsNullOrWhiteSpace(item.Id)
                    ? item.Id.Trim()
                    : item.Links.FirstOrDefault()?.Uri?.ToString() ?? string.Empty;

                if (string.IsNullOrWhiteSpace(externalId))
                    continue;

                var title = WebUtility.HtmlDecode(item.Title?.Text ?? string.Empty).Trim();
                var url = item.Links.FirstOrDefault()?.Uri?.ToString() ?? string.Empty;
                var author = item.Authors.FirstOrDefault()?.Name?.Trim();
                var publishedAt = item.PublishDate != DateTimeOffset.MinValue
                    ? item.PublishDate.ToUniversalTime()
                    : item.LastUpdatedTime.ToUniversalTime();

                var rawHtml = (item.Content as TextSyndicationContent)?.Text
                    ?? item.Summary?.Text
                    ?? string.Empty;

                var cleanContent = StripHtml(rawHtml);
                if (cleanContent.Length > 4000)
                {
                    cleanContent = cleanContent[..4000];
                }

                posts.Add(new RawRedditPost(externalId, title, url, author, cleanContent, publishedAt));
            }

            return posts;
        }

        return [];
    }

    public static TimeSpan ComputeRetryAfterDelay(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
        {
            return Clamp(delta);
        }

        if (retryAfter?.Date is DateTimeOffset date)
        {
            var diff = date - DateTimeOffset.UtcNow;
            if (diff > TimeSpan.Zero)
            {
                return Clamp(diff);
            }
        }

        return DefaultRetryAfterDelay;
    }

    private static TimeSpan Clamp(TimeSpan value)
    {
        if (value < MinRetryAfterDelay) return MinRetryAfterDelay;
        if (value > MaxRetryAfterDelay) return MaxRetryAfterDelay;
        return value;
    }

    public static string StripHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        var withoutTags = HtmlTagRegex().Replace(html, " ");
        var decoded = WebUtility.HtmlDecode(withoutTags);
        return WhitespaceRegex().Replace(decoded, " ").Trim();
    }

    [GeneratedRegex("<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();
}
