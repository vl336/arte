namespace PictureOfTheDay.Core.Models;

/// <summary>
/// Represents a daily artwork release with its image and two quiz polls.
/// </summary>
public sealed class Artwork
{
    public string Id { get; init; } = string.Empty;
    public DateOnly PublishDate { get; init; }
    public string ImageFile { get; init; } = string.Empty;
    public QuizQuestion AuthorQuiz { get; init; } = new();
    public QuizQuestion TitleQuiz { get; init; } = new();
}

/// <summary>
/// Represents a Telegram Quiz poll definition.
/// </summary>
public sealed class QuizQuestion
{
    public string Question { get; init; } = string.Empty;
    public IReadOnlyList<string> Options { get; init; } = [];
    public int CorrectOptionId { get; init; }
    public string? Explanation { get; init; }
}
