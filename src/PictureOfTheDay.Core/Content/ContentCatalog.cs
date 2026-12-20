using System.Globalization;
using Microsoft.Extensions.Options;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

public interface IContentCatalog
{
    Artwork? GetByDate(DateOnly date);
    DatasetItem? GetItemById(string artworkId);
    DatasetItem? GetItemByRef(PictureReference reference);
    Artwork BuildArtwork(DatasetItem item, DateOnly date);
    string GetImagePath(Artwork artwork);
    IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> ItemsByDataset { get; }
    IReadOnlyList<ThematicPeriodDataset> ThematicPeriods { get; }
}

/// <summary>
/// Loads and caches validated dataset items from disk and generates daily quiz artworks.
/// </summary>
public sealed class ContentCatalog : IContentCatalog
{
    private const int QuizOptionsCount = 4;

    private readonly IReadOnlyList<DatasetItem> _items;
    private readonly IReadOnlyList<DatasetItem> _defaultItems;
    private readonly IReadOnlyDictionary<string, DatasetItem> _itemsById;
    private readonly IReadOnlyDictionary<string, string> _itemDirectoriesById;
    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> _itemsByDataset;
    private readonly IReadOnlyList<ThematicPeriodDataset> _thematicPeriods;
    private readonly ISelector<string> _authorSelector;
    private readonly ISelector<string> _titleSelector;
    private readonly string _defaultDatasetDirectory;

    public ContentCatalog(IOptions<ContentOptions> options)
        : this(
            options.Value.GetEffectiveDatasets(),
            options.Value.DefaultDataset,
            authorSelector: null,
            titleSelector: null)
    {
    }

    public ContentCatalog(
        IReadOnlyDictionary<string, string> datasets,
        ISelector<string>? authorSelector = null,
        ISelector<string>? titleSelector = null)
        : this(
            datasets,
            datasets.ContainsKey(DatasetNames.Paintings) ? DatasetNames.Paintings : null,
            authorSelector,
            titleSelector)
    {
    }

    public ContentCatalog(
        IReadOnlyDictionary<string, string> datasets,
        string? defaultDataset,
        ISelector<string>? authorSelector = null,
        ISelector<string>? titleSelector = null)
    {
        var firstDir = datasets.Values.FirstOrDefault();
        _defaultDatasetDirectory = !string.IsNullOrWhiteSpace(firstDir) ? Path.GetFullPath(firstDir) : string.Empty;

        var result = ContentValidator.ValidateFromNamedDatasets(
            datasets,
            out var items,
            out var itemDirectories,
            out var itemsByDataset,
            out var thematicPeriods);

        if (!result.IsValid)
        {
            throw new InvalidOperationException(
                "Content validation failed:" + Environment.NewLine + string.Join(Environment.NewLine, result.Errors));
        }

        _items = items;
        _itemsByDataset = itemsByDataset;
        _thematicPeriods = thematicPeriods;
        _defaultItems = ResolveDefaultItems(items, itemsByDataset, defaultDataset);
        _itemsById = items.ToDictionary(
            i => i.Id.ToString(CultureInfo.InvariantCulture),
            StringComparer.Ordinal);
        _itemDirectoriesById = itemDirectories.ToDictionary(
            kv => kv.Key.ToString(CultureInfo.InvariantCulture),
            kv => kv.Value,
            StringComparer.Ordinal);
        _authorSelector = authorSelector ?? new AuthorSimilaritySelector(items);
        _titleSelector = titleSelector ?? new CuratedTitleSelector()
            .WithFallback(new TitleSimilaritySelector(items), StringComparer.OrdinalIgnoreCase);
    }

    public ContentCatalog(string datasetDirectory)
        : this([datasetDirectory], authorSelector: null, titleSelector: null)
    {
    }

    public ContentCatalog(
        string datasetDirectory,
        ISelector<string>? authorSelector,
        ISelector<string>? titleSelector)
        : this([datasetDirectory], authorSelector, titleSelector)
    {
    }

    public ContentCatalog(
        IReadOnlyList<string> datasetDirectories,
        ISelector<string>? authorSelector = null,
        ISelector<string>? titleSelector = null)
        : this(ToNamedDictionary(datasetDirectories), defaultDataset: null, authorSelector, titleSelector)
    {
    }

    public IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> ItemsByDataset => _itemsByDataset;

    public IReadOnlyList<ThematicPeriodDataset> ThematicPeriods => _thematicPeriods;

    public Artwork? GetByDate(DateOnly date)
    {
        if (_defaultItems.Count == 0)
        {
            return null;
        }

        var index = (int)((uint)date.DayNumber % (uint)_defaultItems.Count);
        var item = _defaultItems[index];

        return BuildArtwork(item, date);
    }

    public Artwork BuildArtwork(DatasetItem item, DateOnly date)
    {
        ArgumentNullException.ThrowIfNull(item);

        var authorSeed = date.DayNumber;
        var authorDistractors = _authorSelector.Select(item, QuizOptionsCount - 1, authorSeed);
        var titleSeed = date.DayNumber + 1;
        var titleDistractors = _titleSelector.Select(item, QuizOptionsCount - 1, titleSeed);

        return new Artwork
        {
            Id = item.Id.ToString(CultureInfo.InvariantCulture),
            ImageFile = item.File,
            AuthorQuiz = BuildQuiz(
                question: "Кто написал эту картину?",
                correctAnswer: item.Author.Trim(),
                distractors: authorDistractors,
                seed: authorSeed),
            TitleQuiz = BuildQuiz(
                question: "Как называется эта картина?",
                correctAnswer: item.Title.Trim(),
                distractors: titleDistractors,
                seed: titleSeed)
        };
    }

    public DatasetItem? GetItemById(string artworkId) =>
        string.IsNullOrEmpty(artworkId) ? null : _itemsById.GetValueOrDefault(artworkId);

    public DatasetItem? GetItemByRef(PictureReference reference)
    {
        if (reference is null ||
            string.IsNullOrWhiteSpace(reference.Dataset) ||
            reference.Id <= 0 ||
            string.IsNullOrWhiteSpace(reference.Title))
        {
            return null;
        }

        if (!_itemsByDataset.TryGetValue(reference.Dataset.Trim(), out var datasetItems) ||
            !datasetItems.TryGetValue(reference.Id, out var item))
        {
            return null;
        }

        return string.Equals(item.Title.Trim(), reference.Title.Trim(), StringComparison.OrdinalIgnoreCase)
            ? item
            : null;
    }

    public string GetImagePath(Artwork artwork)
    {
        var baseDirectory = _itemDirectoriesById.GetValueOrDefault(artwork.Id, _defaultDatasetDirectory);
        var normalizedRelative = artwork.ImageFile
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.Combine(baseDirectory, normalizedRelative));
    }

    private static IReadOnlyList<DatasetItem> ResolveDefaultItems(
        IReadOnlyList<DatasetItem> allItems,
        IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> itemsByDataset,
        string? defaultDataset)
    {
        if (string.IsNullOrWhiteSpace(defaultDataset))
        {
            return allItems;
        }

        var normalized = defaultDataset.Trim();
        if (!itemsByDataset.TryGetValue(normalized, out var defaultMap))
        {
            var available = string.Join(", ", itemsByDataset.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
            throw new InvalidOperationException(
                $"Configured DefaultDataset '{normalized}' was not found in configured datasets ({available}).");
        }

        if (defaultMap.Count == 0)
        {
            throw new InvalidOperationException(
                $"Configured DefaultDataset '{normalized}' does not contain any artworks.");
        }

        return defaultMap.Values.OrderBy(i => i.Id).ToList();
    }

    private static IReadOnlyDictionary<string, string> ToNamedDictionary(IReadOnlyList<string> datasetDirectories)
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

    private static QuizQuestion BuildQuiz(
        string question,
        string correctAnswer,
        IReadOnlyList<string> distractors,
        int seed)
    {
        var rng = new Random(seed);
        var options = new List<string>(distractors.Count + 1) { correctAnswer };
        options.AddRange(distractors);

        // Fisher-Yates shuffle
        for (var i = options.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (options[i], options[j]) = (options[j], options[i]);
        }

        var correctOptionId = options.FindIndex(o =>
            string.Equals(o, correctAnswer, StringComparison.OrdinalIgnoreCase));

        return new QuizQuestion
        {
            Question = question,
            Options = options,
            CorrectOptionId = correctOptionId
        };
    }
}
