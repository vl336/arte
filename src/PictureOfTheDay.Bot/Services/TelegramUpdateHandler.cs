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
    ArtworkDeliveryService deliveryService,
    TimeProvider timeProvider,
    ILogger<TelegramUpdateHandler> logger) : IUpdateHandler
{
    public async Task HandleUpdateAsync(
        ITelegramBotClient botClient,
        Update update,
        CancellationToken cancellationToken)
    {
        if (update.Message is not { } message)
        {
            return;
        }

        // ADR-001: Bot works in private messages.
        if (message.Chat.Type != ChatType.Private)
        {
            return;
        }

        var text = message.Text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var command = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]
            .Split('@')[0]
            .ToLowerInvariant();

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
            case "/help":
                await sender.SendTextAsync(
                    chatId,
                    "Бот «Картина дня» каждый день присылает картину и две короткие викторины: по автору и по названию.\n\n" +
                    "Команды:\n" +
                    "/start — подписаться на ежедневную рассылку\n" +
                    "/stop — отписаться от рассылки\n" +
                    "/status — проверить статус подписки\n" +
                    "/daily — получить сегодняшнюю картину прямо сейчас",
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

        await sender.SendTextAsync(
            chatId,
            "Вы подписаны на ежедневный выпуск «Картина дня»! Каждый день вас будут ждать картина и два вопроса-викторины: об авторе и названии.\n\nОтписаться можно командой /stop.",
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

        await sender.SendTextAsync(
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

        await sender.SendTextAsync(chatId, statusText, cancellationToken);
    }

    private async Task HandleDailyAsync(long chatId, CancellationToken cancellationToken)
    {
        var (today, _) = deliveryService.GetLocalNow();
        var artwork = catalog.GetByDate(today);
        if (artwork is null)
        {
            await sender.SendTextAsync(
                chatId,
                "На сегодня картина не запланирована.",
                cancellationToken);
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var history = await db.SentHistory
            .FirstOrDefaultAsync(
                x => x.ArtworkId == artwork.Id && x.ChatId == chatId && x.PublishDate == today,
                cancellationToken);

        try
        {
            await deliveryService.DeliverAsync(
                db,
                chatId,
                artwork,
                today,
                history,
                forceResend: true,
                cancellationToken);
        }
        catch (BotBlockedByUserException)
        {
            logger.LogWarning("User {ChatId} blocked the bot during /daily. Deactivating if subscribed.", chatId);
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
            logger.LogError(ex, "Failed to deliver artwork '{ArtworkId}' via /daily to {ChatId}.", artwork.Id, chatId);
            await sender.SendTextAsync(
                chatId,
                "Не удалось отправить сегодняшнюю картину. Попробуйте позже.",
                cancellationToken);
        }
    }
}
