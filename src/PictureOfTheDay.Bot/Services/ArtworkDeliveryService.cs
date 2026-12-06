using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Entities;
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
    IServiceScopeFactory scopeFactory,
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
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var history = await db.SentHistory
                .FirstOrDefaultAsync(
                    x => x.ArtworkId == artwork.Id && x.ChatId == chatId && x.PublishDate == publishDate,
                    cancellationToken);

            if (history is null)
            {
                history = new SentHistory
                {
                    ArtworkId = artwork.Id,
                    ChatId = chatId,
                    PublishDate = publishDate,
                    UpdatedAt = timeProvider.GetUtcNow()
                };
                db.SentHistory.Add(history);
            }

            var imagePath = catalog.GetImagePath(artwork);

            try
            {
                if (forceResend || !history.IsPhotoSent)
                {
                    await sender.SendPhotoAsync(chatId, imagePath, cancellationToken);
                    history.IsPhotoSent = true;
                    history.UpdatedAt = timeProvider.GetUtcNow();
                    await db.SaveChangesAsync(cancellationToken);
                }

                if (forceResend && (history.AuthorSelectedOptionId is not null || history.TitleSelectedOptionId is not null || history.IsDescriptionSent))
                {
                    history.AuthorSelectedOptionId = null;
                    history.AuthorAnsweredAt = null;
                    history.TitleSelectedOptionId = null;
                    history.TitleAnsweredAt = null;
                    history.IsDescriptionSent = false;
                    history.UpdatedAt = timeProvider.GetUtcNow();
                    await db.SaveChangesAsync(cancellationToken);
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
                    await db.SaveChangesAsync(cancellationToken);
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
                    await db.SaveChangesAsync(cancellationToken);
                }
            }
            catch (BotBlockedByUserException)
            {
                logger.LogWarning("User {ChatId} blocked the bot. Deactivating if subscribed.", chatId);
                var subscriber = await db.Subscribers
                    .FirstOrDefaultAsync(s => s.ChatId == chatId, cancellationToken);
                if (subscriber is not null && subscriber.IsActive)
                {
                    subscriber.IsActive = false;
                    await db.SaveChangesAsync(cancellationToken);
                }

                throw;
            }
        }
        finally
        {
            chatLock.Release();
        }
    }
}
