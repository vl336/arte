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
    private readonly ITelegramSender _sender;
    private readonly TimeProvider _timeProvider;
    private readonly ScheduleOptions _options;
    private readonly TimeOnly _targetTime;
    private readonly TimeZoneInfo _timeZone;
    private readonly ILogger<DailyBroadcastService> _logger;

    public DailyBroadcastService(
        IServiceScopeFactory scopeFactory,
        IContentCatalog catalog,
        ITelegramSender sender,
        TimeProvider timeProvider,
        IOptions<ScheduleOptions> options,
        ILogger<DailyBroadcastService> logger)
    {
        _scopeFactory = scopeFactory;
        _catalog = catalog;
        _sender = sender;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;

        if (!TimeOnly.TryParseExact(_options.PublishTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _targetTime))
        {
            throw new InvalidOperationException(
                $"Invalid Schedule:PublishTime '{_options.PublishTime}'. Expected HH:mm.");
        }

        _timeZone = TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZoneId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "DailyBroadcastService started. Target time: {TargetTime} ({TimeZone}), interval: {Interval}.",
            _targetTime,
            _timeZone.Id,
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
        var localNow = TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), _timeZone);
        var today = DateOnly.FromDateTime(localNow.DateTime);
        var currentTime = TimeOnly.FromDateTime(localNow.DateTime);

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

        var imagePath = _catalog.GetImagePath(artwork);

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Active subscribers with either no SentHistory for today's artwork/date
        // or incomplete delivery (!IsPhotoSent || !IsAuthorQuizSent || !IsTitleQuizSent).
        var pendingSubscribers = await (
            from s in db.Subscribers
            where s.IsActive
            join h in db.SentHistory.Where(x => x.ArtworkId == artwork.Id && x.PublishDate == today)
                on s.ChatId equals h.ChatId into historyGroup
            from h in historyGroup.DefaultIfEmpty()
            where h == null || !h.IsPhotoSent || !h.IsAuthorQuizSent || !h.IsTitleQuizSent
            select new { Subscriber = s, History = h }
        ).ToListAsync(cancellationToken);

        if (pendingSubscribers.Count == 0)
        {
            return;
        }

        _logger.LogInformation(
            "Delivering artwork '{ArtworkId}' ({Date}) to {Count} pending subscriber(s).",
            artwork.Id,
            today,
            pendingSubscribers.Count);

        foreach (var item in pendingSubscribers)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var history = item.History;
            if (history is null)
            {
                history = new SentHistory
                {
                    ArtworkId = artwork.Id,
                    ChatId = item.Subscriber.ChatId,
                    PublishDate = today,
                    UpdatedAt = _timeProvider.GetUtcNow()
                };
                db.SentHistory.Add(history);
            }

            try
            {
                if (!history.IsPhotoSent)
                {
                    await _sender.SendPhotoAsync(item.Subscriber.ChatId, imagePath, cancellationToken);
                    history.IsPhotoSent = true;
                    history.UpdatedAt = _timeProvider.GetUtcNow();
                    await db.SaveChangesAsync(cancellationToken);
                }

                if (!history.IsAuthorQuizSent)
                {
                    await _sender.SendQuizPollAsync(item.Subscriber.ChatId, artwork.AuthorQuiz, cancellationToken);
                    history.IsAuthorQuizSent = true;
                    history.UpdatedAt = _timeProvider.GetUtcNow();
                    await db.SaveChangesAsync(cancellationToken);
                }

                if (!history.IsTitleQuizSent)
                {
                    await _sender.SendQuizPollAsync(item.Subscriber.ChatId, artwork.TitleQuiz, cancellationToken);
                    history.IsTitleQuizSent = true;
                    history.UpdatedAt = _timeProvider.GetUtcNow();
                    await db.SaveChangesAsync(cancellationToken);
                }
            }
            catch (BotBlockedByUserException)
            {
                _logger.LogWarning("Subscriber {ChatId} blocked the bot. Marking inactive.", item.Subscriber.ChatId);
                item.Subscriber.IsActive = false;
                await db.SaveChangesAsync(cancellationToken);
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
                    item.Subscriber.ChatId);
            }
        }
    }
}
