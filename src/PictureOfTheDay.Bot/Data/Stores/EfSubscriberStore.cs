using Microsoft.EntityFrameworkCore;
using PictureOfTheDay.Bot.Data.Entities;

namespace PictureOfTheDay.Bot.Data.Stores;

public sealed class EfSubscriberStore(IServiceScopeFactory scopeFactory) : ISubscriberStore
{
    public async Task<SubscriptionChangeResult> SubscribeAsync(
        long chatId,
        DateTimeOffset subscribedAt,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var subscriber = await db.Subscribers
            .FirstOrDefaultAsync(s => s.ChatId == chatId, cancellationToken);

        if (subscriber is null)
        {
            db.Subscribers.Add(new Subscriber
            {
                ChatId = chatId,
                SubscribedAt = subscribedAt,
                IsActive = true
            });
            await db.SaveChangesAsync(cancellationToken);
            return SubscriptionChangeResult.Created;
        }

        if (!subscriber.IsActive)
        {
            subscriber.IsActive = true;
            subscriber.SubscribedAt = subscribedAt;
            await db.SaveChangesAsync(cancellationToken);
            return SubscriptionChangeResult.Reactivated;
        }

        return SubscriptionChangeResult.AlreadyActive;
    }

    public async Task<bool> UnsubscribeAsync(long chatId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var updated = await db.Subscribers
            .Where(s => s.ChatId == chatId && s.IsActive)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(s => s.IsActive, false),
                cancellationToken);

        return updated > 0;
    }

    public async Task<bool> IsActiveAsync(long chatId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.Subscribers
            .Where(s => s.ChatId == chatId)
            .Select(s => s.IsActive)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<long>> GetPendingChatIdsAsync(
        string artworkId,
        DateOnly publishDate,
        bool requiresPreMessage,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Active subscribers who have not yet received a photo for any other artwork on publishDate,
        // and either have no SentHistory for today's artwork/date or have incomplete delivery
        // (missing pre-message when required, photo, author quiz, or title quiz).
        return await (
            from s in db.Subscribers
            where s.IsActive
            where !db.SentHistory.Any(other =>
                other.ChatId == s.ChatId &&
                other.PublishDate == publishDate &&
                other.ArtworkId != artworkId &&
                other.IsPhotoSent)
            join h in db.SentHistory.Where(x => x.ArtworkId == artworkId && x.PublishDate == publishDate)
                on s.ChatId equals h.ChatId into historyGroup
            from h in historyGroup.DefaultIfEmpty()
            where h == null
                || (requiresPreMessage && !h.IsPreMessageSent)
                || !h.IsPhotoSent
                || !h.IsAuthorQuizSent
                || !h.IsTitleQuizSent
            select s.ChatId
        ).ToListAsync(cancellationToken);
    }
}
