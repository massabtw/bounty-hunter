using System.Text;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using BountyHunter.Infrastructure.Telegram;

namespace BountyHunter.Tests;

public sealed class TelegramCardFormatterTests
{
    [Fact]
    public void FormatLeadCard_EscapesHtmlContent()
    {
        var lead = new Lead
        {
            Id = Guid.NewGuid(),
            Source = LeadSource.RedditRss,
            Title = "[Hiring] <script>alert(1)</script> & API",
            SummaryPt = "Precisa de dev C# & SQL",
            PitchDraft = "Use <meta name=\"viewport\">",
            AiScore = 82,
            Url = "https://reddit.com/r/forhire/abc?a=1&b=2",
            ContactInfo = "u/buyer"
        };

        var html = TelegramCardFormatter.FormatLeadCard(lead);

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("C# &amp; SQL", html);
        Assert.Contains("&lt;meta name=&quot;viewport&quot;&gt;", html);
    }

    [Fact]
    public void FormatLeadCard_LocalLead_IncludesPrefilledWhatsAppUrlAndOpenSiteLink()
    {
        const string pitch = "Oi! Vi a Odonto Batel no Google (4.8⭐) & notei um detalhe no celular.\nPosso te mandar uma prévia?";
        var lead = new Lead
        {
            Id = Guid.NewGuid(),
            Source = LeadSource.GooglePlaces,
            Title = "Odonto Batel",
            SummaryPt = "Site ruim no celular.",
            PitchDraft = pitch,
            AiScore = 85,
            ContactInfo = "+5541999998888",
            Url = "https://www.google.com/maps?cid=12345",
            RawContent = """{"WebsiteUri":"https://odontobatel.com.br","Rating":4.8,"UserRatingCount":140}"""
        };

        var html = TelegramCardFormatter.FormatLeadCard(lead);
        var expectedWa = $"https://wa.me/5541999998888?text={Uri.EscapeDataString(pitch)}";

        Assert.Contains("🌐 <a href=\"https://odontobatel.com.br/\">Abrir Site</a>", html);
        Assert.Contains($"📲 <a href=\"{expectedWa}\">Abrir WhatsApp (+5541999998888)</a>", html);
        Assert.Contains("🗺️ <a href=\"https://www.google.com/maps?cid=12345\">Abrir no Google Maps</a>", html);
    }

    [Fact]
    public void FormatLeadCard_LocalLead_UpdatesWhatsAppUrlWhenPitchIsRegenerated()
    {
        var lead = new Lead
        {
            Id = Guid.NewGuid(),
            Source = LeadSource.GooglePlaces,
            Title = "Odonto Batel",
            PitchDraft = "Rascunho antigo",
            ContactInfo = "(41) 99999-8888",
            Url = "https://www.google.com/maps?cid=12345"
        };

        var firstHtml = TelegramCardFormatter.FormatLeadCard(lead);
        Assert.Contains(Uri.EscapeDataString("Rascunho antigo"), firstHtml);

        lead.PitchDraft = "Novo pitch mais curto e direto!";
        var updatedHtml = TelegramCardFormatter.FormatLeadCard(lead, "🔄 Pitch atualizado");

        Assert.DoesNotContain(Uri.EscapeDataString("Rascunho antigo"), updatedHtml);
        Assert.Contains(Uri.EscapeDataString("Novo pitch mais curto e direto!"), updatedHtml);
    }

    [Fact]
    public void FormatLeadCard_LocalLead_OmitsOpenSiteWhenWebsiteMissing()
    {
        var lead = new Lead
        {
            Id = Guid.NewGuid(),
            Source = LeadSource.GooglePlaces,
            Title = "Clínica Sem Site",
            PitchDraft = "Olá!",
            ContactInfo = "+5541999998888",
            Url = "https://www.google.com/maps?cid=999",
            RawContent = """{"WebsiteUri":null}"""
        };

        var html = TelegramCardFormatter.FormatLeadCard(lead);

        Assert.DoesNotContain("Abrir Site", html);
        Assert.Contains("Abrir WhatsApp", html);
    }

    [Fact]
    public void FormatFollowUpCard_LocalLead_PrefillsFollowUpDraftInWhatsAppUrl()
    {
        var lead = new Lead
        {
            Id = Guid.NewGuid(),
            Source = LeadSource.GooglePlaces,
            Title = "Odonto Batel",
            FollowUpDraft = "Oi, conseguiu dar uma olhada na prévia?",
            ContactInfo = "+5541999998888",
            Url = "https://www.google.com/maps?cid=12345"
        };

        var html = TelegramCardFormatter.FormatFollowUpCard(lead);
        var expectedWa = $"https://wa.me/5541999998888?text={Uri.EscapeDataString(lead.FollowUpDraft)}";

        Assert.Contains(expectedWa, html);
    }

    [Fact]
    public void CallbackData_StaysUnder64Bytes_AndRoundTrips()
    {
        var leadId = Guid.NewGuid();
        string[] actions =
        [
            TelegramCardFormatter.ActionContact,
            TelegramCardFormatter.ActionRegen,
            TelegramCardFormatter.ActionIgnore,
            TelegramCardFormatter.ActionWon,
            TelegramCardFormatter.ActionSnooze,
            TelegramCardFormatter.ActionLost
        ];

        foreach (var action in actions)
        {
            var data = TelegramCardFormatter.BuildCallbackData(action, leadId);
            Assert.True(Encoding.UTF8.GetByteCount(data) <= 64);

            var ok = TelegramCardFormatter.TryParseCallbackData(data, out var parsedAction, out var parsedId);
            Assert.True(ok);
            Assert.Equal(action, parsedAction);
            Assert.Equal(leadId, parsedId);
        }
    }
}
