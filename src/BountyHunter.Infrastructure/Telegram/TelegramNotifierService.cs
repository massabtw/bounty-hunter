using BountyHunter.Application.Options;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using BountyHunter.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace BountyHunter.Infrastructure.Telegram;

public sealed class TelegramNotifierService(
    ITelegramBotClient? botClient,
    IOptions<BountyHunterOptions> options,
    ILogger<TelegramNotifierService> logger) : INotifierService
{
    public async Task<long?> SendLeadAlertAsync(Lead lead, CancellationToken ct = default)
    {
        if (!CanSend())
            return null;

        var topicId = lead.Source == LeadSource.RedditRss
            ? options.Value.TelegramTopicHotId
            : options.Value.TelegramTopicLocalId;

        var text = TelegramCardFormatter.FormatLeadCard(lead);
        var keyboard = TelegramCardFormatter.BuildLeadKeyboard(lead.Id);

        var message = await botClient!.SendMessage(
            chatId: options.Value.TelegramAllowedChatId,
            text: text,
            parseMode: ParseMode.Html,
            messageThreadId: topicId,
            linkPreviewOptions: new LinkPreviewOptions { IsDisabled = true },
            replyMarkup: keyboard,
            cancellationToken: ct);

        return message.MessageId;
    }

    public async Task SendFollowUpAlertAsync(Lead lead, CancellationToken ct = default)
    {
        if (!CanSend())
            return;

        var topicId = lead.Source == LeadSource.RedditRss
            ? options.Value.TelegramTopicHotId
            : options.Value.TelegramTopicLocalId;

        var text = TelegramCardFormatter.FormatFollowUpCard(lead);
        var keyboard = TelegramCardFormatter.BuildFollowUpKeyboard(lead.Id);

        await botClient!.SendMessage(
            chatId: options.Value.TelegramAllowedChatId,
            text: text,
            parseMode: ParseMode.Html,
            messageThreadId: topicId,
            linkPreviewOptions: new LinkPreviewOptions { IsDisabled = true },
            replyMarkup: keyboard,
            cancellationToken: ct);
    }

    public async Task SendTextMessageAsync(string text, int? topicId = null, CancellationToken ct = default)
    {
        if (!CanSend())
            return;

        await botClient!.SendMessage(
            chatId: options.Value.TelegramAllowedChatId,
            text: text,
            parseMode: ParseMode.Html,
            messageThreadId: topicId,
            linkPreviewOptions: new LinkPreviewOptions { IsDisabled = true },
            cancellationToken: ct);
    }

    private bool CanSend()
    {
        if (botClient is null || options.Value.TelegramAllowedChatId == 0)
        {
            logger.LogWarning("Telegram não configurado (token ou TELEGRAM_ALLOWED_CHAT_ID ausente). Notificação ignorada.");
            return false;
        }

        return true;
    }
}
