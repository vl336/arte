using System.Text.Encodings.Web;
using System.Text.Json;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Core.Models;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Bot.Services;

public interface IMessageLogService
{
    Task LogIncomingMessageAsync(int updateId, Message message, CancellationToken cancellationToken);

    Task LogOutgoingTextAsync(
        long chatId,
        string text,
        Message? sentMessage,
        Exception? error,
        CancellationToken cancellationToken);

    Task LogOutgoingPhotoAsync(
        long chatId,
        string imagePath,
        Message? sentMessage,
        Exception? error,
        CancellationToken cancellationToken);

    Task LogOutgoingQuizPollAsync(
        long chatId,
        QuizQuestion quiz,
        Message? sentMessage,
        Exception? error,
        CancellationToken cancellationToken);
}

public sealed class MessageLogService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<MessageLogService> logger) : IMessageLogService
{
    private static readonly JsonSerializerOptions PollJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public Task LogIncomingMessageAsync(int updateId, Message message, CancellationToken cancellationToken)
    {
        var text = message.Text ?? message.Caption ?? message.Poll?.Question;
        var entry = new MessageLog
        {
            Direction = MessageDirection.Incoming,
            IsSuccess = true,
            ChatId = message.Chat.Id,
            ChatType = Truncate(message.Chat.Type.ToString(), 32) ?? nameof(ChatType.Private),
            ChatUsername = Truncate(message.Chat.Username, 128),
            FromUserId = message.From?.Id,
            FromUsername = Truncate(message.From?.Username, 128),
            FromFirstName = Truncate(message.From?.FirstName, 128),
            FromLastName = Truncate(message.From?.LastName, 128),
            FromIsBot = message.From?.IsBot,
            ToChatId = null,
            TelegramMessageId = message.MessageId > 0 ? message.MessageId : null,
            UpdateId = updateId > 0 ? updateId : null,
            ReplyToMessageId = message.ReplyToMessage?.MessageId,
            MessageType = Truncate(message.Type.ToString(), 32) ?? nameof(MessageType.Unknown),
            Text = text,
            Command = Truncate(ExtractCommand(message.Text), 64),
            PollId = Truncate(message.Poll?.Id, 128),
            TelegramDate = ToUtcDateTimeOffset(message.Date),
            LoggedAt = timeProvider.GetUtcNow()
        };

        return SaveEntryAsync(entry, cancellationToken);
    }

    public Task LogOutgoingTextAsync(
        long chatId,
        string text,
        Message? sentMessage,
        Exception? error,
        CancellationToken cancellationToken) =>
        SaveEntryAsync(
            CreateOutgoingEntry(
                chatId: chatId,
                messageType: nameof(MessageType.Text),
                text: text,
                mediaFileName: null,
                pollOptionsJson: null,
                sentMessage: sentMessage,
                error: error),
            cancellationToken);

    public Task LogOutgoingPhotoAsync(
        long chatId,
        string imagePath,
        Message? sentMessage,
        Exception? error,
        CancellationToken cancellationToken) =>
        SaveEntryAsync(
            CreateOutgoingEntry(
                chatId: chatId,
                messageType: nameof(MessageType.Photo),
                text: sentMessage?.Caption,
                mediaFileName: Path.GetFileName(imagePath),
                pollOptionsJson: null,
                sentMessage: sentMessage,
                error: error),
            cancellationToken);

    public Task LogOutgoingQuizPollAsync(
        long chatId,
        QuizQuestion quiz,
        Message? sentMessage,
        Exception? error,
        CancellationToken cancellationToken) =>
        SaveEntryAsync(
            CreateOutgoingEntry(
                chatId: chatId,
                messageType: nameof(MessageType.Poll),
                text: quiz.Question,
                mediaFileName: null,
                pollOptionsJson: JsonSerializer.Serialize(quiz.Options, PollJsonOptions),
                sentMessage: sentMessage,
                error: error),
            cancellationToken);

    private MessageLog CreateOutgoingEntry(
        long chatId,
        string messageType,
        string? text,
        string? mediaFileName,
        string? pollOptionsJson,
        Message? sentMessage,
        Exception? error) =>
        new()
        {
            Direction = MessageDirection.Outgoing,
            IsSuccess = error is null,
            ErrorMessage = Truncate(error?.Message, 2048),
            ChatId = sentMessage?.Chat.Id ?? chatId,
            ChatType = Truncate(sentMessage?.Chat.Type.ToString(), 32) ?? nameof(ChatType.Private),
            ChatUsername = Truncate(sentMessage?.Chat.Username, 128),
            FromUserId = sentMessage?.From?.Id,
            FromUsername = Truncate(sentMessage?.From?.Username, 128),
            FromFirstName = Truncate(sentMessage?.From?.FirstName, 128),
            FromLastName = Truncate(sentMessage?.From?.LastName, 128),
            FromIsBot = sentMessage?.From?.IsBot ?? true,
            ToChatId = chatId,
            TelegramMessageId = sentMessage is { MessageId: > 0 } ? sentMessage.MessageId : null,
            ReplyToMessageId = sentMessage?.ReplyToMessage?.MessageId,
            MessageType = Truncate(messageType, 32) ?? nameof(MessageType.Unknown),
            Text = text,
            MediaFileName = Truncate(mediaFileName, 256),
            PollId = Truncate(sentMessage?.Poll?.Id, 128),
            PollOptionsJson = pollOptionsJson,
            TelegramDate = sentMessage is not null ? ToUtcDateTimeOffset(sentMessage.Date) : null,
            LoggedAt = timeProvider.GetUtcNow()
        };

    private async Task SaveEntryAsync(MessageLog entry, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.MessageLogs.Add(entry);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Failed to persist {Direction} message log for chat {ChatId}.",
                entry.Direction,
                entry.ChatId);
        }
    }

    internal static string? ExtractCommand(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed) || !trimmed.StartsWith('/'))
        {
            return null;
        }

        var token = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0]
            .Split('@')[0]
            .ToLowerInvariant();

        return token.Length > 1 ? token : null;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (value is null || value.Length <= maxLength)
        {
            return value;
        }

        return value[..maxLength];
    }

    private static DateTimeOffset? ToUtcDateTimeOffset(DateTime date)
    {
        if (date == default)
        {
            return null;
        }

        var utc = date.Kind == DateTimeKind.Utc
            ? date
            : DateTime.SpecifyKind(date, DateTimeKind.Utc);
        return new DateTimeOffset(utc);
    }
}
