using System.Net;
using System.Text;
using System.Text.Json;
using BountyHunter.Application.Services;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace BountyHunter.Infrastructure.Telegram;

public static class TelegramCardFormatter
{
    public const string ActionContact = "contact";
    public const string ActionRegen = "regen";
    public const string ActionIgnore = "ignore";
    public const string ActionWon = "won";
    public const string ActionSnooze = "snooze";
    public const string ActionLost = "lost";

    public static string FormatLeadCard(Lead lead, string? statusBadge = null)
    {
        var sb = new StringBuilder();
        var header = lead.Source == LeadSource.RedditRss
            ? "🔥 <b>Demanda Quente (Reddit)</b>"
            : "📍 <b>Garimpo Local</b>";

        sb.AppendLine($"{header}  |  <b>Score: {lead.AiScore}/100</b>");
        sb.AppendLine($"<b>{Encode(lead.Title)}</b>");

        if (!string.IsNullOrWhiteSpace(statusBadge))
        {
            sb.AppendLine($"<i>{Encode(statusBadge)}</i>");
        }

        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(lead.SummaryPt))
        {
            sb.AppendLine($"<b>Resumo:</b> {Encode(lead.SummaryPt)}");
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(lead.PitchDraft))
        {
            sb.AppendLine("<b>Rascunho de abordagem:</b>");
            sb.AppendLine($"<pre>{Encode(lead.PitchDraft)}</pre>");
            sb.AppendLine();
        }

        AppendLinks(sb, lead, lead.PitchDraft);
        return sb.ToString().TrimEnd();
    }

    public static string FormatFollowUpCard(Lead lead, string? statusBadge = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("⏰ <b>Follow-up 48h Pendente</b>");
        sb.AppendLine($"<b>{Encode(lead.Title)}</b>");

        if (!string.IsNullOrWhiteSpace(statusBadge))
        {
            sb.AppendLine($"<i>{Encode(statusBadge)}</i>");
        }

        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(lead.FollowUpDraft))
        {
            sb.AppendLine("<b>Mensagem de retomada:</b>");
            sb.AppendLine($"<pre>{Encode(lead.FollowUpDraft)}</pre>");
            sb.AppendLine();
        }

        AppendLinks(sb, lead, lead.FollowUpDraft);
        return sb.ToString().TrimEnd();
    }

    public static InlineKeyboardMarkup BuildLeadKeyboard(Guid leadId) => new(
    [
        [
            InlineKeyboardButton.WithCallbackData("✅ Abordado", BuildCallbackData(ActionContact, leadId)),
            InlineKeyboardButton.WithCallbackData("🔄 Novo Pitch", BuildCallbackData(ActionRegen, leadId))
        ],
        [
            InlineKeyboardButton.WithCallbackData("🗑️ Ignorar", BuildCallbackData(ActionIgnore, leadId))
        ]
    ]);

    public static InlineKeyboardMarkup BuildFollowUpKeyboard(Guid leadId) => new(
    [
        [
            InlineKeyboardButton.WithCallbackData("💰 Fechado", BuildCallbackData(ActionWon, leadId)),
            InlineKeyboardButton.WithCallbackData("⏳ Lembrar em +3 dias", BuildCallbackData(ActionSnooze, leadId))
        ],
        [
            InlineKeyboardButton.WithCallbackData("❌ Perdido", BuildCallbackData(ActionLost, leadId))
        ]
    ]);

    public static string BuildCallbackData(string action, Guid leadId) => $"act:{action}:{leadId:N}";

    public static bool TryParseCallbackData(string? data, out string action, out Guid leadId)
    {
        action = string.Empty;
        leadId = Guid.Empty;

        if (string.IsNullOrWhiteSpace(data))
            return false;

        var parts = data.Split(':');
        if (parts.Length != 3 || !parts[0].Equals("act", StringComparison.Ordinal))
            return false;

        if (!Guid.TryParseExact(parts[2], "N", out leadId))
            return false;

        action = parts[1];
        return !string.IsNullOrWhiteSpace(action);
    }

    public static string BuildWhatsAppUrl(string baseWhatsAppUrl, string? messageText)
    {
        if (string.IsNullOrWhiteSpace(messageText))
            return baseWhatsAppUrl;

        return $"{baseWhatsAppUrl}?text={Uri.EscapeDataString(messageText.Trim())}";
    }

    public static string? ExtractWebsiteUrl(Lead lead)
    {
        if (string.IsNullOrWhiteSpace(lead.RawContent))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(lead.RawContent);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            string? rawWebsite = null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name.Equals("WebsiteUri", StringComparison.OrdinalIgnoreCase) &&
                    prop.Value.ValueKind == JsonValueKind.String)
                {
                    rawWebsite = prop.Value.GetString()?.Trim();
                    break;
                }
            }

            if (string.IsNullOrWhiteSpace(rawWebsite))
                return null;

            if (!rawWebsite.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !rawWebsite.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                rawWebsite = "http://" + rawWebsite;
            }

            if (Uri.TryCreate(rawWebsite, UriKind.Absolute, out var uri) &&
                (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                 uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
            {
                return uri.ToString();
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void AppendLinks(StringBuilder sb, Lead lead, string? prefillText)
    {
        if (lead.Source == LeadSource.GooglePlaces)
        {
            var websiteUrl = ExtractWebsiteUrl(lead);
            if (!string.IsNullOrWhiteSpace(websiteUrl))
            {
                sb.AppendLine($"🌐 <a href=\"{EncodeAttr(websiteUrl)}\">Abrir Site</a>");
            }

            var phone = PhoneNumberNormalizer.NormalizeBrazil(lead.ContactInfo);
            if (!string.IsNullOrWhiteSpace(phone.WhatsAppUrl))
            {
                var waLink = BuildWhatsAppUrl(phone.WhatsAppUrl, prefillText);
                sb.AppendLine($"📲 <a href=\"{EncodeAttr(waLink)}\">Abrir WhatsApp ({Encode(phone.E164 ?? lead.ContactInfo ?? "")})</a>");
            }

            if (!string.IsNullOrWhiteSpace(lead.Url) &&
                !string.Equals(lead.Url, websiteUrl, StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine($"🗺️ <a href=\"{EncodeAttr(lead.Url)}\">Abrir no Google Maps</a>");
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(lead.ContactInfo))
            {
                sb.AppendLine($"👤 Autor: {Encode(lead.ContactInfo)}");
            }
            if (!string.IsNullOrWhiteSpace(lead.Url))
            {
                sb.AppendLine($"🔗 <a href=\"{EncodeAttr(lead.Url)}\">Abrir Post no Reddit</a>");
            }
        }
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
    private static string EncodeAttr(string value) => WebUtility.HtmlEncode(value);
}
