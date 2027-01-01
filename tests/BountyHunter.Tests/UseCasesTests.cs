using BountyHunter.Application.DTOs;
using BountyHunter.Application.Interfaces;
using BountyHunter.Application.Options;
using BountyHunter.Application.Services;
using BountyHunter.Application.UseCases;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using BountyHunter.Domain.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BountyHunter.Tests;

public sealed class UseCasesTests
{
    [Fact]
    public async Task ProcessRedditFeedsUseCase_SavesLowScoreWithoutAlert_AndAlertsHighScore()
    {
        var now = DateTimeOffset.UtcNow;
        var collector = new FakeRedditCollector(
        [
            new RawRedditPost("dup-1", "[Hiring] API Dev", "https://r/dup", "u", "API", now.AddMinutes(-5)),
            new RawRedditPost("low-1", "[Hiring] Website", "https://r/low", "u", "Cheap equity", now.AddMinutes(-5)),
            new RawRedditPost("hot-1", "[Hiring] C# .NET API Developer", "https://r/hot", "u", "Budget $2000", now.AddMinutes(-5))
        ]);

        var repo = new InMemoryLeadRepository();
        await repo.InsertAsync(new Lead { ExternalId = "dup-1", Source = LeadSource.RedditRss, Title = "Existing" });

        var cache = new InMemoryLeadStateCache();
        cache.Seed(["dup-1"], null);

        var ai = new FakeAiService((title, _) =>
            title.Contains("Website")
                ? new AiTriageResult(40, true, "Equity only", "skip", "skip")
                : new AiTriageResult(91, false, "API .NET paga bem", "Hi!", "Follow up"));

        var notifier = new FakeNotifier();
        var options = Options.Create(new BountyHunterOptions { MinAlertScore = 70 });

        var useCase = new ProcessRedditFeedsUseCase(
            collector, new RedditPostFilter(), cache, repo, ai, notifier, options, NullLogger<ProcessRedditFeedsUseCase>.Instance);

        var summary = await useCase.ExecuteAsync();

        Assert.Equal(3, summary.Collected);
        Assert.Equal(1, summary.Duplicates);
        Assert.Equal(2, summary.Triaged);
        Assert.Equal(1, summary.Alerted);
        Assert.Single(notifier.LeadAlerts);
        Assert.Equal("hot-1", notifier.LeadAlerts[0].ExternalId);
        Assert.True(await repo.ExistsByExternalIdAsync("low-1"));
        Assert.True(cache.ContainsExternalId("low-1"));
        Assert.True(cache.ContainsExternalId("hot-1"));
    }

    [Fact]
    public async Task ProcessRedditFeedsUseCase_SkipsDatabaseCompletely_WhenPostsFilteredOrCached()
    {
        var now = DateTimeOffset.UtcNow;
        var collector = new FakeRedditCollector(
        [
            new RawRedditPost("cached-1", "[Hiring] C# Developer", "https://r/c1", "u", "API", now.AddMinutes(-5)),
            new RawRedditPost("fh-1", "[For Hire] Dev", "https://r/fh", "u", "body", now.AddMinutes(-5)),
            new RawRedditPost("blocked-1", "[Hiring] Video editor", "https://r/ve", "u", "body", now.AddMinutes(-5))
        ]);

        var cache = new InMemoryLeadStateCache();
        cache.Seed(["cached-1"], null);
        var repo = new InMemoryLeadRepository();
        var ai = new FakeAiService((_, _) => throw new InvalidOperationException("Não deveria chamar Groq."));
        var notifier = new FakeNotifier();
        var options = Options.Create(new BountyHunterOptions { MinAlertScore = 70 });

        var useCase = new ProcessRedditFeedsUseCase(
            collector, new RedditPostFilter(), cache, repo, ai, notifier, options, NullLogger<ProcessRedditFeedsUseCase>.Instance);

        var summary = await useCase.ExecuteAsync();

        Assert.Equal(3, summary.Collected);
        Assert.Equal(1, summary.Duplicates);
        Assert.Equal(2, summary.FilteredOut);
        Assert.Equal(0, summary.Triaged);
        Assert.Equal(0, summary.Alerted);
        Assert.Equal(0, repo.DbCallCount);
    }

    [Fact]
    public async Task HuntLocalBusinessesUseCase_FiltersReputation_SkipsHealthyWithoutGroq_AndAlertsUnhealthy()
    {
        var places = new FakePlacesService(
        [
            new LocalBusinessCandidate("low-rep", "Loja Pequena", "Rua A", "41999990001", null, 4.1, 30, "https://maps/1"),
            new LocalBusinessCandidate("few-rev", "Clínica Nova", "Rua B", "41999990002", null, 4.9, 10, "https://maps/2"),
            new LocalBusinessCandidate("healthy", "Clínica Top", "Rua C", "41999990003", "https://clinicatop.com.br", 4.8, 120, "https://maps/3"),
            new LocalBusinessCandidate("target", "Odonto Batel", "Rua D", "(41) 99999-8888", "https://instagram.com/odontobatel", 4.7, 85, "https://maps/4")
        ]);

        var auditor = new FakeAuditor(url => url == "https://clinicatop.com.br"
            ? new SiteAuditResult { PrimaryIssue = SiteHealthIssue.Healthy, Issues = [SiteHealthIssue.Healthy] }
            : new SiteAuditResult { PrimaryIssue = SiteHealthIssue.SocialMediaOnly, Issues = [SiteHealthIssue.SocialMediaOnly], BaseScore = 40, DiagnosticSummary = "Só Instagram." });

        var ai = new FakeAiService((_, _) => new AiTriageResult(85, false, "Só usa Instagram.", "Olá!", "Retomando"));
        var cache = new InMemoryLeadStateCache();
        var repo = new InMemoryLeadRepository();
        var notifier = new FakeNotifier();
        var options = Options.Create(new BountyHunterOptions { LocalMinRating = 4.3, LocalMinReviews = 25 });

        var useCase = new HuntLocalBusinessesUseCase(
            places, auditor, cache, repo, ai, notifier, options, NullLogger<HuntLocalBusinessesUseCase>.Instance);

        var summary = await useCase.ExecuteAsync("clinica odontologica", "batel curitiba");

        Assert.Equal(4, summary.TotalFound);
        Assert.Equal(2, summary.FilteredByReputation);
        Assert.Equal(1, summary.DiscardedHealthy);
        Assert.Equal(1, summary.LeadsApproved);
        Assert.Equal(1, ai.LocalCallCount); // Healthy não gastou token!
        Assert.True(cache.ContainsExternalId("target"));
        Assert.Single(notifier.LeadAlerts);
        Assert.Equal("+5541999998888", notifier.LeadAlerts[0].ContactInfo);
    }

    [Fact]
    public async Task ProcessFollowUpsUseCase_SendsDueAlertsAndMarksFollowUpSent()
    {
        var repo = new InMemoryLeadRepository();
        var dueId = await repo.InsertAsync(new Lead
        {
            ExternalId = "f-1",
            Source = LeadSource.GooglePlaces,
            Status = LeadStatus.Contacted,
            Title = "Odonto Batel",
            FollowUpDraft = "Oi, conseguiu ver?"
        });
        await repo.MarkContactedAsync(dueId!.Value, DateTimeOffset.UtcNow.AddHours(-50), DateTimeOffset.UtcNow.AddHours(-2));

        var futureId = await repo.InsertAsync(new Lead
        {
            ExternalId = "f-2",
            Source = LeadSource.RedditRss,
            Status = LeadStatus.Contacted,
            Title = "Future Lead",
            FollowUpDraft = "Still there?"
        });
        await repo.MarkContactedAsync(futureId!.Value, DateTimeOffset.UtcNow.AddHours(-5), DateTimeOffset.UtcNow.AddHours(43));

        var cache = new InMemoryLeadStateCache();
        cache.Seed(["f-1", "f-2"], DateTimeOffset.UtcNow.AddHours(-2));
        var notifier = new FakeNotifier();
        var useCase = new ProcessFollowUpsUseCase(cache, repo, notifier, NullLogger<ProcessFollowUpsUseCase>.Instance);

        var sent = await useCase.ExecuteAsync();

        Assert.Equal(1, sent);
        Assert.Single(notifier.FollowUpAlerts);
        Assert.Equal("f-1", notifier.FollowUpAlerts[0].ExternalId);
        Assert.Equal(LeadStatus.FollowUpSent, (await repo.GetByIdAsync(dueId.Value))!.Status);
        Assert.Equal(LeadStatus.Contacted, (await repo.GetByIdAsync(futureId.Value))!.Status);
        Assert.NotNull(cache.GetNextFollowUpDueAt());
        Assert.True(cache.GetNextFollowUpDueAt()!.Value > DateTimeOffset.UtcNow.AddHours(40));
    }

    [Fact]
    public async Task RegeneratePitchUseCase_UpdatesPitchInRepository()
    {
        var repo = new InMemoryLeadRepository();
        var id = await repo.InsertAsync(new Lead
        {
            ExternalId = "regen-1",
            Source = LeadSource.RedditRss,
            Title = "Build API",
            PitchDraft = "Old pitch"
        });

        var ai = new FakeAiService((_, _) => new AiTriageResult(80, false, "", "", ""));
        var useCase = new RegeneratePitchUseCase(repo, ai);

        var updated = await useCase.ExecuteAsync(id!.Value);

        Assert.NotNull(updated);
        Assert.Equal("New sharper pitch", updated.PitchDraft);
        Assert.Equal("New sharper pitch", (await repo.GetByIdAsync(id.Value))!.PitchDraft);
    }

    private sealed class FakeRedditCollector(IReadOnlyList<RawRedditPost> posts) : IRedditRssCollector
    {
        public Task<IReadOnlyList<RawRedditPost>> CollectAsync(CancellationToken ct = default) => Task.FromResult(posts);
    }

    private sealed class FakePlacesService(IReadOnlyList<LocalBusinessCandidate> places) : ILocalPlacesService
    {
        public Task<IReadOnlyList<LocalBusinessCandidate>> SearchAsync(string niche, string location, CancellationToken ct = default) =>
            Task.FromResult(places);
    }

    private sealed class FakeAuditor(Func<string?, SiteAuditResult> fn) : ISiteAuditorService
    {
        public Task<SiteAuditResult> AuditAsync(string? websiteUri, CancellationToken ct = default) => Task.FromResult(fn(websiteUri));
    }

    private sealed class FakeAiService(Func<string, string, AiTriageResult> fn) : IAiTriageService
    {
        public int LocalCallCount { get; private set; }

        public Task<AiTriageResult> TriageRedditPostAsync(string title, string body, string? url, string? author, IReadOnlyList<string> matchedSignals, CancellationToken ct = default) =>
            Task.FromResult(fn(title, body));

        public Task<AiTriageResult> GenerateLocalPitchAsync(LocalBusinessCandidate business, string niche, SiteAuditResult audit, CancellationToken ct = default)
        {
            LocalCallCount++;
            return Task.FromResult(fn(business.DisplayName, audit.DiagnosticSummary));
        }

        public Task<string> RegeneratePitchAsync(Lead lead, CancellationToken ct = default) =>
            Task.FromResult("New sharper pitch");
    }

    private sealed class FakeNotifier : INotifierService
    {
        private long _nextMessageId = 100;
        public List<Lead> LeadAlerts { get; } = [];
        public List<Lead> FollowUpAlerts { get; } = [];

        public Task<long?> SendLeadAlertAsync(Lead lead, CancellationToken ct = default)
        {
            LeadAlerts.Add(lead);
            return Task.FromResult<long?>(_nextMessageId++);
        }

        public Task SendFollowUpAlertAsync(Lead lead, CancellationToken ct = default)
        {
            FollowUpAlerts.Add(lead);
            return Task.CompletedTask;
        }

        public Task SendTextMessageAsync(string text, int? topicId = null, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class InMemoryLeadRepository : ILeadRepository
    {
        private readonly Dictionary<Guid, Lead> _items = [];
        public int DbCallCount { get; private set; }

        public Task<bool> ExistsByExternalIdAsync(string externalId, CancellationToken ct = default)
        {
            DbCallCount++;
            return Task.FromResult(_items.Values.Any(l => l.ExternalId == externalId));
        }

        public Task<Guid?> InsertAsync(Lead lead, CancellationToken ct = default)
        {
            DbCallCount++;
            if (_items.Values.Any(l => l.ExternalId == lead.ExternalId))
                return Task.FromResult<Guid?>(null);

            if (lead.Id == Guid.Empty)
                lead.Id = Guid.NewGuid();
            _items[lead.Id] = lead;
            return Task.FromResult<Guid?>(lead.Id);
        }

        public Task<Lead?> GetByIdAsync(Guid id, CancellationToken ct = default)
        {
            DbCallCount++;
            return Task.FromResult(_items.GetValueOrDefault(id));
        }

        public Task UpdateTelegramMessageIdAsync(Guid id, long messageId, CancellationToken ct = default)
        {
            DbCallCount++;
            _items[id].TelegramMessageId = messageId;
            return Task.CompletedTask;
        }

        public Task MarkContactedAsync(Guid id, DateTimeOffset contactedAt, DateTimeOffset followUpDueAt, CancellationToken ct = default)
        {
            DbCallCount++;
            var lead = _items[id];
            lead.Status = LeadStatus.Contacted;
            lead.ContactedAt = contactedAt;
            lead.FollowUpDueAt = followUpDueAt;
            return Task.CompletedTask;
        }

        public Task UpdateStatusAsync(Guid id, LeadStatus status, CancellationToken ct = default)
        {
            DbCallCount++;
            _items[id].Status = status;
            return Task.CompletedTask;
        }

        public Task SnoozeFollowUpAsync(Guid id, DateTimeOffset newDueAt, CancellationToken ct = default)
        {
            DbCallCount++;
            _items[id].Status = LeadStatus.Contacted;
            _items[id].FollowUpDueAt = newDueAt;
            return Task.CompletedTask;
        }

        public Task UpdatePitchDraftAsync(Guid id, string pitchDraft, CancellationToken ct = default)
        {
            DbCallCount++;
            _items[id].PitchDraft = pitchDraft;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<Lead>> GetDueFollowUpsAsync(DateTimeOffset asOfUtc, CancellationToken ct = default)
        {
            DbCallCount++;
            IReadOnlyList<Lead> due = _items.Values
                .Where(l => l.Status == LeadStatus.Contacted && l.FollowUpDueAt.HasValue && l.FollowUpDueAt <= asOfUtc)
                .ToList();
            return Task.FromResult(due);
        }

        public Task<IReadOnlyList<string>> GetAllExternalIdsAsync(CancellationToken ct = default)
        {
            DbCallCount++;
            IReadOnlyList<string> ids = _items.Values.Select(l => l.ExternalId).ToList();
            return Task.FromResult(ids);
        }

        public Task<DateTimeOffset?> GetNextFollowUpDueAtAsync(CancellationToken ct = default)
        {
            DbCallCount++;
            var next = _items.Values
                .Where(l => l.Status == LeadStatus.Contacted && l.FollowUpDueAt.HasValue)
                .Select(l => l.FollowUpDueAt)
                .OrderBy(d => d)
                .FirstOrDefault();
            return Task.FromResult(next);
        }

        public Task<LeadStats> GetStatsAsync(DateTimeOffset sinceUtc, CancellationToken ct = default)
        {
            var found = _items.Values.Count(l => l.CreatedAt >= sinceUtc);
            var contacted = _items.Values.Count(l => l.Status is LeadStatus.Contacted or LeadStatus.FollowUpSent or LeadStatus.Won or LeadStatus.Lost);
            var pending = _items.Values.Count(l => l.Status == LeadStatus.Contacted && l.FollowUpDueAt.HasValue);
            var won = _items.Values.Count(l => l.Status == LeadStatus.Won);
            var lost = _items.Values.Count(l => l.Status == LeadStatus.Lost);
            return Task.FromResult(new LeadStats(found, contacted, pending, won, lost));
        }

        public Task<bool> CheckConnectivityAsync(CancellationToken ct = default) => Task.FromResult(true);
    }
}
