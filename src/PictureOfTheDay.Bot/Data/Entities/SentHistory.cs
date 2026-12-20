namespace PictureOfTheDay.Bot.Data.Entities;

/// <summary>
/// Tracks step-by-step delivery of daily messages (optional pre-message, photo, author quiz, title quiz) per artwork and subscriber.
/// </summary>
public sealed class SentHistory
{
    public string ArtworkId { get; set; } = string.Empty;
    public long ChatId { get; set; }
    public DateOnly PublishDate { get; set; }
    public bool IsPreMessageSent { get; set; }
    public bool IsPhotoSent { get; set; }
    public bool IsAuthorQuizSent { get; set; }
    public bool IsTitleQuizSent { get; set; }
    public bool IsDescriptionSent { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public string? AuthorPollId { get; set; }
    public int? AuthorCorrectOptionId { get; set; }
    public int? AuthorSelectedOptionId { get; set; }
    public DateTimeOffset? AuthorAnsweredAt { get; set; }

    public string? TitlePollId { get; set; }
    public int? TitleCorrectOptionId { get; set; }
    public int? TitleSelectedOptionId { get; set; }
    public DateTimeOffset? TitleAnsweredAt { get; set; }
}
