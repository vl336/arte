using System.Text.Json;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

public sealed record ContentValidationResult(bool IsValid, IReadOnlyList<string> Errors);

/// <summary>
/// Validates dataset.json structure, quiz option constraints, and image file presence.
/// </summary>
public static class ContentValidator
{
    public const int MaxQuestionLength = 300;
    public const int MinOptionsCount = 2;
    public const int MaxOptionsCount = 10;
    public const int MaxOptionLength = 100;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static ContentValidationResult ValidateFromFiles(
        string datasetJsonPath,
        string datasetDirectory,
        out IReadOnlyList<DatasetItem> items)
    {
        items = [];

        if (!File.Exists(datasetJsonPath))
        {
            return new ContentValidationResult(false, [$"Dataset metadata file not found: '{datasetJsonPath}'."]);
        }

        if (!Directory.Exists(datasetDirectory))
        {
            return new ContentValidationResult(false, [$"Dataset directory not found: '{datasetDirectory}'."]);
        }

        List<DatasetItem>? parsed;
        try
        {
            var json = File.ReadAllText(datasetJsonPath);
            parsed = JsonSerializer.Deserialize<List<DatasetItem>>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            return new ContentValidationResult(false, [$"Invalid JSON in '{datasetJsonPath}': {ex.Message}"]);
        }

        if (parsed is null || parsed.Count == 0)
        {
            return new ContentValidationResult(false, ["dataset.json must contain a non-empty array of artworks."]);
        }

        var result = Validate(parsed, datasetDirectory);
        items = parsed;
        return result;
    }

    public static ContentValidationResult Validate(
        IEnumerable<DatasetItem> items,
        string datasetDirectory)
    {
        var errors = new List<string>();
        var seenIds = new HashSet<int>();
        var distinctAuthors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var distinctTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fullDatasetRoot = Path.GetFullPath(datasetDirectory);
        var index = 0;

        foreach (var item in items)
        {
            var prefix = $"DatasetItem[{index}] (Id={item.Id})";

            if (item.Id <= 0)
            {
                errors.Add($"{prefix}: Id must be a positive integer.");
            }
            else if (!seenIds.Add(item.Id))
            {
                errors.Add($"{prefix}: Duplicate Id {item.Id}.");
            }

            if (string.IsNullOrWhiteSpace(item.Title))
            {
                errors.Add($"{prefix}: Title is required.");
            }
            else if (item.Title.Length > MaxOptionLength)
            {
                errors.Add($"{prefix}: Title length ({item.Title.Length}) exceeds Telegram quiz option limit of {MaxOptionLength}.");
            }
            else
            {
                distinctTitles.Add(item.Title.Trim());
            }

            if (string.IsNullOrWhiteSpace(item.Author))
            {
                errors.Add($"{prefix}: Author is required.");
            }
            else if (item.Author.Length > MaxOptionLength)
            {
                errors.Add($"{prefix}: Author length ({item.Author.Length}) exceeds Telegram quiz option limit of {MaxOptionLength}.");
            }
            else
            {
                distinctAuthors.Add(item.Author.Trim());
            }

            ValidateImageFile(prefix, item.File, fullDatasetRoot, errors);
            ValidateAlternativeTitles(prefix, item.Title, item.WikiTitle, item.AlternativeTitles, errors);

            index++;
        }

        if (distinctAuthors.Count < MinOptionsCount)
        {
            errors.Add($"Dataset must contain at least {MinOptionsCount} distinct authors to generate author quizzes (found {distinctAuthors.Count}).");
        }

        if (distinctTitles.Count < MinOptionsCount)
        {
            errors.Add($"Dataset must contain at least {MinOptionsCount} distinct titles to generate title quizzes (found {distinctTitles.Count}).");
        }

        return new ContentValidationResult(errors.Count == 0, errors);
    }

    private static void ValidateImageFile(
        string prefix,
        string imageFile,
        string fullDatasetRoot,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(imageFile))
        {
            errors.Add($"{prefix}: File is required.");
            return;
        }

        var normalizedRelative = imageFile.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        var combinedPath = Path.GetFullPath(Path.Combine(fullDatasetRoot, normalizedRelative));
        if (!combinedPath.StartsWith(fullDatasetRoot, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"{prefix}: File '{imageFile}' must reside inside '{fullDatasetRoot}'.");
            return;
        }

        if (!File.Exists(combinedPath))
        {
            errors.Add($"{prefix}: Image file not found at '{combinedPath}'.");
        }
    }

    private static void ValidateAlternativeTitles(
        string prefix,
        string? title,
        string? wikiTitle,
        IReadOnlyList<string>? alternativeTitles,
        List<string> errors)
    {
        if (alternativeTitles is null || alternativeTitles.Count == 0)
        {
            return;
        }

        var trimmedTitle = title?.Trim();
        var trimmedWikiTitle = wikiTitle?.Trim();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < alternativeTitles.Count; i++)
        {
            var alt = alternativeTitles[i];
            if (string.IsNullOrWhiteSpace(alt))
            {
                errors.Add($"{prefix}: AlternativeTitles[{i}] must not be empty.");
                continue;
            }

            var trimmed = alt.Trim();
            if (trimmed.Length > MaxOptionLength)
            {
                errors.Add($"{prefix}: AlternativeTitles[{i}] length ({trimmed.Length}) exceeds Telegram quiz option limit of {MaxOptionLength}.");
            }

            if ((!string.IsNullOrEmpty(trimmedTitle) &&
                 string.Equals(trimmed, trimmedTitle, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(trimmedWikiTitle) &&
                 string.Equals(trimmed, trimmedWikiTitle, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"{prefix}: AlternativeTitles[{i}] '{trimmed}' must not match Title or WikiTitle.");
            }

            if (!seen.Add(trimmed))
            {
                errors.Add($"{prefix}: Duplicate AlternativeTitles[{i}] '{trimmed}'.");
            }
        }
    }
}
