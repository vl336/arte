using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Core.Content;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Bot.Services;

public interface IPollAnswerHandler
{
    Task HandleAsync(PollAnswer pollAnswer, CancellationToken cancellationToken);
}

public sealed class PollAnswerHandler(
    ISentHistoryStore sentHistoryStore,
    IContentCatalog catalog,
    ITelegramSender sender,
    TimeProvider timeProvider,
    ILogger<PollAnswerHandler> logger) : IPollAnswerHandler
{
    public async Task HandleAsync(PollAnswer pollAnswer, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(pollAnswer.PollId) || pollAnswer.OptionIds is not { Length: > 0 })
        {
            return;
        }

        var selectedOptionId = pollAnswer.OptionIds[0];
        var now = timeProvider.GetUtcNow();

        if (!await sentHistoryStore.TryRecordPollAnswerAsync(pollAnswer.PollId, selectedOptionId, now, cancellationToken))
        {
            logger.LogDebug("PollAnswer for PollId {PollId} did not match an unanswered poll.", pollAnswer.PollId);
            return;
        }

        await TrySendArtworkDescriptionIfCompletedAsync(pollAnswer.PollId, now, cancellationToken);
    }

    private async Task TrySendArtworkDescriptionIfCompletedAsync(
        string pollId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var completed = await sentHistoryStore.TryClaimCompletedDescriptionAsync(pollId, now, cancellationToken);
        if (completed is null)
        {
            return;
        }

        var item = catalog.GetItemById(completed.ArtworkId);
        if (item is null)
        {
            logger.LogWarning(
                "Artwork {ArtworkId} not found in catalog when sending description to chat {ChatId}.",
                completed.ArtworkId,
                completed.ChatId);
            return;
        }

        var text = ArtworkDescriptionFormatter.Format(item);
        try
        {
            await sender.SendTextAsync(completed.ChatId, text, cancellationToken, ParseMode.Html);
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
            logger.LogError(ex, "Failed to send artwork description to {ChatId}; resetting IsDescriptionSent.", completed.ChatId);
            await sentHistoryStore.ResetDescriptionSentAsync(completed, CancellationToken.None);
        }
    }
}
