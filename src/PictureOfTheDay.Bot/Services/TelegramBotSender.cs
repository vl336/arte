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
    Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken);
}

public sealed class TelegramBotSender(ITelegramBotClient botClient) : ITelegramSender
{
    public async Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = File.OpenRead(imagePath);
            var fileName = Path.GetFileName(imagePath);
            await botClient.SendPhoto(
                chatId: chatId,
                photo: InputFile.FromStream(stream, fileName),
                cancellationToken: cancellationToken);
        }
        catch (ApiRequestException ex) when (ex.ErrorCode == 403)
        {
            throw new BotBlockedByUserException(chatId, ex);
        }
    }

    public async Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken)
    {
        try
        {
            var options = quiz.Options.Select(o => new InputPollOption(o));
            var message = await botClient.SendPoll(
                chatId: chatId,
                question: quiz.Question,
                options: options,
                isAnonymous: false,
                type: PollType.Quiz,
                correctOptionIds: [quiz.CorrectOptionId],
                explanation: quiz.Explanation,
                cancellationToken: cancellationToken);

            return message.Poll?.Id
                ?? throw new InvalidOperationException("Telegram API did not return Poll.Id for sent quiz poll.");
        }
        catch (ApiRequestException ex) when (ex.ErrorCode == 403)
        {
            throw new BotBlockedByUserException(chatId, ex);
        }
    }

    public async Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        try
        {
            await botClient.SendMessage(
                chatId: chatId,
                text: text,
                cancellationToken: cancellationToken);
        }
        catch (ApiRequestException ex) when (ex.ErrorCode == 403)
        {
            throw new BotBlockedByUserException(chatId, ex);
        }
    }
}
