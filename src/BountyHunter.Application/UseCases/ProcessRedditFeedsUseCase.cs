using BountyHunter.Application.Interfaces;
using BountyHunter.Application.Options;
using BountyHunter.Application.Services;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using BountyHunter.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BountyHunter.Application.UseCases;

public sealed class ProcessRedditFeedsUseCase(
    IRedditRssCollector collector,
    RedditPostFilter filter,
    ILeadStateCache stateCache,
    ILeadRepository leadRepository,
    IAiTriageService aiTriageService,
    INotifierService notifierService,
    IOptions<BountyHunterOptions> options,
    ILogger<ProcessRedditFeedsUseCase> logger)
{
    public sealed record ProcessSummary(int Collected, int Duplicates, int FilteredOut, int Triaged, int Alerted);

    public async Task<ProcessSummary> ExecuteAsync(CancellationToken ct = default)
    {
        var opts = options.Value;
        var utcNow = DateTimeOffset.UtcNow;

        var posts = await collector.CollectAsync(ct);
        var duplicates = 0;
        var filteredOut = 0;
        var candidates = new List<(DTOs.RawRedditPost Post, RedditPostFilter.FilterResult Filter)>();

        foreach (var post in posts)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(post.ExternalId))
            {
                filteredOut++;
                continue;
            }

            if (stateCache.ContainsExternalId(post.ExternalId))
            {
                duplicates++;
                continue;
            }

            var eval = filter.Evaluate(post, utcNow);
            if (!eval.Accepted)
            {
                filteredOut++;
                continue;
            }

            candidates.Add((post, eval));
        }

        // Proteção de sleep do Neon: se nenhum post novo passou nos pré-filtros, zero conexões abertas no banco.
        if (candidates.Count == 0)
        {
            logger.LogDebug(
                "Ciclo Reddit sem leads novos (coletados={Collected}, duplicados={Duplicates}, filtrados={Filtered}). Banco mantido em repouso.",
                posts.Count, duplicates, filteredOut);
            return new ProcessSummary(posts.Count, duplicates, filteredOut, 0, 0);
        }

        // Prioriza posts com mais sinais técnicos e mais recentes
        var ordered = candidates
            .OrderByDescending(c => c.Filter.PriorityScore)
            .ThenByDescending(c => c.Post.PublishedAt)
            .ToList();

        var triaged = 0;
        var alerted = 0;

        foreach (var (post, eval) in ordered)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var triage = await aiTriageService.TriageRedditPostAsync(
                    post.Title,
                    post.Content,
                    post.Url,
                    post.Author,
                    eval.MatchedSignals,
                    ct);
                triaged++;

                var shouldAlert = triage.AiScore >= opts.MinAlertScore && !triage.IsScamOrLowball;

                var lead = new Lead
                {
                    ExternalId = post.ExternalId,
                    Source = LeadSource.RedditRss,
                    Status = shouldAlert ? LeadStatus.New : LeadStatus.Ignored,
                    Title = post.Title.Length > 300 ? post.Title[..300] : post.Title,
                    Url = post.Url,
                    ContactInfo = post.Author,
                    RawContent = post.Content,
                    AiScore = triage.AiScore,
                    SummaryPt = triage.SummaryPt,
                    PitchDraft = triage.PitchDraft,
                    FollowUpDraft = triage.FollowUpDraft,
                    CreatedAt = utcNow
                };

                var insertedId = await leadRepository.InsertAsync(lead, ct);
                stateCache.AddExternalId(post.ExternalId);

                if (!insertedId.HasValue)
                {
                    duplicates++;
                    continue;
                }

                if (shouldAlert)
                {
                    var messageId = await notifierService.SendLeadAlertAsync(lead, ct);
                    if (messageId.HasValue)
                    {
                        await leadRepository.UpdateTelegramMessageIdAsync(lead.Id, messageId.Value, ct);
                    }

                    alerted++;
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Erro ao processar post Reddit {ExternalId} ({Title}).", post.ExternalId, post.Title);
            }
        }

        logger.LogInformation(
            "Ciclo Reddit concluído: coletados={Collected}, duplicados={Duplicates}, filtrados={Filtered}, triados={Triaged}, alertados={Alerted}.",
            posts.Count, duplicates, filteredOut, triaged, alerted);

        return new ProcessSummary(posts.Count, duplicates, filteredOut, triaged, alerted);
    }
}
