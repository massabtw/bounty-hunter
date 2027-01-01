using System.Net;
using System.Text;
using BountyHunter.Application.Options;
using BountyHunter.Domain.Enums;
using BountyHunter.Infrastructure.External;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BountyHunter.Tests;

public sealed class SiteAuditorServiceTests
{
    [Fact]
    public async Task AuditAsync_NullOrEmpty_ReturnsNoWebsite()
    {
        var auditor = CreateAuditor(_ => new HttpResponseMessage(HttpStatusCode.OK), _ => new HttpResponseMessage(HttpStatusCode.OK));

        var result = await auditor.AuditAsync(null);

        Assert.Equal(SiteHealthIssue.NoWebsite, result.PrimaryIssue);
        Assert.Equal(45, result.BaseScore);
        Assert.False(result.IsHealthy);
    }

    [Theory]
    [InlineData("https://www.instagram.com/clinica.exemplo")]
    [InlineData("https://linktr.ee/clinica")]
    [InlineData("https://wa.me/5541999998888")]
    [InlineData("https://facebook.com/clinica")]
    [InlineData("https://bit.ly/abc123")]
    [InlineData("https://bio.site/clinica")]
    public async Task AuditAsync_SocialLinks_ReturnsSocialMediaOnly(string url)
    {
        var auditor = CreateAuditor(_ => throw new InvalidOperationException("Should not call HTTP"), _ => throw new InvalidOperationException("Should not call PageSpeed"));

        var result = await auditor.AuditAsync(url);

        Assert.Equal(SiteHealthIssue.SocialMediaOnly, result.PrimaryIssue);
        Assert.Equal(40, result.BaseScore);
    }

    [Fact]
    public async Task AuditAsync_Http500_ReturnsBrokenHttp()
    {
        var auditor = CreateAuditor(
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            _ => new HttpResponseMessage(HttpStatusCode.OK));

        var result = await auditor.AuditAsync("https://exemplo.com.br");

        Assert.Equal(SiteHealthIssue.BrokenHttp, result.PrimaryIssue);
        Assert.Equal(50, result.BaseScore);
        Assert.Equal(500, result.HttpStatusCode);
    }

    [Fact]
    public async Task AuditAsync_HttpException_ReturnsBrokenHttp()
    {
        var auditor = CreateAuditor(
            _ => throw new HttpRequestException("SSL error"),
            _ => new HttpResponseMessage(HttpStatusCode.OK));

        var result = await auditor.AuditAsync("https://ssl-quebrado.com.br");

        Assert.Equal(SiteHealthIssue.BrokenHttp, result.PrimaryIssue);
        Assert.Equal(50, result.BaseScore);
    }

    [Fact]
    public async Task AuditAsync_HttpWithoutHttpsAndMissingViewport_DetectsBoth()
    {
        var auditor = CreateAuditor(
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html><head><title>Oi</title></head><body>Sem viewport</body></html>", Encoding.UTF8, "text/html")
            },
            _ => JsonResponse("""{ "lighthouseResult": { "categories": { "performance": { "score": 0.90 } } } }"""));

        var result = await auditor.AuditAsync("http://semhttps.com.br");

        Assert.Equal(SiteHealthIssue.NoHttps, result.PrimaryIssue);
        Assert.Contains(SiteHealthIssue.NoHttps, result.Issues);
        Assert.Contains(SiteHealthIssue.NoViewport, result.Issues);
        Assert.Equal(55, result.BaseScore);
    }

    [Fact]
    public async Task AuditAsync_SlowMobilePageSpeed_DetectsSlowMobile()
    {
        var auditor = CreateAuditor(
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""<html><head><meta name="viewport" content="width=device-width, initial-scale=1.0"></head></html>""", Encoding.UTF8, "text/html")
            },
            _ => JsonResponse("""{ "lighthouseResult": { "categories": { "performance": { "score": 0.42 } } } }"""));

        var result = await auditor.AuditAsync("https://lento.com.br");

        Assert.Equal(SiteHealthIssue.SlowMobile, result.PrimaryIssue);
        Assert.Equal(42, result.MobilePerformanceScore);
        Assert.Equal(25, result.BaseScore);
    }

    [Fact]
    public async Task AuditAsync_HealthySite_ReturnsHealthy()
    {
        var auditor = CreateAuditor(
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""<html><head><meta name="viewport" content="width=device-width, initial-scale=1.0"></head></html>""", Encoding.UTF8, "text/html")
            },
            _ => JsonResponse("""{ "lighthouseResult": { "categories": { "performance": { "score": 0.85 } } } }"""));

        var result = await auditor.AuditAsync("https://saudavel.com.br");

        Assert.True(result.IsHealthy);
        Assert.Equal(SiteHealthIssue.Healthy, result.PrimaryIssue);
        Assert.Equal(0, result.BaseScore);
        Assert.Equal(85, result.MobilePerformanceScore);
    }

    [Fact]
    public async Task AuditAsync_WithoutPageSpeedApiKey_SkipsPageSpeedCallAndPerformsNativeAudit()
    {
        var auditor = CreateAuditor(
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""<html><head><title>Oi</title></head><body>Sem viewport</body></html>""", Encoding.UTF8, "text/html")
            },
            _ => throw new InvalidOperationException("PageSpeed não deve ser chamado sem PAGESPEED_API_KEY."),
            pageSpeedApiKey: "");

        var result = await auditor.AuditAsync("https://semviewport.com.br");

        Assert.Equal(SiteHealthIssue.NoViewport, result.PrimaryIssue);
        Assert.Null(result.MobilePerformanceScore);
        Assert.Equal(25, result.BaseScore);
    }

    [Fact]
    public async Task AuditAsync_DetectsViewportAfterMoreThan64KbOfInlineCss()
    {
        var largeInlineCss = new string('a', 110 * 1024);
        var html = $"<html><head><style>{largeInlineCss}</style><meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\"></head><body>Ok</body></html>";

        var auditor = CreateAuditor(
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(html, Encoding.UTF8, "text/html")
            },
            _ => throw new InvalidOperationException("PageSpeed não deve ser chamado sem chave."),
            pageSpeedApiKey: "");

        var result = await auditor.AuditAsync("https://elementor-pesado.com.br");

        Assert.True(result.IsHealthy);
        Assert.Equal(SiteHealthIssue.Healthy, result.PrimaryIssue);
    }

    [Fact]
    public async Task AuditAsync_DetectsViewportWithSpacesAndReorderedAttributes()
    {
        const string html = """<html><head><meta content="width=device-width"   NAME = ' viewport ' /></head><body>Ok</body></html>""";

        var auditor = CreateAuditor(
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(html, Encoding.UTF8, "text/html")
            },
            _ => throw new InvalidOperationException("PageSpeed não deve ser chamado sem chave."),
            pageSpeedApiKey: "");

        var result = await auditor.AuditAsync("https://reordenado.com.br");

        Assert.True(result.IsHealthy);
        Assert.Equal(SiteHealthIssue.Healthy, result.PrimaryIssue);
    }

    private static SiteAuditorService CreateAuditor(
        Func<HttpRequestMessage, HttpResponseMessage> siteHandler,
        Func<HttpRequestMessage, HttpResponseMessage> pageSpeedHandler,
        string pageSpeedApiKey = "test-pagespeed-key")
    {
        var factory = new FakeHttpClientFactory(new Dictionary<string, HttpMessageHandler>
        {
            [SiteAuditorService.SiteAuditClientName] = new StubHttpMessageHandler(siteHandler),
            [SiteAuditorService.PageSpeedClientName] = new StubHttpMessageHandler(pageSpeedHandler)
        });

        var options = Options.Create(new BountyHunterOptions { PageSpeedApiKey = pageSpeedApiKey });
        return new SiteAuditorService(factory, options, NullLogger<SiteAuditorService>.Instance);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class FakeHttpClientFactory(Dictionary<string, HttpMessageHandler> handlers) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handlers[name], disposeHandler: false);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
