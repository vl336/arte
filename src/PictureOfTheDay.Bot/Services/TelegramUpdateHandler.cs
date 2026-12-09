using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Core.Content;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Bot.Services;

public sealed class TelegramUpdateHandler(
    IServiceScopeFactory scopeFactory,
    ITelegramSender sender,
    IContentCatalog catalog,
    IArtworkDeliveryService deliveryService,
    IMessageLogService messageLogService,
    TimeProvider timeProvider,
    ILogger<TelegramUpdateHandler> logger) : IUpdateHandler
{
    private static readonly TimeSpan DailyCooldown = TimeSpan.FromSeconds(10);
    private readonly ConcurrentDictionary<long, DateTimeOffset> _lastDailyRequestAt = new();

    public async Task HandleUpdateAsync(
        ITelegramBotClient botClient,
        Update update,
        CancellationToken cancellationToken)
    {
        if (update.PollAnswer is { } pollAnswer)
        {
            await HandlePollAnswerAsync(pollAnswer, cancellationToken);
            return;
        }

        if (update.Message is not { } message)
        {
            return;
        }

        // ADR-001: Bot works in private messages.
        if (message.Chat.Type != ChatType.Private)
        {
            return;
        }

        await messageLogService.LogIncomingMessageAsync(update.Id, message, cancellationToken);

        var command = MessageLogService.ExtractCommand(message.Text);
        if (command is null)
        {
            return;
        }

        var chatId = message.Chat.Id;

        switch (command)
        {
            case "/start":
                await HandleStartAsync(chatId, cancellationToken);
                break;
            case "/stop":
                await HandleStopAsync(chatId, cancellationToken);
                break;
            case "/status":
                await HandleStatusAsync(chatId, cancellationToken);
                break;
            case "/daily":
                await HandleDailyAsync(chatId, cancellationToken);
                break;
            case "/stats":
                await HandleStatsAsync(chatId, cancellationToken);
                break;
            case "/help":
                await TrySendTextAsync(
                    chatId,
                    "Бот «Картина дня» каждый день присылает картину и две короткие викторины: по автору и по названию.\n\n" +
                    "Команды:\n" +
                    "/start — подписаться на ежедневную рассылку\n" +
                    "/stop — отписаться от рассылки\n" +
                    "/status — проверить статус подписки\n" +
                    "/daily — получить сегодняшнюю картину прямо сейчас\n" +
                    "/stats — посмотреть статистику ответов на опросы\n" +
                    "/help — показать список команд",
                    cancellationToken);
                break;
        }
    }

    public Task HandleErrorAsync(
        ITelegramBotClient botClient,
        Exception exception,
        HandleErrorSource source,
        CancellationToken cancellationToken)
    {
        logger.LogError(exception, "Telegram polling error from {Source}", source);
        return Task.CompletedTask;
    }

    private async Task HandleStartAsync(long chatId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var subscriber = await db.Subscribers
            .FirstOrDefaultAsync(s => s.ChatId == chatId, cancellationToken);

        var now = timeProvider.GetUtcNow();
        if (subscriber is null)
        {
            subscriber = new Subscriber
            {
                ChatId = chatId,
                SubscribedAt = now,
                IsActive = true
            };
            db.Subscribers.Add(subscriber);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("New subscriber {ChatId} added.", chatId);
        }
        else if (!subscriber.IsActive)
        {
            subscriber.IsActive = true;
            subscriber.SubscribedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Subscriber {ChatId} reactivated.", chatId);
        }

        await TrySendTextAsync(
            chatId,
            "Вы подписаны на ежедневный выпуск «Картина дня»! Каждый день вас будут ждать картина и два вопроса-викторины: об авторе и названии.\n\nЧтобы получить сегодняшнюю картину прямо сейчас, отправьте /daily.\nОтписаться можно командой /stop.",
            cancellationToken);
    }

    private async Task HandleStopAsync(long chatId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var subscriber = await db.Subscribers
            .FirstOrDefaultAsync(s => s.ChatId == chatId, cancellationToken);

        if (subscriber is not null && subscriber.IsActive)
        {
            subscriber.IsActive = false;
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Subscriber {ChatId} unsubscribed.", chatId);
        }

        await TrySendTextAsync(
            chatId,
            "Вы отписались от рассылки. Чтобы вернуться, отправьте /start.",
            cancellationToken);
    }

    private async Task HandleStatusAsync(long chatId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var isActive = await db.Subscribers
            .Where(s => s.ChatId == chatId)
            .Select(s => s.IsActive)
            .FirstOrDefaultAsync(cancellationToken);

        var statusText = isActive
            ? "Подписка активна. Чтобы отписаться, отправьте /stop."
            : "Вы не подписаны. Чтобы подписаться, отправьте /start.";

        await TrySendTextAsync(chatId, statusText, cancellationToken);
    }

    private async Task HandleStatsAsync(long chatId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var rows = await db.SentHistory
            .AsNoTracking()
            .Where(h => h.ChatId == chatId)
            .Select(h => new
            {
                h.AuthorSelectedOptionId,
                h.AuthorCorrectOptionId,
                h.TitleSelectedOptionId,
                h.TitleCorrectOptionId
            })
            .ToListAsync(cancellationToken);

        var answeredCount = 0;
        var correctCount = 0;

        foreach (var row in rows)
        {
            CountQuizAnswer(row.AuthorSelectedOptionId, row.AuthorCorrectOptionId, ref answeredCount, ref correctCount);
            CountQuizAnswer(row.TitleSelectedOptionId, row.TitleCorrectOptionId, ref answeredCount, ref correctCount);
        }

        string statsText;
        if (answeredCount == 0)
        {
            statsText = "Вы ещё не ответили ни на один опрос. Отправьте /daily, чтобы получить сегодняшнюю картину и пройти викторину.";
        }
        else
        {
            var accuracyPercent = (int)Math.Round(
                correctCount * 100.0 / answeredCount,
                MidpointRounding.AwayFromZero);

            statsText =
                "Ваша статистика по опросам:\n" +
                $"Ответов: {answeredCount}\n" +
                $"Правильных: {correctCount} ({accuracyPercent}%)";
        }

        await TrySendTextAsync(chatId, statsText, cancellationToken);
    }

    private static void CountQuizAnswer(int? selectedOptionId, int? correctOptionId, ref int answeredCount, ref int correctCount)
    {
        if (selectedOptionId is null || correctOptionId is null)
        {
            return;
        }

        answeredCount++;
        if (selectedOptionId == correctOptionId)
        {
            correctCount++;
        }
    }

    private async Task HandleDailyAsync(long chatId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (_lastDailyRequestAt.TryGetValue(chatId, out var lastRequest) && now - lastRequest < DailyCooldown)
        {
            await TrySendTextAsync(
                chatId,
                "Пожалуйста, подождите несколько секунд перед повторным запросом.",
                cancellationToken);
            return;
        }

        _lastDailyRequestAt[chatId] = now;

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var artwork = catalog.GetByDate(today);
        if (artwork is null)
        {
            await TrySendTextAsync(
                chatId,
                "На сегодня картина не запланирована.",
                cancellationToken);
            return;
        }

        try
        {
            await deliveryService.DeliverAsync(
                chatId,
                artwork,
                today,
                forceResend: true,
                cancellationToken);
        }
        catch (BotBlockedByUserException)
        {
            // Subscriber deactivation and logging are handled by ArtworkDeliveryService.
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to deliver artwork '{ArtworkId}' via /daily to {ChatId}.", artwork.Id, chatId);
            await TrySendTextAsync(
                chatId,
                "Не удалось отправить сегодняшнюю картину. Попробуйте позже.",
                cancellationToken);
        }
    }

    private async Task TrySendTextAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        try
        {
            await sender.SendTextAsync(chatId, text, cancellationToken);
        }
        catch (BotBlockedByUserException)
        {
            logger.LogWarning("User {ChatId} blocked the bot while sending text. Deactivating if subscribed.", chatId);
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var subscriber = await db.Subscribers
                .FirstOrDefaultAsync(s => s.ChatId == chatId, cancellationToken);
            if (subscriber is not null && subscriber.IsActive)
            {
                subscriber.IsActive = false;
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to send text response to {ChatId}.", chatId);
        }
    }

    private async Task HandlePollAnswerAsync(PollAnswer pollAnswer, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(pollAnswer.PollId) || pollAnswer.OptionIds is not { Length: > 0 })
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var selectedOptionId = pollAnswer.OptionIds[0];
        var now = timeProvider.GetUtcNow();

        var authorUpdated = await db.SentHistory
            .Where(h => h.AuthorPollId == pollAnswer.PollId && h.AuthorSelectedOptionId == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(h => h.AuthorSelectedOptionId, selectedOptionId)
                    .SetProperty(h => h.AuthorAnsweredAt, now)
                    .SetProperty(h => h.UpdatedAt, now),
                cancellationToken);

        if (authorUpdated == 0)
        {
            var titleUpdated = await db.SentHistory
                .Where(h => h.TitlePollId == pollAnswer.PollId && h.TitleSelectedOptionId == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(h => h.TitleSelectedOptionId, selectedOptionId)
                        .SetProperty(h => h.TitleAnsweredAt, now)
                        .SetProperty(h => h.UpdatedAt, now),
                    cancellationToken);

            if (titleUpdated == 0)
            {
                logger.LogDebug("PollAnswer for PollId {PollId} did not match an unanswered poll.", pollAnswer.PollId);
                return;
            }
        }

        await TrySendArtworkDescriptionIfCompletedAsync(db, pollAnswer.PollId, now, cancellationToken);
    }

    private async Task TrySendArtworkDescriptionIfCompletedAsync(
        AppDbContext db,
        string pollId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var completed = await db.SentHistory
            .AsNoTracking()
            .Where(h =>
                (h.AuthorPollId == pollId || h.TitlePollId == pollId) &&
                h.AuthorSelectedOptionId != null &&
                h.TitleSelectedOptionId != null &&
                !h.IsDescriptionSent)
            .OrderByDescending(h => h.PublishDate)
            .Select(h => new { h.ArtworkId, h.ChatId, h.PublishDate })
            .FirstOrDefaultAsync(cancellationToken);

        if (completed is null)
        {
            return;
        }

        var claimed = await db.SentHistory
            .Where(h =>
                h.ArtworkId == completed.ArtworkId &&
                h.ChatId == completed.ChatId &&
                h.PublishDate == completed.PublishDate &&
                h.AuthorSelectedOptionId != null &&
                h.TitleSelectedOptionId != null &&
                !h.IsDescriptionSent)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(h => h.IsDescriptionSent, true)
                    .SetProperty(h => h.UpdatedAt, now),
                cancellationToken);

        if (claimed == 0)
        {
            return;
        }

        var item = catalog.GetItemById(completed.ArtworkId);
        if (item is null)
        {
            logger.LogWarning(
                "Artwork {ArtworkId} not found in catalog when sending description to chat {ChatId}.",
                completed.ArtworkId,
                completed.ChatId);
            return;
        }

        var text = ArtworkDescriptionFormatter.Format(item);
        try
        {
            await sender.SendTextAsync(completed.ChatId, text, cancellationToken, ParseMode.Html);
        }
        catch (BotBlockedByUserException)
        {
            logger.LogInformation("Cannot send artwork description to chat {ChatId}: bot was blocked by user.", completed.ChatId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to send artwork description to {ChatId}; resetting IsDescriptionSent.", completed.ChatId);
            await db.SentHistory
                .Where(h =>
                    h.ArtworkId == completed.ArtworkId &&
                    h.ChatId == completed.ChatId &&
                    h.PublishDate == completed.PublishDate)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(h => h.IsDescriptionSent, false),
                    CancellationToken.None);
        }
    }
}
