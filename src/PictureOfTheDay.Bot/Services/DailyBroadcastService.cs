using System.Globalization;
using Microsoft.Extensions.Options;
using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Bot.Options;
using PictureOfTheDay.Core.Content;

namespace PictureOfTheDay.Bot.Services;

/// <summary>
/// Periodically checks whether the daily broadcast time has arrived and delivers
/// missing messages (optional pre-message, photo, author quiz, title quiz) step-by-step to active subscribers.
/// </summary>
public sealed class DailyBroadcastService : BackgroundService
{
    private readonly ISubscriberStore _subscriberStore;
    private readonly IDailyArtworkSelector _artworkSelector;
    private readonly IArtworkDeliveryService _deliveryService;
    private readonly TimeProvider _timeProvider;
    private readonly ScheduleOptions _options;
    private readonly TimeOnly _targetTime;
    private readonly ILogger<DailyBroadcastService> _logger;

    public DailyBroadcastService(
        ISubscriberStore subscriberStore,
        IDailyArtworkSelector artworkSelector,
        IArtworkDeliveryService deliveryService,
        TimeProvider timeProvider,
        IOptions<ScheduleOptions> options,
        ILogger<DailyBroadcastService> logger)
    {
        _subscriberStore = subscriberStore;
        _artworkSelector = artworkSelector;
        _deliveryService = deliveryService;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;

        if (!TimeOnly.TryParseExact(_options.PublishTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _targetTime))
        {
            throw new InvalidOperationException(
                $"Invalid Schedule:PublishTime '{_options.PublishTime}'. Expected HH:mm.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "DailyBroadcastService started. Target time: {TargetTime} UTC, interval: {Interval}.",
            _targetTime,
            _options.CheckInterval);

        await ProcessTickSafeAsync(stoppingToken);

        using var timer = new PeriodicTimer(_options.CheckInterval, _timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await ProcessTickSafeAsync(stoppingToken);
        }
    }

    private async Task ProcessTickSafeAsync(CancellationToken stoppingToken)
    {
        try
        {
            await ProcessTickAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled error during broadcast tick.");
        }
    }

    public async Task ProcessTickAsync(CancellationToken cancellationToken)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(utcNow);
        var currentTime = TimeOnly.FromDateTime(utcNow);

        if (currentTime < _targetTime)
        {
            return;
        }

        var plan = await _artworkSelector.GetPlanForDateAsync(today, cancellationToken);
        if (plan is null)
        {
            _logger.LogDebug("No artwork scheduled for {Date}.", today);
            return;
        }

        var artwork = plan.Artwork;
        var requiresPreMessage = !string.IsNullOrWhiteSpace(plan.PreMessageText);
        var pendingChatIds = await _subscriberStore.GetPendingChatIdsAsync(
            artwork.Id,
            today,
            requiresPreMessage,
            cancellationToken);

        if (pendingChatIds.Count == 0)
        {
            return;
        }

        _logger.LogInformation(
            "Delivering artwork '{ArtworkId}' ({Date}) to {Count} pending subscriber(s).",
            artwork.Id,
            today,
            pendingChatIds.Count);

        foreach (var chatId in pendingChatIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await _deliveryService.DeliverAsync(
                    chatId,
                    plan,
                    forceResend: false,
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
                _logger.LogError(
                    ex,
                    "Failed to deliver artwork '{ArtworkId}' to subscriber {ChatId}. Will retry on next tick.",
                    artwork.Id,
                    chatId);
            }
        }
    }
}
