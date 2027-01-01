using System.Text.Json;
using BountyHunter.Application.DTOs;
using BountyHunter.Application.Interfaces;
using BountyHunter.Application.Options;
using BountyHunter.Application.Services;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using BountyHunter.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BountyHunter.Application.UseCases;

public sealed class HuntLocalBusinessesUseCase(
    ILocalPlacesService placesService,
    ISiteAuditorService siteAuditor,
    ILeadStateCache stateCache,
    ILeadRepository leadRepository,
    IAiTriageService aiTriageService,
    INotifierService notifierService,
    IOptions<BountyHunterOptions> options,
    ILogger<HuntLocalBusinessesUseCase> logger)
{
    public async Task<HuntSummary> ExecuteAsync(string niche, string location, CancellationToken ct = default)
    {
        var opts = options.Value;
        var businesses = await placesService.SearchAsync(niche, location, ct);

        var filteredByReputation = 0;
        var skippedDuplicate = 0;
        var discardedHealthy = 0;
        var leadsApproved = 0;

        foreach (var place in businesses)
        {
            ct.ThrowIfCancellationRequested();

            if (place.Rating < opts.LocalMinRating || place.UserRatingCount < opts.LocalMinReviews)
            {
                filteredByReputation++;
                continue;
            }

            if (stateCache.ContainsExternalId(place.PlaceId))
            {
                skippedDuplicate++;
                continue;
            }

            try
            {
                var audit = await siteAuditor.AuditAsync(place.WebsiteUri, ct);
                if (audit.IsHealthy)
                {
                    discardedHealthy++;
                    continue;
                }

                var triage = await aiTriageService.GenerateLocalPitchAsync(place, niche, audit, ct);
                var phone = PhoneNumberNormalizer.NormalizeBrazil(place.NationalPhoneNumber);

                var rawSnapshot = JsonSerializer.Serialize(new
                {
                    niche,
                    location,
                    place.DisplayName,
                    place.FormattedAddress,
                    place.Rating,
                    place.UserRatingCount,
                    place.WebsiteUri,
                    WhatsApp = phone.WhatsAppUrl,
                    Audit = new
                    {
                        PrimaryIssue = audit.PrimaryIssue.ToString(),
                        Issues = audit.Issues.Select(i => i.ToString()).ToArray(),
                        audit.BaseScore,
                        audit.HttpStatusCode,
                        audit.MobilePerformanceScore,
                        audit.DiagnosticSummary
                    }
                });

                var lead = new Lead
                {
                    ExternalId = place.PlaceId,
                    Source = LeadSource.GooglePlaces,
                    Status = LeadStatus.New,
                    Title = place.DisplayName.Length > 300 ? place.DisplayName[..300] : place.DisplayName,
                    Url = place.GoogleMapsUri ?? place.WebsiteUri,
                    ContactInfo = phone.E164 ?? place.NationalPhoneNumber,
                    RawContent = rawSnapshot,
                    AiScore = triage.AiScore,
                    SummaryPt = string.IsNullOrWhiteSpace(triage.SummaryPt) ? audit.DiagnosticSummary : triage.SummaryPt,
                    PitchDraft = triage.PitchDraft,
                    FollowUpDraft = triage.FollowUpDraft,
                    CreatedAt = DateTimeOffset.UtcNow
                };

                var insertedId = await leadRepository.InsertAsync(lead, ct);
                stateCache.AddExternalId(place.PlaceId);
                if (!insertedId.HasValue)
                {
                    skippedDuplicate++;
                    continue;
                }

                var messageId = await notifierService.SendLeadAlertAsync(lead, ct);
                if (messageId.HasValue)
                {
                    await leadRepository.UpdateTelegramMessageIdAsync(lead.Id, messageId.Value, ct);
                }

                leadsApproved++;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Erro ao auditar/prospectar empresa local {PlaceId} ({Name}).", place.PlaceId, place.DisplayName);
            }
        }

        logger.LogInformation(
            "Garimpo concluído ({Niche} | {Location}): encontrados={Total}, baixaReputacao={LowRep}, duplicados={Dup}, saudaveis={Healthy}, aprovados={Approved}.",
            niche, location, businesses.Count, filteredByReputation, skippedDuplicate, discardedHealthy, leadsApproved);

        return new HuntSummary(
            niche,
            location,
            businesses.Count,
            filteredByReputation,
            skippedDuplicate,
            discardedHealthy,
            leadsApproved);
    }
}
