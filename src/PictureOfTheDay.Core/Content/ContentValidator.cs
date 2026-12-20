using System.Text.Json;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

public sealed record ContentValidationResult(bool IsValid, IReadOnlyList<string> Errors);

/// <summary>
/// Validates per-artwork JSON files in dataset directories, quiz option constraints, and image file presence.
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

    public static ContentValidationResult ValidateFromDirectory(
        string datasetDirectory,
        out IReadOnlyList<DatasetItem> items)
    {
        return ValidateFromDirectories([datasetDirectory], out items, out _);
    }

    public static ContentValidationResult ValidateFromDirectories(
        IReadOnlyList<string> datasetDirectories,
        out IReadOnlyList<DatasetItem> items,
        out IReadOnlyDictionary<int, string> itemDirectories)
    {
        var loadedItems = new List<DatasetItem>();
        var directoriesById = new Dictionary<int, string>();
        var errors = new List<string>();

        if (datasetDirectories.Count == 0)
        {
            items = [];
            itemDirectories = directoriesById;
            return new ContentValidationResult(false, ["At least one dataset directory must be specified."]);
        }

        foreach (var rawDir in datasetDirectories)
        {
            if (string.IsNullOrWhiteSpace(rawDir))
            {
                errors.Add("Dataset directory path must not be empty.");
                continue;
            }

            var fullDir = Path.GetFullPath(rawDir);
            if (!Directory.Exists(fullDir))
            {
                errors.Add($"Dataset directory not found: '{rawDir}'.");
                continue;
            }

            var jsonFiles = Directory.GetFiles(fullDir, "*.json", SearchOption.TopDirectoryOnly)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (jsonFiles.Count == 0)
            {
                continue;
            }

            var dirItems = new List<DatasetItem>();
            foreach (var jsonFile in jsonFiles)
            {
                DatasetItem? item;
                try
                {
                    var json = File.ReadAllText(jsonFile);
                    item = JsonSerializer.Deserialize<DatasetItem>(json, JsonOptions);
                }
                catch (JsonException ex)
                {
                    errors.Add($"Invalid JSON in '{jsonFile}': {ex.Message}");
                    continue;
                }

                if (item is null)
                {
                    errors.Add($"JSON file '{jsonFile}' must contain a valid artwork object.");
                    continue;
                }

                dirItems.Add(item);
            }

            dirItems.Sort((a, b) => a.Id.CompareTo(b.Id));

            foreach (var item in dirItems)
            {
                var itemValidation = ValidateImageFile($"DatasetItem (Id={item.Id})", item.File, fullDir);
                if (itemValidation is not null)
                {
                    errors.Add(itemValidation);
                }

                if (item.Id > 0)
                {
                    directoriesById.TryAdd(item.Id, fullDir);
                }

                loadedItems.Add(item);
            }
        }

        if (loadedItems.Count == 0 && errors.Count == 0)
        {
            errors.Add("Dataset directories must contain at least one artwork JSON file.");
        }

        var metadataResult = ValidateMetadata(loadedItems);
        errors.AddRange(metadataResult.Errors);

        items = loadedItems;
        itemDirectories = directoriesById;
        return new ContentValidationResult(errors.Count == 0, errors);
    }

    public static ContentValidationResult Validate(
        IEnumerable<DatasetItem> items,
        string datasetDirectory)
    {
        var errors = new List<string>();
        var fullDatasetRoot = Path.GetFullPath(datasetDirectory);
        var list = items.ToList();

        var metadataResult = ValidateMetadata(list);
        errors.AddRange(metadataResult.Errors);

        for (var i = 0; i < list.Count; i++)
        {
            var err = ValidateImageFile($"DatasetItem[{i}] (Id={list[i].Id})", list[i].File, fullDatasetRoot);
            if (err is not null)
            {
                errors.Add(err);
            }
        }

        return new ContentValidationResult(errors.Count == 0, errors);
    }

    private static ContentValidationResult ValidateMetadata(IReadOnlyList<DatasetItem> items)
    {
        var errors = new List<string>();
        var seenIds = new HashSet<int>();
        var distinctAuthors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var distinctTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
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

            ValidateAlternativeTitles(prefix, item.Title, item.WikiTitle, item.AlternativeTitles, errors);
        }

        if (items.Count > 0 && distinctAuthors.Count < MinOptionsCount)
        {
            errors.Add($"Dataset must contain at least {MinOptionsCount} distinct authors to generate author quizzes (found {distinctAuthors.Count}).");
        }

        if (items.Count > 0 && distinctTitles.Count < MinOptionsCount)
        {
            errors.Add($"Dataset must contain at least {MinOptionsCount} distinct titles to generate title quizzes (found {distinctTitles.Count}).");
        }

        return new ContentValidationResult(errors.Count == 0, errors);
    }

    private static string? ValidateImageFile(
        string prefix,
        string imageFile,
        string fullDatasetRoot)
    {
        if (string.IsNullOrWhiteSpace(imageFile))
        {
            return $"{prefix}: File is required.";
        }

        var normalizedRelative = imageFile.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        var combinedPath = Path.GetFullPath(Path.Combine(fullDatasetRoot, normalizedRelative));
        var normalizedRoot = fullDatasetRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!combinedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return $"{prefix}: File '{imageFile}' must reside inside '{fullDatasetRoot}'.";
        }

        if (!File.Exists(combinedPath))
        {
            return $"{prefix}: Image file not found at '{combinedPath}'.";
        }

        return null;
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
