namespace PictureOfTheDay.Core.Models;

/// <summary>
/// Represents a single scheduled day inside a thematic period dataset.
/// </summary>
public sealed class ThematicDayEntry
{
    public DateOnly Date { get; init; }
    public PictureReference Picture { get; init; } = new();
    public PreMessageContent? PreMessage { get; init; }
}

/// <summary>
/// Represents a thematic period (e.g. thematic week or special day) loaded from a theme dataset folder.
/// </summary>
public sealed class ThematicPeriodDataset
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public DateOnly StartDate { get; init; }
    public DateOnly EndDate { get; init; }
    public IReadOnlyList<ThematicDayEntry> Days { get; init; } = [];
}

/// <summary>
/// Result of selecting the artwork and optional pre-message for a specific date.
/// </summary>
public sealed record DailyArtworkPlan(
    DateOnly Date,
    Artwork Artwork,
    string? PreMessageText);
