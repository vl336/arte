using System.Collections.Concurrent;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Bot.Services;

public interface IArtworkDeliveryService
{
    Task DeliverAsync(
        long chatId,
        Artwork artwork,
        DateOnly publishDate,
        bool forceResend,
        CancellationToken cancellationToken);
}

/// <summary>
/// Delivers daily artwork messages (photo, author quiz, title quiz) with per-chat serialization
/// and step-by-step <see cref="SentHistory"/> persistence.
/// </summary>
public sealed class ArtworkDeliveryService(
    ISentHistoryStore sentHistoryStore,
    ISubscriberStore subscriberStore,
    IContentCatalog catalog,
    ITelegramSender sender,
    TimeProvider timeProvider,
    ILogger<ArtworkDeliveryService> logger) : IArtworkDeliveryService
{
    private readonly ConcurrentDictionary<long, SemaphoreSlim> _chatLocks = new();

    public async Task DeliverAsync(
        long chatId,
        Artwork artwork,
        DateOnly publishDate,
        bool forceResend,
        CancellationToken cancellationToken)
    {
        var chatLock = _chatLocks.GetOrAdd(chatId, static _ => new SemaphoreSlim(1, 1));
        await chatLock.WaitAsync(cancellationToken);
        try
        {
            var history = await sentHistoryStore.GetOrCreateAsync(
                artwork.Id,
                chatId,
                publishDate,
                timeProvider.GetUtcNow(),
                cancellationToken);

            var imagePath = catalog.GetImagePath(artwork);

            try
            {
                if (forceResend || !history.IsPhotoSent)
                {
                    await sender.SendPhotoAsync(chatId, imagePath, cancellationToken);
                    history.IsPhotoSent = true;
                    history.UpdatedAt = timeProvider.GetUtcNow();
                    await sentHistoryStore.SaveAsync(history, cancellationToken);
                }

                if (forceResend && (history.AuthorSelectedOptionId is not null || history.TitleSelectedOptionId is not null || history.IsDescriptionSent))
                {
                    history.AuthorSelectedOptionId = null;
                    history.AuthorAnsweredAt = null;
                    history.TitleSelectedOptionId = null;
                    history.TitleAnsweredAt = null;
                    history.IsDescriptionSent = false;
                    history.UpdatedAt = timeProvider.GetUtcNow();
                    await sentHistoryStore.SaveAsync(history, cancellationToken);
                }

                if (forceResend || !history.IsAuthorQuizSent)
                {
                    var pollId = await sender.SendQuizPollAsync(chatId, artwork.AuthorQuiz, cancellationToken);
                    history.IsAuthorQuizSent = true;
                    history.AuthorPollId = pollId;
                    history.AuthorCorrectOptionId = artwork.AuthorQuiz.CorrectOptionId;
                    history.AuthorSelectedOptionId = null;
                    history.AuthorAnsweredAt = null;
                    history.IsDescriptionSent = false;
                    history.UpdatedAt = timeProvider.GetUtcNow();
                    await sentHistoryStore.SaveAsync(history, cancellationToken);
                }

                if (forceResend || !history.IsTitleQuizSent)
                {
                    var pollId = await sender.SendQuizPollAsync(chatId, artwork.TitleQuiz, cancellationToken);
                    history.IsTitleQuizSent = true;
                    history.TitlePollId = pollId;
                    history.TitleCorrectOptionId = artwork.TitleQuiz.CorrectOptionId;
                    history.TitleSelectedOptionId = null;
                    history.TitleAnsweredAt = null;
                    history.IsDescriptionSent = false;
                    history.UpdatedAt = timeProvider.GetUtcNow();
                    await sentHistoryStore.SaveAsync(history, cancellationToken);
                }
            }
            catch (BotBlockedByUserException)
            {
                logger.LogWarning("User {ChatId} blocked the bot. Deactivating if subscribed.", chatId);
                await subscriberStore.UnsubscribeAsync(chatId, cancellationToken);

                throw;
            }
        }
        finally
        {
            chatLock.Release();
        }
    }
}
