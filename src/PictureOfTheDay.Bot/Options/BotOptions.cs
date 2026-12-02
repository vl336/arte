namespace PictureOfTheDay.Bot.Options;

public sealed class BotOptions
{
    public const string SectionName = "Bot";
    public string Token { get; set; } = string.Empty;
}

public sealed class ScheduleOptions
{
    public const string SectionName = "Schedule";

    /// <summary>
    /// Target local time for daily broadcast in HH:mm format.
    /// </summary>
    public string PublishTime { get; set; } = "10:00";

    /// <summary>
    /// IANA or Windows TimeZone ID (e.g. "Europe/Moscow" or "UTC").
    /// </summary>
    public string TimeZoneId { get; set; } = "UTC";

    /// <summary>
    /// Polling tick interval for the broadcast scheduler (ADR-001: 5 minutes).
    /// </summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromMinutes(5);
}

public sealed class ContentOptions
{
    public const string SectionName = "Content";
    public string ArtworksJsonPath { get; set; } = Path.Combine("Content", "artworks.json");
    public string ImagesDirectory { get; set; } = Path.Combine("Content", "images");
}
