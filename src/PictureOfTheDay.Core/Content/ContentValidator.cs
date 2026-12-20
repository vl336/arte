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
    public const int MaxTelegramMessageLength = 4096;
    public const string ThematicPeriodFileName = "period.json";

    private static readonly HashSet<string> SupportedTelegramHtmlTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "b", "strong", "i", "em", "u", "ins", "s", "strike", "del",
        "span", "tg-spoiler", "a", "tg-emoji", "code", "pre", "blockquote"
    };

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

    public static IReadOnlyDictionary<string, string> ToNamedDatasets(IReadOnlyList<string> datasetDirectories)
    {
        var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < datasetDirectories.Count; i++)
        {
            var rawDir = datasetDirectories[i];
            var candidateName = string.IsNullOrWhiteSpace(rawDir)
                ? $"dataset_{i}"
                : Path.GetFileName(rawDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(candidateName) || named.ContainsKey(candidateName))
            {
                candidateName = $"dataset_{i}";
            }

            named[candidateName] = rawDir;
        }

        return named;
    }

    public static ContentValidationResult ValidateFromDirectories(
        IReadOnlyList<string> datasetDirectories,
        out IReadOnlyList<DatasetItem> items,
        out IReadOnlyDictionary<int, string> itemDirectories)
    {
        return ValidateFromNamedDatasets(ToNamedDatasets(datasetDirectories), out items, out itemDirectories, out _);
    }

    public static ContentValidationResult ValidateFromNamedDatasets(
        IReadOnlyDictionary<string, string> datasets,
        out IReadOnlyList<DatasetItem> items,
        out IReadOnlyDictionary<int, string> itemDirectories,
        out IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> itemsByDataset)
    {
        return ValidateFromNamedDatasets(
            datasets,
            out items,
            out itemDirectories,
            out itemsByDataset,
            out _);
    }

    public static ContentValidationResult ValidateFromNamedDatasets(
        IReadOnlyDictionary<string, string> datasets,
        out IReadOnlyList<DatasetItem> items,
        out IReadOnlyDictionary<int, string> itemDirectories,
        out IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> itemsByDataset,
        out IReadOnlyList<ThematicPeriodDataset> thematicPeriods)
    {
        var loadedItems = new List<DatasetItem>();
        var directoriesById = new Dictionary<int, string>();
        var byDataset = new Dictionary<string, IReadOnlyDictionary<int, DatasetItem>>(StringComparer.OrdinalIgnoreCase);
        var seenDatasetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var loadedPeriods = new List<ThematicPeriodDataset>();
        var errors = new List<string>();

        if (datasets.Count == 0)
        {
            items = [];
            itemDirectories = directoriesById;
            itemsByDataset = byDataset;
            thematicPeriods = loadedPeriods;
            return new ContentValidationResult(false, ["At least one dataset directory must be specified."]);
        }

        foreach (var (datasetName, rawDir) in datasets)
        {
            if (string.IsNullOrWhiteSpace(datasetName))
            {
                errors.Add("Dataset name must not be empty.");
                continue;
            }

            var normalizedDatasetName = datasetName.Trim();
            if (!seenDatasetNames.Add(normalizedDatasetName))
            {
                errors.Add($"Duplicate dataset name '{normalizedDatasetName}'.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(rawDir))
            {
                errors.Add($"Dataset '{normalizedDatasetName}' directory path must not be empty.");
                continue;
            }

            var fullDir = Path.GetFullPath(rawDir);
            if (!Directory.Exists(fullDir))
            {
                errors.Add($"Dataset directory not found: '{rawDir}'.");
                continue;
            }

            var periodFile = Path.Combine(fullDir, ThematicPeriodFileName);
            if (File.Exists(periodFile))
            {
                try
                {
                    var json = File.ReadAllText(periodFile);
                    var period = JsonSerializer.Deserialize<ThematicPeriodDataset>(json, JsonOptions);
                    if (period is null)
                    {
                        errors.Add($"JSON file '{periodFile}' must contain a valid thematic period object.");
                    }
                    else
                    {
                        loadedPeriods.Add(period);
                    }
                }
                catch (JsonException ex)
                {
                    errors.Add($"Invalid JSON in '{periodFile}': {ex.Message}");
                }

                continue;
            }

            var jsonFiles = Directory.GetFiles(fullDir, "*.json", SearchOption.TopDirectoryOnly)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var datasetMap = new Dictionary<int, DatasetItem>();
            byDataset[normalizedDatasetName] = datasetMap;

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
                    datasetMap.TryAdd(item.Id, item);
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

        if (loadedPeriods.Count > 0)
        {
            var periodsResult = ValidateThematicPeriods(loadedPeriods, byDataset);
            errors.AddRange(periodsResult.Errors);
        }

        items = loadedItems;
        itemDirectories = directoriesById;
        itemsByDataset = byDataset;
        thematicPeriods = loadedPeriods;
        return new ContentValidationResult(errors.Count == 0, errors);
    }

    public static ContentValidationResult ValidateThematicPeriods(
        string? themesDirectory,
        IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> itemsByDataset,
        out IReadOnlyList<ThematicPeriodDataset> periods,
        bool requireDirectoryExists = false)
    {
        ArgumentNullException.ThrowIfNull(itemsByDataset);

        var loadedPeriods = new List<ThematicPeriodDataset>();
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(themesDirectory))
        {
            if (requireDirectoryExists)
            {
                errors.Add("Themes directory path must not be empty.");
            }

            periods = loadedPeriods;
            return new ContentValidationResult(errors.Count == 0, errors);
        }

        var fullThemesDir = Path.GetFullPath(themesDirectory);
        if (!Directory.Exists(fullThemesDir))
        {
            if (requireDirectoryExists)
            {
                errors.Add($"Themes directory not found: '{themesDirectory}'.");
            }

            periods = loadedPeriods;
            return new ContentValidationResult(errors.Count == 0, errors);
        }

        var topLevelJsons = Directory.GetFiles(fullThemesDir, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var topLevelJson in topLevelJsons)
        {
            errors.Add(
                $"Unexpected top-level JSON file '{topLevelJson}' in themes directory. Each thematic period must be placed in its own subfolder with '{ThematicPeriodFileName}'.");
        }

        var periodDirs = Directory.GetDirectories(fullThemesDir, "*", SearchOption.TopDirectoryOnly)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var periodDir in periodDirs)
        {
            var periodFile = Path.Combine(periodDir, ThematicPeriodFileName);
            if (!File.Exists(periodFile))
            {
                var unexpectedJsons = Directory.GetFiles(periodDir, "*.json", SearchOption.TopDirectoryOnly);
                if (unexpectedJsons.Length > 0)
                {
                    errors.Add($"Thematic period directory '{periodDir}' is missing '{ThematicPeriodFileName}'.");
                }

                continue;
            }

            ThematicPeriodDataset? period;
            try
            {
                var json = File.ReadAllText(periodFile);
                period = JsonSerializer.Deserialize<ThematicPeriodDataset>(json, JsonOptions);
            }
            catch (JsonException ex)
            {
                errors.Add($"Invalid JSON in '{periodFile}': {ex.Message}");
                continue;
            }

            if (period is null)
            {
                errors.Add($"JSON file '{periodFile}' must contain a valid thematic period object.");
                continue;
            }

            loadedPeriods.Add(period);
        }

        var periodValidation = ValidateThematicPeriods(loadedPeriods, itemsByDataset);
        errors.AddRange(periodValidation.Errors);

        periods = loadedPeriods;
        return new ContentValidationResult(errors.Count == 0, errors);
    }

    public static ContentValidationResult ValidateThematicPeriods(
        IReadOnlyList<ThematicPeriodDataset> periods,
        IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> itemsByDataset)
    {
        ArgumentNullException.ThrowIfNull(periods);
        ArgumentNullException.ThrowIfNull(itemsByDataset);

        var errors = new List<string>();
        var seenPeriodIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validRanges = new List<(string Id, DateOnly Start, DateOnly End)>();

        for (var pIdx = 0; pIdx < periods.Count; pIdx++)
        {
            var period = periods[pIdx];
            if (period is null)
            {
                errors.Add($"ThematicPeriod[{pIdx}]: Period entry must not be null.");
                continue;
            }

            var prefix = string.IsNullOrWhiteSpace(period.Id)
                ? $"ThematicPeriod[{pIdx}]"
                : $"ThematicPeriod '{period.Id}'";

            if (string.IsNullOrWhiteSpace(period.Id))
            {
                errors.Add($"{prefix}: Id is required.");
            }
            else if (!seenPeriodIds.Add(period.Id.Trim()))
            {
                errors.Add($"{prefix}: Duplicate period Id '{period.Id}'.");
            }

            if (string.IsNullOrWhiteSpace(period.Title))
            {
                errors.Add($"{prefix}: Title is required.");
            }

            var hasValidDates = true;
            if (period.StartDate == default)
            {
                errors.Add($"{prefix}: StartDate is required.");
                hasValidDates = false;
            }

            if (period.EndDate == default)
            {
                errors.Add($"{prefix}: EndDate is required.");
                hasValidDates = false;
            }

            if (hasValidDates && period.StartDate > period.EndDate)
            {
                errors.Add($"{prefix}: StartDate ({period.StartDate:yyyy-MM-dd}) must be less than or equal to EndDate ({period.EndDate:yyyy-MM-dd}).");
                hasValidDates = false;
            }

            if (hasValidDates)
            {
                foreach (var existing in validRanges)
                {
                    if (period.StartDate <= existing.End && existing.Start <= period.EndDate)
                    {
                        errors.Add(
                            $"{prefix}: Date range {period.StartDate:yyyy-MM-dd}..{period.EndDate:yyyy-MM-dd} overlaps with period '{existing.Id}' ({existing.Start:yyyy-MM-dd}..{existing.End:yyyy-MM-dd}).");
                    }
                }

                validRanges.Add((string.IsNullOrWhiteSpace(period.Id) ? $"[{pIdx}]" : period.Id.Trim(), period.StartDate, period.EndDate));
            }

            if (period.Days is null || period.Days.Count == 0)
            {
                errors.Add($"{prefix}: Days must contain at least one entry.");
                continue;
            }

            var seenDates = new HashSet<DateOnly>();
            for (var dIdx = 0; dIdx < period.Days.Count; dIdx++)
            {
                var day = period.Days[dIdx];
                var dayPrefix = $"{prefix}.Days[{dIdx}]";

                if (day is null)
                {
                    errors.Add($"{dayPrefix}: Day entry must not be null.");
                    continue;
                }

                if (day.Date == default)
                {
                    errors.Add($"{dayPrefix}: Date is required.");
                }
                else
                {
                    dayPrefix = $"{prefix}.Days[{dIdx}] ({day.Date:yyyy-MM-dd})";
                    if (hasValidDates && (day.Date < period.StartDate || day.Date > period.EndDate))
                    {
                        errors.Add($"{dayPrefix}: Date must be within period range {period.StartDate:yyyy-MM-dd}..{period.EndDate:yyyy-MM-dd}.");
                    }

                    if (!seenDates.Add(day.Date))
                    {
                        errors.Add($"{dayPrefix}: Duplicate date {day.Date:yyyy-MM-dd} in period.");
                    }
                }

                ValidatePictureReference(dayPrefix, day.Picture, itemsByDataset, errors);
                ValidatePreMessage(dayPrefix, day.PreMessage, errors);
            }
        }

        return new ContentValidationResult(errors.Count == 0, errors);
    }

    public static void ValidatePictureReference(
        string prefix,
        PictureReference? reference,
        IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> itemsByDataset,
        List<string> errors)
    {
        if (reference is null)
        {
            errors.Add($"{prefix}: Picture reference is required.");
            return;
        }

        if (string.IsNullOrWhiteSpace(reference.Dataset))
        {
            errors.Add($"{prefix}: Picture.Dataset is required.");
            return;
        }

        if (reference.Id <= 0)
        {
            errors.Add($"{prefix}: Picture.Id must be a positive integer.");
            return;
        }

        if (string.IsNullOrWhiteSpace(reference.Title))
        {
            errors.Add($"{prefix}: Picture.Title is required for double-check validation.");
            return;
        }

        var datasetName = reference.Dataset.Trim();
        if (!itemsByDataset.TryGetValue(datasetName, out var datasetItems))
        {
            errors.Add($"{prefix}: Referenced dataset '{datasetName}' was not found.");
            return;
        }

        if (!datasetItems.TryGetValue(reference.Id, out var targetItem))
        {
            errors.Add($"{prefix}: Artwork Id {reference.Id} was not found in dataset '{datasetName}'.");
            return;
        }

        var expectedTitle = targetItem.Title.Trim();
        var providedTitle = reference.Title.Trim();
        if (!string.Equals(expectedTitle, providedTitle, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(
                $"{prefix}: Picture.Title mismatch for '{datasetName}:{reference.Id}'. Expected '{expectedTitle}', got '{providedTitle}'.");
        }
    }

    public static void ValidatePreMessage(
        string prefix,
        PreMessageContent? preMessage,
        List<string> errors)
    {
        if (preMessage is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(preMessage.Text))
        {
            errors.Add($"{prefix}: PreMessage.Text must not be empty.");
            return;
        }

        if (preMessage.Text.Length > MaxTelegramMessageLength)
        {
            errors.Add(
                $"{prefix}: PreMessage.Text length ({preMessage.Text.Length}) exceeds Telegram message limit of {MaxTelegramMessageLength}.");
        }

        ValidateTelegramHtml(prefix, preMessage.Text, errors);
    }

    private static void ValidateTelegramHtml(string prefix, string html, List<string> errors)
    {
        var openTags = new Stack<string>();
        var i = 0;
        while (i < html.Length)
        {
            if (html[i] != '<')
            {
                i++;
                continue;
            }

            var closeIndex = html.IndexOf('>', i + 1);
            if (closeIndex < 0)
            {
                errors.Add($"{prefix}: PreMessage.Text contains an unescaped '<' or unclosed HTML tag at position {i}.");
                return;
            }

            var rawTag = html.Substring(i + 1, closeIndex - i - 1).Trim();
            if (string.IsNullOrEmpty(rawTag))
            {
                errors.Add($"{prefix}: PreMessage.Text contains an empty HTML tag '<>' at position {i}.");
                return;
            }

            if (rawTag.Contains('<'))
            {
                errors.Add($"{prefix}: PreMessage.Text contains an unescaped '<' before '>' at position {i}.");
                return;
            }

            var isClosing = rawTag[0] == '/';
            var tagBody = isClosing ? rawTag[1..].Trim() : rawTag;
            var nameEnd = 0;
            while (nameEnd < tagBody.Length && !char.IsWhiteSpace(tagBody[nameEnd]) && tagBody[nameEnd] != '/')
            {
                nameEnd++;
            }

            var tagName = tagBody[..nameEnd];
            if (string.IsNullOrEmpty(tagName) || !SupportedTelegramHtmlTags.Contains(tagName))
            {
                errors.Add($"{prefix}: PreMessage.Text contains unsupported Telegram HTML tag '<{(isClosing ? "/" : string.Empty)}{tagName}>'.");
                return;
            }

            if (isClosing)
            {
                if (openTags.Count == 0 || !string.Equals(openTags.Peek(), tagName, StringComparison.OrdinalIgnoreCase))
                {
                    var expected = openTags.Count > 0 ? $"</{openTags.Peek()}>" : "no closing tag";
                    errors.Add($"{prefix}: PreMessage.Text has mismatched closing tag '</{tagName}>' (expected {expected}).");
                    return;
                }

                openTags.Pop();
            }
            else if (!rawTag.EndsWith('/'))
            {
                openTags.Push(tagName);
            }

            i = closeIndex + 1;
        }

        if (openTags.Count > 0)
        {
            errors.Add($"{prefix}: PreMessage.Text has unclosed HTML tag '<{openTags.Peek()}>'.");
        }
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
            ValidatePreMessage(prefix, item.PreMessage, errors);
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
