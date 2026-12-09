using PictureOfTheDay.Core.Models;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Bot.Services;

public sealed class BotBlockedByUserException(long chatId, Exception innerException)
    : Exception($"Bot was blocked by user {chatId}.", innerException);

public interface ITelegramSender
{
    Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken);
    Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken);
    Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken, ParseMode parseMode = ParseMode.None);
}

public sealed class TelegramBotSender(
    ITelegramBotClient botClient,
    IMessageLogService messageLogService) : ITelegramSender
{
    public async Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken)
    {
        await ExecuteAndLogAsync(
            chatId,
            async () =>
            {
                await using var stream = File.OpenRead(imagePath);
                var fileName = Path.GetFileName(imagePath);
                return await botClient.SendPhoto(
                    chatId: chatId,
                    photo: InputFile.FromStream(stream, fileName),
                    cancellationToken: cancellationToken);
            },
            (sentMessage, error) => messageLogService.LogOutgoingPhotoAsync(
                chatId,
                imagePath,
                sentMessage,
                error,
                CancellationToken.None),
            cancellationToken);
    }

    public async Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken)
    {
        var message = await ExecuteAndLogAsync(
            chatId,
            async () =>
            {
                var options = quiz.Options.Select(o => new InputPollOption(o));
                var sent = await botClient.SendPoll(
                    chatId: chatId,
                    question: quiz.Question,
                    options: options,
                    isAnonymous: false,
                    type: PollType.Quiz,
                    correctOptionIds: [quiz.CorrectOptionId],
                    cancellationToken: cancellationToken);

                if (string.IsNullOrEmpty(sent.Poll?.Id))
                {
                    throw new InvalidOperationException("Telegram API did not return Poll.Id for sent quiz poll.");
                }

                return sent;
            },
            (sentMessage, error) => messageLogService.LogOutgoingQuizPollAsync(
                chatId,
                quiz,
                sentMessage,
                error,
                CancellationToken.None),
            cancellationToken);

        return message.Poll!.Id;
    }

    public async Task SendTextAsync(
        long chatId,
        string text,
        CancellationToken cancellationToken,
        ParseMode parseMode = ParseMode.None)
    {
        await ExecuteAndLogAsync(
            chatId,
            () => botClient.SendMessage(
                chatId: chatId,
                text: text,
                parseMode: parseMode,
                cancellationToken: cancellationToken),
            (sentMessage, error) => messageLogService.LogOutgoingTextAsync(
                chatId,
                text,
                sentMessage,
                error,
                CancellationToken.None),
            cancellationToken);
    }

    private static async Task<Message> ExecuteAndLogAsync(
        long chatId,
        Func<Task<Message>> sendAction,
        Func<Message?, Exception?, Task> logAction,
        CancellationToken cancellationToken)
    {
        try
        {
            var sentMessage = await sendAction();
            await logAction(sentMessage, null);
            return sentMessage;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiRequestException ex) when (ex.ErrorCode == 403)
        {
            await logAction(null, ex);
            throw new BotBlockedByUserException(chatId, ex);
        }
        catch (Exception ex)
        {
            await logAction(null, ex);
            throw;
        }
    }
}
