using System.Collections.Concurrent;
using PictureOfTheDay.Core.Content;

namespace PictureOfTheDay.Bot.Services.Commands;

public sealed class DailyCommandHandler(
    IDailyArtworkSelector artworkSelector,
    IArtworkDeliveryService deliveryService,
    ITelegramSender sender,
    TimeProvider timeProvider,
    ILogger<DailyCommandHandler> logger) : IBotCommandHandler
{
    private static readonly TimeSpan DailyCooldown = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(1);
    private const int CleanupThreshold = 128;

    private readonly ConcurrentDictionary<long, DateTimeOffset> _lastDailyRequestAt = new();
    private long _lastCleanupUtcTicks = -1;

    public string Command => "/daily";

    public async Task HandleAsync(long chatId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (!TryAcquireCooldown(chatId, now))
        {
            await sender.TrySendTextAsync(
                chatId,
                "Пожалуйста, подождите несколько секунд перед повторным запросом.",
                logger,
                cancellationToken);
            return;
        }

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var plan = await artworkSelector.GetPlanForDateAsync(today, cancellationToken);
        if (plan is null)
        {
            await sender.TrySendTextAsync(
                chatId,
                "На сегодня картина не запланирована.",
                logger,
                cancellationToken);
            return;
        }

        try
        {
            await deliveryService.DeliverAsync(
                chatId,
                plan,
                forceResend: true,
                cancellationToken);
        }
        catch (BotBlockedByUserException)
        {
            // Subscriber deactivation and logging are handled by ActiveSubscriberTelegramSender.
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to deliver artwork '{ArtworkId}' via /daily to {ChatId}.", plan.Artwork.Id, chatId);
            await sender.TrySendTextAsync(
                chatId,
                "Не удалось отправить сегодняшнюю картину. Попробуйте позже.",
                logger,
                cancellationToken);
        }
    }

    private bool TryAcquireCooldown(long chatId, DateTimeOffset now)
    {
        while (true)
        {
            if (_lastDailyRequestAt.TryGetValue(chatId, out var lastRequest))
            {
                if (now - lastRequest < DailyCooldown)
                {
                    return false;
                }

                if (_lastDailyRequestAt.TryUpdate(chatId, now, lastRequest))
                {
                    CleanupExpiredEntries(now);
                    return true;
                }
            }
            else if (_lastDailyRequestAt.TryAdd(chatId, now))
            {
                CleanupExpiredEntries(now);
                return true;
            }
        }
    }

    private void CleanupExpiredEntries(DateTimeOffset now)
    {
        if (_lastDailyRequestAt.Count < CleanupThreshold)
        {
            return;
        }

        var lastTicks = Interlocked.Read(ref _lastCleanupUtcTicks);
        var nowTicks = now.UtcTicks;
        if (lastTicks >= 0 && nowTicks - lastTicks < CleanupInterval.Ticks)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _lastCleanupUtcTicks, nowTicks, lastTicks) != lastTicks)
        {
            return;
        }

        foreach (var (chatId, requestedAt) in _lastDailyRequestAt)
        {
            if (now - requestedAt >= DailyCooldown)
            {
                _lastDailyRequestAt.TryRemove(new KeyValuePair<long, DateTimeOffset>(chatId, requestedAt));
            }
        }
    }
}
