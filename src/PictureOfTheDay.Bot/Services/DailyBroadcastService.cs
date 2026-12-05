using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Options;
using PictureOfTheDay.Core.Content;

namespace PictureOfTheDay.Bot.Services;

/// <summary>
/// Periodically checks whether the daily broadcast time has arrived and delivers
/// missing messages (photo, author quiz, title quiz) step-by-step to active subscribers.
/// </summary>
public sealed class DailyBroadcastService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IContentCatalog _catalog;
    private readonly IScheduleClock _scheduleClock;
    private readonly IArtworkDeliveryService _deliveryService;
    private readonly TimeProvider _timeProvider;
    private readonly ScheduleOptions _options;
    private readonly TimeOnly _targetTime;
    private readonly ILogger<DailyBroadcastService> _logger;
    private long _completedTicks;

    public long CompletedTicks => Interlocked.Read(ref _completedTicks);
    public event Action? TickCompleted;

    public DailyBroadcastService(
        IServiceScopeFactory scopeFactory,
        IContentCatalog catalog,
        IScheduleClock scheduleClock,
        IArtworkDeliveryService deliveryService,
        TimeProvider timeProvider,
        IOptions<ScheduleOptions> options,
        ILogger<DailyBroadcastService> logger)
    {
        _scopeFactory = scopeFactory;
        _catalog = catalog;
        _scheduleClock = scheduleClock;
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
            "DailyBroadcastService started. Target time: {TargetTime} ({TimeZone}), interval: {Interval}.",
            _targetTime,
            _options.TimeZoneId,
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
        finally
        {
            Interlocked.Increment(ref _completedTicks);
            TickCompleted?.Invoke();
        }
    }

    public async Task ProcessTickAsync(CancellationToken cancellationToken)
    {
        var (today, currentTime) = _scheduleClock.GetLocalNow();

        if (currentTime < _targetTime)
        {
            return;
        }

        var artwork = _catalog.GetByDate(today);
        if (artwork is null)
        {
            _logger.LogDebug("No artwork scheduled for {Date}.", today);
            return;
        }

        List<long> pendingChatIds;
        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // Active subscribers with either no SentHistory for today's artwork/date
            // or incomplete delivery (!IsPhotoSent || !IsAuthorQuizSent || !IsTitleQuizSent).
            pendingChatIds = await (
                from s in db.Subscribers
                where s.IsActive
                join h in db.SentHistory.Where(x => x.ArtworkId == artwork.Id && x.PublishDate == today)
                    on s.ChatId equals h.ChatId into historyGroup
                from h in historyGroup.DefaultIfEmpty()
                where h == null || !h.IsPhotoSent || !h.IsAuthorQuizSent || !h.IsTitleQuizSent
                select s.ChatId
            ).ToListAsync(cancellationToken);
        }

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
                    artwork,
                    today,
                    forceResend: false,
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
                _logger.LogError(
                    ex,
                    "Failed to deliver artwork '{ArtworkId}' to subscriber {ChatId}. Will retry on next tick.",
                    artwork.Id,
                    chatId);
            }
        }
    }
}
