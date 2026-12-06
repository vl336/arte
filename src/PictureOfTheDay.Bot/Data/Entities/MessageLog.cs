namespace PictureOfTheDay.Bot.Data.Entities;

public enum MessageDirection
{
    Incoming,
    Outgoing
}

/// <summary>
/// Audit log of incoming and outgoing Telegram messages in private chats.
/// </summary>
public sealed class MessageLog
{
    public long Id { get; set; }
    public MessageDirection Direction { get; set; }
    public bool IsSuccess { get; set; }
    public string? ErrorMessage { get; set; }

    public long ChatId { get; set; }
    public string ChatType { get; set; } = string.Empty;
    public string? ChatUsername { get; set; }

    public long? FromUserId { get; set; }
    public string? FromUsername { get; set; }
    public string? FromFirstName { get; set; }
    public string? FromLastName { get; set; }
    public bool? FromIsBot { get; set; }

    public long? ToChatId { get; set; }

    public int? TelegramMessageId { get; set; }
    public int? UpdateId { get; set; }
    public int? ReplyToMessageId { get; set; }
    public string MessageType { get; set; } = string.Empty;
    public string? Text { get; set; }
    public string? Command { get; set; }
    public string? MediaFileName { get; set; }
    public string? PollId { get; set; }
    public string? PollOptionsJson { get; set; }

    public DateTimeOffset? TelegramDate { get; set; }
    public DateTimeOffset LoggedAt { get; set; }
}
