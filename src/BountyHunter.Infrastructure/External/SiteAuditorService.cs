using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BountyHunter.Application.Options;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using BountyHunter.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BountyHunter.Infrastructure.External;

public sealed partial class SiteAuditorService(
    IHttpClientFactory httpClientFactory,
    IOptions<BountyHunterOptions> options,
    ILogger<SiteAuditorService> logger) : ISiteAuditorService
{
    public const string SiteAuditClientName = "SiteAudit";
    public const string PageSpeedClientName = "PageSpeed";
    private const int MaxHtmlBytes = 256 * 1024;
    private const int SlowMobileThreshold = 55;

    private static readonly string[] SocialDomains =
    [
        "instagram.com",
        "facebook.com",
        "linktr.ee",
        "wa.me",
        "bit.ly",
        "bio.site"
    ];

    public async Task<SiteAuditResult> AuditAsync(string? websiteUri, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(websiteUri))
        {
            return new SiteAuditResult
            {
                PrimaryIssue = SiteHealthIssue.NoWebsite,
                Issues = [SiteHealthIssue.NoWebsite],
                BaseScore = 45,
                DiagnosticSummary = "Empresa não possui site oficial cadastrado no Google."
            };
        }

        var normalized = websiteUri.Trim();
        if (!normalized.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !normalized.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "http://" + normalized;
        }

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var targetUri))
        {
            return new SiteAuditResult
            {
                PrimaryIssue = SiteHealthIssue.BrokenHttp,
                Issues = [SiteHealthIssue.BrokenHttp],
                BaseScore = 50,
                OriginalUrl = websiteUri,
                DiagnosticSummary = $"URL inválida cadastrada no Google ({websiteUri})."
            };
        }

        if (IsSocialMediaUrl(targetUri))
        {
            return new SiteAuditResult
            {
                PrimaryIssue = SiteHealthIssue.SocialMediaOnly,
                Issues = [SiteHealthIssue.SocialMediaOnly],
                BaseScore = 40,
                OriginalUrl = websiteUri,
                FinalUrl = targetUri.ToString(),
                DiagnosticSummary = $"Link oficial aponta apenas para rede social/agregador ({targetUri.Host})."
            };
        }

        var issues = new List<SiteHealthIssue>();
        var score = 0;
        var notes = new List<string>();
        Uri finalUri = targetUri;
        int? statusCode = null;
        string htmlSnippet;

        var auditClient = httpClientFactory.CreateClient(SiteAuditClientName);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, targetUri);
            using var response = await auditClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);

            statusCode = (int)response.StatusCode;
            finalUri = response.RequestMessage?.RequestUri ?? targetUri;

            if (statusCode >= 400)
            {
                return new SiteAuditResult
                {
                    PrimaryIssue = SiteHealthIssue.BrokenHttp,
                    Issues = [SiteHealthIssue.BrokenHttp],
                    BaseScore = 50,
                    OriginalUrl = websiteUri,
                    FinalUrl = finalUri.ToString(),
                    HttpStatusCode = statusCode,
                    DiagnosticSummary = $"Site retornando erro HTTP {statusCode}."
                };
            }

            htmlSnippet = await ReadLimitedTextAsync(response.Content, MaxHtmlBytes, timeoutCts.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Falha ao auditar site {Url}.", targetUri);
            return new SiteAuditResult
            {
                PrimaryIssue = SiteHealthIssue.BrokenHttp,
                Issues = [SiteHealthIssue.BrokenHttp],
                BaseScore = 50,
                OriginalUrl = websiteUri,
                DiagnosticSummary = "Site fora do ar, lento demais (>8s) ou com erro de certificado SSL."
            };
        }

        if (!finalUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(SiteHealthIssue.NoHttps);
            score += 30;
            notes.Add("Sem HTTPS (navegador exibe aviso 'Não seguro')");
        }

        if (!ViewportMetaRegex().IsMatch(htmlSnippet))
        {
            issues.Add(SiteHealthIssue.NoViewport);
            score += 25;
            notes.Add("Falta meta tag viewport (layout quebrado no celular)");
        }

        int? mobileScore = null;
        if (!string.IsNullOrWhiteSpace(options.Value.PageSpeedApiKey))
        {
            mobileScore = await TryGetPageSpeedMobileScoreAsync(finalUri.ToString(), ct);
            if (mobileScore.HasValue && mobileScore.Value < SlowMobileThreshold)
            {
                issues.Add(SiteHealthIssue.SlowMobile);
                score += 25;
                notes.Add($"Performance mobile baixa no PageSpeed ({mobileScore.Value}/100)");
            }
        }

        if (issues.Count == 0)
        {
            return new SiteAuditResult
            {
                PrimaryIssue = SiteHealthIssue.Healthy,
                Issues = [SiteHealthIssue.Healthy],
                BaseScore = 0,
                OriginalUrl = websiteUri,
                FinalUrl = finalUri.ToString(),
                HttpStatusCode = statusCode,
                MobilePerformanceScore = mobileScore,
                DiagnosticSummary = "Site saudável."
            };
        }

        var primary = PickPrimaryIssue(issues);
        return new SiteAuditResult
        {
            PrimaryIssue = primary,
            Issues = issues,
            BaseScore = Math.Min(100, score),
            OriginalUrl = websiteUri,
            FinalUrl = finalUri.ToString(),
            HttpStatusCode = statusCode,
            MobilePerformanceScore = mobileScore,
            DiagnosticSummary = string.Join("; ", notes) + "."
        };
    }

    public static bool IsSocialMediaUrl(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();
        return SocialDomains.Any(domain =>
            host.Equals(domain, StringComparison.Ordinal) ||
            host.EndsWith("." + domain, StringComparison.Ordinal));
    }

    private async Task<int?> TryGetPageSpeedMobileScoreAsync(string url, CancellationToken ct)
    {
        try
        {
            var client = httpClientFactory.CreateClient(PageSpeedClientName);
            var endpoint =
                $"https://www.googleapis.com/pagespeedonline/v5/runPagespeed?url={Uri.EscapeDataString(url)}&strategy=mobile&category=performance";

            if (!string.IsNullOrWhiteSpace(options.Value.PageSpeedApiKey))
            {
                endpoint += $"&key={Uri.EscapeDataString(options.Value.PageSpeedApiKey)}";
            }

            using var response = await client.GetAsync(endpoint, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("PageSpeed retornou HTTP {StatusCode} para {Url}. Prosseguindo sem nota mobile.", (int)response.StatusCode, url);
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("lighthouseResult", out var lh) &&
                lh.TryGetProperty("categories", out var cats) &&
                cats.TryGetProperty("performance", out var perf) &&
                perf.TryGetProperty("score", out var scoreEl) &&
                scoreEl.TryGetDouble(out var scoreVal))
            {
                return (int)Math.Round(scoreVal * 100);
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Falha ao consultar PageSpeed para {Url}. Prosseguindo sem nota mobile.", url);
            return null;
        }
    }

    private static async Task<string> ReadLimitedTextAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct);
        var buffer = new byte[Math.Min(maxBytes, 8192)];
        using var ms = new MemoryStream();
        var total = 0;

        while (total < maxBytes)
        {
            var toRead = Math.Min(buffer.Length, maxBytes - total);
            var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), ct);
            if (read <= 0)
                break;

            ms.Write(buffer, 0, read);
            total += read;

            var current = Encoding.UTF8.GetString(ms.ToArray());
            if (current.Contains("</head>", StringComparison.OrdinalIgnoreCase))
            {
                return current;
            }
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static SiteHealthIssue PickPrimaryIssue(IReadOnlyList<SiteHealthIssue> issues)
    {
        SiteHealthIssue[] priority =
        [
            SiteHealthIssue.BrokenHttp,
            SiteHealthIssue.NoWebsite,
            SiteHealthIssue.SocialMediaOnly,
            SiteHealthIssue.NoHttps,
            SiteHealthIssue.SlowMobile,
            SiteHealthIssue.NoViewport
        ];

        foreach (var candidate in priority)
        {
            if (issues.Contains(candidate))
                return candidate;
        }

        return issues[0];
    }

    [GeneratedRegex("""<meta\b[^>]*\bname\s*=\s*["']?\s*viewport\s*["']?[^>]*>""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ViewportMetaRegex();
}
