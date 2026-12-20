using System.Collections.Concurrent;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Bot.Services;

public interface IArtworkDeliveryService
{
    Task DeliverAsync(
        long chatId,
        DailyArtworkPlan plan,
        bool forceResend,
        CancellationToken cancellationToken);
}

/// <summary>
/// Delivers daily artwork messages (optional pre-message, photo, author quiz, title quiz)
/// with per-chat serialization and step-by-step <see cref="SentHistory"/> persistence.
/// </summary>
public sealed class ArtworkDeliveryService(
    ISentHistoryStore sentHistoryStore,
    IContentCatalog catalog,
    ITelegramSender sender,
    TimeProvider timeProvider) : IArtworkDeliveryService
{
    private readonly ConcurrentDictionary<long, SemaphoreSlim> _chatLocks = new();

    public async Task DeliverAsync(
        long chatId,
        DailyArtworkPlan plan,
        bool forceResend,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var chatLock = _chatLocks.GetOrAdd(chatId, static _ => new SemaphoreSlim(1, 1));
        await chatLock.WaitAsync(cancellationToken);
        try
        {
            var artwork = plan.Artwork;
            var publishDate = plan.Date;
            var key = new SentHistoryKey(artwork.Id, chatId, publishDate);
            var state = await sentHistoryStore.GetDeliveryStateAsync(key, cancellationToken);

            var imagePath = catalog.GetImagePath(artwork);

            if (!string.IsNullOrWhiteSpace(plan.PreMessageText) && (forceResend || !state.IsPreMessageSent))
            {
                await sender.SendTextAsync(chatId, plan.PreMessageText, cancellationToken, ParseMode.Html);
                await sentHistoryStore.MarkPreMessageSentAsync(key, timeProvider.GetUtcNow(), cancellationToken);
            }

            if (forceResend || !state.IsPhotoSent)
            {
                await sender.SendPhotoAsync(chatId, imagePath, cancellationToken);
                await sentHistoryStore.MarkPhotoSentAsync(key, timeProvider.GetUtcNow(), cancellationToken);
            }

            if (forceResend && state.HasAnswersOrDescription)
            {
                await sentHistoryStore.ResetQuizStateAsync(key, timeProvider.GetUtcNow(), cancellationToken);
            }

            if (forceResend || !state.IsAuthorQuizSent)
            {
                var pollId = await sender.SendQuizPollAsync(chatId, artwork.AuthorQuiz, cancellationToken);
                await sentHistoryStore.MarkAuthorQuizSentAsync(
                    key,
                    pollId,
                    artwork.AuthorQuiz.CorrectOptionId,
                    timeProvider.GetUtcNow(),
                    cancellationToken);
            }

            if (forceResend || !state.IsTitleQuizSent)
            {
                var pollId = await sender.SendQuizPollAsync(chatId, artwork.TitleQuiz, cancellationToken);
                await sentHistoryStore.MarkTitleQuizSentAsync(
                    key,
                    pollId,
                    artwork.TitleQuiz.CorrectOptionId,
                    timeProvider.GetUtcNow(),
                    cancellationToken);
            }
        }
        finally
        {
            chatLock.Release();
        }
    }
}
