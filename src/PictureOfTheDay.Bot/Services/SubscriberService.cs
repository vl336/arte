using PictureOfTheDay.Bot.Data.Stores;

namespace PictureOfTheDay.Bot.Services;

public interface ISubscriberService
{
    Task<SubscriptionChangeResult> SubscribeAsync(long chatId, CancellationToken cancellationToken);

    Task<bool> UnsubscribeAsync(long chatId, CancellationToken cancellationToken);

    Task<bool> IsActiveAsync(long chatId, CancellationToken cancellationToken);

    Task DeactivateBlockedAsync(long chatId, CancellationToken cancellationToken);
}

public sealed class SubscriberService(
    ISubscriberStore subscriberStore,
    TimeProvider timeProvider,
    ILogger<SubscriberService> logger) : ISubscriberService
{
    public async Task<SubscriptionChangeResult> SubscribeAsync(long chatId, CancellationToken cancellationToken)
    {
        var result = await subscriberStore.SubscribeAsync(chatId, timeProvider.GetUtcNow(), cancellationToken);
        switch (result)
        {
            case SubscriptionChangeResult.Created:
                logger.LogInformation("New subscriber {ChatId} added.", chatId);
                break;
            case SubscriptionChangeResult.Reactivated:
                logger.LogInformation("Subscriber {ChatId} reactivated.", chatId);
                break;
        }

        return result;
    }

    public async Task<bool> UnsubscribeAsync(long chatId, CancellationToken cancellationToken)
    {
        var unsubscribed = await subscriberStore.UnsubscribeAsync(chatId, cancellationToken);
        if (unsubscribed)
        {
            logger.LogInformation("Subscriber {ChatId} unsubscribed.", chatId);
        }

        return unsubscribed;
    }

    public Task<bool> IsActiveAsync(long chatId, CancellationToken cancellationToken) =>
        subscriberStore.IsActiveAsync(chatId, cancellationToken);

    public async Task DeactivateBlockedAsync(long chatId, CancellationToken cancellationToken)
    {
        logger.LogWarning("User {ChatId} blocked the bot. Deactivating if subscribed.", chatId);
        await subscriberStore.UnsubscribeAsync(chatId, cancellationToken);
    }
}
