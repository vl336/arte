namespace PictureOfTheDay.Bot.Data.Entities;

public sealed class Subscriber
{
    public long ChatId { get; set; }
    public DateTimeOffset SubscribedAt { get; set; }
    public bool IsActive { get; set; }
}
