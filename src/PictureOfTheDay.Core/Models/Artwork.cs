namespace PictureOfTheDay.Core.Models;

using System.Text.Json.Serialization;

/// <summary>
/// Represents an artwork entry stored as an individual JSON file in a dataset directory.
/// </summary>
public sealed class DatasetItem
{
    public int Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Author { get; init; } = string.Empty;
    public string Period { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string File { get; init; } = string.Empty;

    [JsonPropertyName("wiki_title")]
    public string? WikiTitle { get; init; }

    [JsonPropertyName("wiki_url")]
    public string? WikiUrl { get; init; }

    [JsonPropertyName("author_wiki_url")]
    public string? AuthorWikiUrl { get; init; }

    [JsonPropertyName("image_url")]
    public string? ImageUrl { get; init; }

    [JsonPropertyName("creation_year")]
    public int? CreationYear { get; init; }

    [JsonPropertyName("author_birth_year")]
    public int? AuthorBirthYear { get; init; }

    [JsonPropertyName("author_death_year")]
    public int? AuthorDeathYear { get; init; }

    [JsonPropertyName("movements")]
    public IReadOnlyList<string> Movements { get; init; } = [];

    [JsonPropertyName("countries")]
    public IReadOnlyList<string> Countries { get; init; } = [];

    [JsonPropertyName("genres")]
    public IReadOnlyList<string> Genres { get; init; } = [];

    [JsonPropertyName("depicts")]
    public IReadOnlyList<string> Depicts { get; init; } = [];

    [JsonPropertyName("alternative_titles")]
    public IReadOnlyList<string> AlternativeTitles { get; init; } = [];

    [JsonPropertyName("pre_message")]
    public PreMessageContent? PreMessage { get; init; }
}

/// <summary>
/// Represents an optional text message (Telegram HTML) sent before the daily artwork photo.
/// </summary>
public sealed class PreMessageContent
{
    public string Text { get; init; } = string.Empty;
}

/// <summary>
/// References an artwork in a named dataset with a mandatory title double-check.
/// </summary>
public sealed class PictureReference
{
    public string Dataset { get; init; } = string.Empty;
    public int Id { get; init; }
    public string Title { get; init; } = string.Empty;
}

/// <summary>
/// Represents a daily artwork release with its image and two quiz polls.
/// </summary>
public sealed class Artwork
{
    public string Id { get; init; } = string.Empty;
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
}
