using PictureOfTheDay.Core.Models;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Bot.Services;

/// <summary>
/// Decorates <see cref="ITelegramSender"/> to deactivate subscribers whenever Telegram reports
/// that the user has blocked the bot (<see cref="BotBlockedByUserException"/>).
/// </summary>
public sealed class ActiveSubscriberTelegramSender(
    ITelegramSender inner,
    ISubscriberService subscriberService,
    ILogger<ActiveSubscriberTelegramSender> logger) : ITelegramSender
{
    public Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken) =>
        ExecuteAsync(chatId, () => inner.SendPhotoAsync(chatId, imagePath, cancellationToken));

    public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken) =>
        ExecuteAsync(chatId, () => inner.SendQuizPollAsync(chatId, quiz, cancellationToken));

    public Task SendTextAsync(
        long chatId,
        string text,
        CancellationToken cancellationToken,
        ParseMode parseMode = ParseMode.None) =>
        ExecuteAsync(chatId, () => inner.SendTextAsync(chatId, text, cancellationToken, parseMode));

    private async Task ExecuteAsync(long chatId, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (BotBlockedByUserException)
        {
            await DeactivateBlockedSafeAsync(chatId);
            throw;
        }
    }

    private async Task<T> ExecuteAsync<T>(long chatId, Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (BotBlockedByUserException)
        {
            await DeactivateBlockedSafeAsync(chatId);
            throw;
        }
    }

    private async Task DeactivateBlockedSafeAsync(long chatId)
    {
        try
        {
            await subscriberService.DeactivateBlockedAsync(chatId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to deactivate blocked subscriber {ChatId}.", chatId);
        }
    }
}

public static class TelegramSenderExtensions
{
    /// <summary>
    /// Sends a text reply and suppresses non-cancellation send failures so command handling does not crash.
    /// Assumes <paramref name="sender"/> is decorated with <see cref="ActiveSubscriberTelegramSender"/>
    /// to deactivate blocked subscribers before <see cref="BotBlockedByUserException"/> is swallowed.
    /// </summary>
    public static async Task TrySendTextAsync(
        this ITelegramSender sender,
        long chatId,
        string text,
        ILogger logger,
        CancellationToken cancellationToken,
        ParseMode parseMode = ParseMode.None)
    {
        try
        {
            await sender.SendTextAsync(chatId, text, cancellationToken, parseMode);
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
            logger.LogError(ex, "Failed to send text response to {ChatId}.", chatId);
        }
    }
}
