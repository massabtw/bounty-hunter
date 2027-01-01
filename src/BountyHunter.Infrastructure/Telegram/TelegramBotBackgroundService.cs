using System.Net;
using BountyHunter.Application.Interfaces;
using BountyHunter.Application.Options;
using BountyHunter.Application.UseCases;
using BountyHunter.Domain.Enums;
using BountyHunter.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace BountyHunter.Infrastructure.Telegram;

public sealed class TelegramBotBackgroundService(
    ITelegramBotClient? botClient,
    IServiceScopeFactory scopeFactory,
    ILeadStateCache stateCache,
    IOptions<BountyHunterOptions> options,
    ILogger<TelegramBotBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (botClient is null || string.IsNullOrWhiteSpace(options.Value.TelegramBotToken))
        {
            logger.LogWarning("TELEGRAM_BOT_TOKEN não configurado. Bot do Telegram ficará inativo.");
            return;
        }

        if (options.Value.TelegramAllowedChatId == 0)
        {
            logger.LogWarning("TELEGRAM_ALLOWED_CHAT_ID não configurado. Bot não aceitará comandos por segurança.");
            return;
        }

        var receiverOptions = new ReceiverOptions
        {
            AllowedUpdates = [UpdateType.Message, UpdateType.CallbackQuery],
            DropPendingUpdates = false
        };

        var me = await botClient.GetMe(stoppingToken);
        logger.LogInformation("Telegram Bot conectado como @{Username} (id={Id}) em modo Long Polling.", me.Username, me.Id);

        botClient.StartReceiving(
            updateHandler: HandleUpdateAsync,
            errorHandler: HandlePollingErrorAsync,
            receiverOptions: receiverOptions,
            cancellationToken: stoppingToken);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Telegram Bot encerrando.");
        }
    }

    private async Task HandleUpdateAsync(ITelegramBotClient bot, Update update, CancellationToken ct)
    {
        try
        {
            if (update.CallbackQuery is { } callback)
            {
                await HandleCallbackAsync(bot, callback, ct);
                return;
            }

            if (update.Message is { Text: { } text } message)
            {
                await HandleMessageAsync(bot, message, text.Trim(), ct);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Erro ao processar update {UpdateId} do Telegram.", update.Id);
        }
    }

    private async Task HandleMessageAsync(ITelegramBotClient bot, Message message, string text, CancellationToken ct)
    {
        if (!IsAuthorized(message.Chat.Id, message.From?.Id))
            return;

        var command = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
        var atIndex = command.IndexOf('@');
        if (atIndex > 0)
        {
            command = command[..atIndex];
        }

        switch (command.ToLowerInvariant())
        {
            case "/start":
            case "/help":
                await SendHelpAsync(bot, message, ct);
                break;

            case "/stats":
                await SendStatsAsync(bot, message, ct);
                break;

            case "/garimpar":
                await HandleGarimparAsync(bot, message, text, ct);
                break;
        }
    }

    private async Task SendHelpAsync(ITelegramBotClient bot, Message message, CancellationToken ct)
    {
        var opts = options.Value;
        var help = $"""
            🤖 <b>BountyHunter — Radar Comercial</b>

            <b>Comandos:</b>
            • <code>/garimpar &lt;nicho&gt; | &lt;bairro ou cidade&gt;</code>
              Ex: <code>/garimpar clinica odontologica | batel curitiba</code>
            • <code>/stats</code> — Funil rápido (últimos 7 dias)
            • <code>/help</code> — Exibe esta ajuda

            <b>Configuração ativa:</b>
            • Polling Reddit: a cada <b>{opts.RedditPollIntervalMinutes} min</b>
            • Corte Demanda Quente: score ≥ <b>{opts.MinAlertScore}</b>
            • Filtro Garimpo Local: nota ≥ <b>{opts.LocalMinRating:0.0}</b> e ≥ <b>{opts.LocalMinReviews}</b> avaliações
            • Modo: <i>Human-in-the-Loop (zero envio automático)</i>
            """;

        await bot.SendMessage(
            chatId: message.Chat.Id,
            text: help,
            parseMode: ParseMode.Html,
            messageThreadId: message.MessageThreadId,
            cancellationToken: ct);
    }

    private async Task SendStatsAsync(ITelegramBotClient bot, Message message, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ILeadRepository>();
        var stats = await repo.GetStatsAsync(DateTimeOffset.UtcNow.AddDays(-7), ct);

        var text = $"""
            📊 <b>Funil BountyHunter</b>

            • Encontrados (7d): <b>{stats.FoundLast7Days}</b>
            • Abordados (total): <b>{stats.Contacted}</b>
            • Follow-ups pendentes: <b>{stats.PendingFollowUps}</b>
            • 💰 Fechados: <b>{stats.Won}</b>
            • ❌ Perdidos: <b>{stats.Lost}</b>
            """;

        await bot.SendMessage(
            chatId: message.Chat.Id,
            text: text,
            parseMode: ParseMode.Html,
            messageThreadId: message.MessageThreadId,
            cancellationToken: ct);
    }

    private async Task HandleGarimparAsync(ITelegramBotClient bot, Message message, string fullText, CancellationToken ct)
    {
        var argsStart = fullText.IndexOf(' ');
        if (argsStart < 0)
        {
            await bot.SendMessage(
                chatId: message.Chat.Id,
                text: "Uso: <code>/garimpar &lt;nicho&gt; | &lt;bairro ou cidade&gt;</code>",
                parseMode: ParseMode.Html,
                messageThreadId: message.MessageThreadId,
                cancellationToken: ct);
            return;
        }

        var args = fullText[(argsStart + 1)..].Split('|', 2, StringSplitOptions.TrimEntries);
        if (args.Length != 2 || string.IsNullOrWhiteSpace(args[0]) || string.IsNullOrWhiteSpace(args[1]))
        {
            await bot.SendMessage(
                chatId: message.Chat.Id,
                text: "Formato inválido. Separe nicho e local com <code>|</code>.\nEx: <code>/garimpar clinica odontologica | batel curitiba</code>",
                parseMode: ParseMode.Html,
                messageThreadId: message.MessageThreadId,
                cancellationToken: ct);
            return;
        }

        var niche = args[0];
        var location = args[1];

        await bot.SendMessage(
            chatId: message.Chat.Id,
            text: $"🔍 Garimpando <b>{WebUtility.HtmlEncode(niche)}</b> em <b>{WebUtility.HtmlEncode(location)}</b>...",
            parseMode: ParseMode.Html,
            messageThreadId: message.MessageThreadId,
            cancellationToken: ct);

        using var scope = scopeFactory.CreateScope();
        var useCase = scope.ServiceProvider.GetRequiredService<HuntLocalBusinessesUseCase>();
        var summary = await useCase.ExecuteAsync(niche, location, ct);

        var reply = $"""
            ✅ <b>Garimpo finalizado:</b> {WebUtility.HtmlEncode(summary.Niche)} | {WebUtility.HtmlEncode(summary.Location)}

            • Encontrados no Google: <b>{summary.TotalFound}</b>
            • Abaixo da reputação mínima: <b>{summary.FilteredByReputation}</b>
            • Já conhecidos (duplicados): <b>{summary.SkippedDuplicate}</b>
            • Sites saudáveis descartados: <b>{summary.DiscardedHealthy}</b>
            • 🔥 <b>Leads enviados: {summary.LeadsApproved}</b>
            """;

        await bot.SendMessage(
            chatId: message.Chat.Id,
            text: reply,
            parseMode: ParseMode.Html,
            messageThreadId: message.MessageThreadId,
            cancellationToken: ct);
    }

    private async Task HandleCallbackAsync(ITelegramBotClient bot, CallbackQuery callback, CancellationToken ct)
    {
        var chatId = callback.Message?.Chat.Id ?? 0;
        if (!IsAuthorized(chatId, callback.From.Id))
            return;

        if (!TelegramCardFormatter.TryParseCallbackData(callback.Data, out var action, out var leadId))
        {
            await bot.AnswerCallbackQuery(callback.Id, "Ação inválida.", cancellationToken: ct);
            return;
        }

        using var scope = scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ILeadRepository>();

        var lead = await repo.GetByIdAsync(leadId, ct);
        if (lead is null)
        {
            await bot.AnswerCallbackQuery(callback.Id, "Lead não encontrado.", cancellationToken: ct);
            return;
        }

        var messageId = callback.Message!.MessageId;

        switch (action)
        {
            case TelegramCardFormatter.ActionContact:
                var now = DateTimeOffset.UtcNow;
                var dueAt = now.AddHours(48);
                await repo.MarkContactedAsync(lead.Id, now, dueAt, ct);
                stateCache.NotifyFollowUpScheduled(dueAt);
                await bot.AnswerCallbackQuery(callback.Id, "Follow-up agendado para 48h!", cancellationToken: ct);
                await bot.EditMessageText(
                    chatId: chatId,
                    messageId: messageId,
                    text: TelegramCardFormatter.FormatLeadCard(lead, "✅ Abordado — Follow-up em 48h"),
                    parseMode: ParseMode.Html,
                    linkPreviewOptions: new LinkPreviewOptions { IsDisabled = true },
                    replyMarkup: null,
                    cancellationToken: ct);
                break;

            case TelegramCardFormatter.ActionRegen:
                await bot.AnswerCallbackQuery(callback.Id, "Gerando novo pitch...", cancellationToken: ct);
                var regenUseCase = scope.ServiceProvider.GetRequiredService<RegeneratePitchUseCase>();
                var updated = await regenUseCase.ExecuteAsync(lead.Id, ct);
                if (updated is not null)
                {
                    await bot.EditMessageText(
                        chatId: chatId,
                        messageId: messageId,
                        text: TelegramCardFormatter.FormatLeadCard(updated, "🔄 Pitch atualizado"),
                        parseMode: ParseMode.Html,
                        linkPreviewOptions: new LinkPreviewOptions { IsDisabled = true },
                        replyMarkup: TelegramCardFormatter.BuildLeadKeyboard(updated.Id),
                        cancellationToken: ct);
                }
                break;

            case TelegramCardFormatter.ActionIgnore:
                await repo.UpdateStatusAsync(lead.Id, LeadStatus.Ignored, ct);
                await bot.AnswerCallbackQuery(callback.Id, "Lead ignorado.", cancellationToken: ct);
                await bot.EditMessageText(
                    chatId: chatId,
                    messageId: messageId,
                    text: TelegramCardFormatter.FormatLeadCard(lead, "🗑️ Ignorado"),
                    parseMode: ParseMode.Html,
                    linkPreviewOptions: new LinkPreviewOptions { IsDisabled = true },
                    replyMarkup: null,
                    cancellationToken: ct);
                break;

            case TelegramCardFormatter.ActionWon:
                await repo.UpdateStatusAsync(lead.Id, LeadStatus.Won, ct);
                stateCache.SetNextFollowUpDueAt(await repo.GetNextFollowUpDueAtAsync(ct));
                await bot.AnswerCallbackQuery(callback.Id, "Parabéns! Marcado como Fechado.", cancellationToken: ct);
                await bot.EditMessageText(
                    chatId: chatId,
                    messageId: messageId,
                    text: TelegramCardFormatter.FormatFollowUpCard(lead, "💰 Fechado!"),
                    parseMode: ParseMode.Html,
                    linkPreviewOptions: new LinkPreviewOptions { IsDisabled = true },
                    replyMarkup: null,
                    cancellationToken: ct);
                break;

            case TelegramCardFormatter.ActionSnooze:
                var newDueAt = DateTimeOffset.UtcNow.AddDays(3);
                await repo.SnoozeFollowUpAsync(lead.Id, newDueAt, ct);
                stateCache.NotifyFollowUpScheduled(newDueAt);
                await bot.AnswerCallbackQuery(callback.Id, "Lembrete reagendado para +3 dias.", cancellationToken: ct);
                await bot.EditMessageText(
                    chatId: chatId,
                    messageId: messageId,
                    text: TelegramCardFormatter.FormatFollowUpCard(lead, "⏳ Lembrete reagendado para +3 dias"),
                    parseMode: ParseMode.Html,
                    linkPreviewOptions: new LinkPreviewOptions { IsDisabled = true },
                    replyMarkup: null,
                    cancellationToken: ct);
                break;

            case TelegramCardFormatter.ActionLost:
                await repo.UpdateStatusAsync(lead.Id, LeadStatus.Lost, ct);
                stateCache.SetNextFollowUpDueAt(await repo.GetNextFollowUpDueAtAsync(ct));
                await bot.AnswerCallbackQuery(callback.Id, "Marcado como perdido.", cancellationToken: ct);
                await bot.EditMessageText(
                    chatId: chatId,
                    messageId: messageId,
                    text: TelegramCardFormatter.FormatFollowUpCard(lead, "❌ Perdido"),
                    parseMode: ParseMode.Html,
                    linkPreviewOptions: new LinkPreviewOptions { IsDisabled = true },
                    replyMarkup: null,
                    cancellationToken: ct);
                break;

            default:
                await bot.AnswerCallbackQuery(callback.Id, "Ação desconhecida.", cancellationToken: ct);
                break;
        }
    }

    private bool IsAuthorized(long chatId, long? userId)
    {
        var allowed = options.Value.TelegramAllowedChatId;
        if (allowed == 0)
            return false;

        return chatId == allowed || (chatId > 0 && userId == allowed);
    }

    private Task HandlePollingErrorAsync(ITelegramBotClient bot, Exception exception, HandleErrorSource source, CancellationToken ct)
    {
        logger.LogError(exception, "Erro no polling do Telegram (origem: {Source}).", source);
        return Task.CompletedTask;
    }
}
