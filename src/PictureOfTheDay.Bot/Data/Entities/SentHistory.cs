namespace PictureOfTheDay.Bot.Data.Entities;

/// <summary>
/// Tracks step-by-step delivery of the 3 daily messages per artwork and subscriber.
/// </summary>
public sealed class SentHistory
{
    public string ArtworkId { get; set; } = string.Empty;
    public long ChatId { get; set; }
    public DateOnly PublishDate { get; set; }
    public bool IsPhotoSent { get; set; }
    public bool IsAuthorQuizSent { get; set; }
    public bool IsTitleQuizSent { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
