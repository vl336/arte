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
    public const int MaxExplanationLength = 200;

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
        var errors = new List<string>();

        if (!File.Exists(datasetJsonPath))
        {
            errors.Add($"Dataset metadata file not found: '{datasetJsonPath}'.");
            return new ContentValidationResult(false, errors);
        }

        if (!Directory.Exists(datasetDirectory))
        {
            errors.Add($"Dataset directory not found: '{datasetDirectory}'.");
            return new ContentValidationResult(false, errors);
        }

        List<DatasetItem>? parsed;
        try
        {
            var json = File.ReadAllText(datasetJsonPath);
            parsed = JsonSerializer.Deserialize<List<DatasetItem>>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            errors.Add($"Invalid JSON in '{datasetJsonPath}': {ex.Message}");
            return new ContentValidationResult(false, errors);
        }

        if (parsed is null || parsed.Count == 0)
        {
            errors.Add("dataset.json must contain a non-empty array of artworks.");
            return new ContentValidationResult(false, errors);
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
}
