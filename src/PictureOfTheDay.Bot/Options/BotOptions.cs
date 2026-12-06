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
    /// Target UTC time for daily broadcast in HH:mm format.
    /// </summary>
    public string PublishTime { get; set; } = "03:00";

    /// <summary>
    /// Polling tick interval for the broadcast scheduler (ADR-001: 5 minutes).
    /// </summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromMinutes(5);
}
