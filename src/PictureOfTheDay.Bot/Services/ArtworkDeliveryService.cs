using Microsoft.Extensions.Options;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Options;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Bot.Services;

/// <summary>
/// Delivers daily artwork messages (photo, author quiz, title quiz) and tracks delivery state in <see cref="SentHistory"/>.
/// </summary>
public sealed class ArtworkDeliveryService
{
    private readonly IContentCatalog _catalog;
    private readonly ITelegramSender _sender;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;

    public ArtworkDeliveryService(
        IContentCatalog catalog,
        ITelegramSender sender,
        TimeProvider timeProvider,
        IOptions<ScheduleOptions> options)
    {
        _catalog = catalog;
        _sender = sender;
        _timeProvider = timeProvider;
        _timeZone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZoneId);
    }

    public (DateOnly Today, TimeOnly CurrentTime) GetLocalNow()
    {
        var localNow = TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), _timeZone);
        return (DateOnly.FromDateTime(localNow.DateTime), TimeOnly.FromDateTime(localNow.DateTime));
    }

    public async Task DeliverAsync(
        AppDbContext db,
        long chatId,
        Artwork artwork,
        DateOnly publishDate,
        SentHistory? history,
        bool forceResend,
        CancellationToken cancellationToken)
    {
        if (history is null)
        {
            history = new SentHistory
            {
                ArtworkId = artwork.Id,
                ChatId = chatId,
                PublishDate = publishDate,
                UpdatedAt = _timeProvider.GetUtcNow()
            };
            db.SentHistory.Add(history);
        }

        var imagePath = _catalog.GetImagePath(artwork);

        if (forceResend || !history.IsPhotoSent)
        {
            await _sender.SendPhotoAsync(chatId, imagePath, cancellationToken);
            history.IsPhotoSent = true;
            history.UpdatedAt = _timeProvider.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }

        if (forceResend || !history.IsAuthorQuizSent)
        {
            await _sender.SendQuizPollAsync(chatId, artwork.AuthorQuiz, cancellationToken);
            history.IsAuthorQuizSent = true;
            history.UpdatedAt = _timeProvider.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }

        if (forceResend || !history.IsTitleQuizSent)
        {
            await _sender.SendQuizPollAsync(chatId, artwork.TitleQuiz, cancellationToken);
            history.IsTitleQuizSent = true;
            history.UpdatedAt = _timeProvider.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
