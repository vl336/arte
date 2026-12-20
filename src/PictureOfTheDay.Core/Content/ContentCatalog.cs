using System.Globalization;
using Microsoft.Extensions.Options;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

public interface IContentCatalog
{
    Artwork? GetByDate(DateOnly date);
    DatasetItem? GetItemById(string artworkId);
    string GetImagePath(Artwork artwork);
}

/// <summary>
/// Loads and caches validated dataset items from disk and generates daily quiz artworks.
/// </summary>
public sealed class ContentCatalog : IContentCatalog
{
    private const int QuizOptionsCount = 4;

    private readonly IReadOnlyList<DatasetItem> _items;
    private readonly IReadOnlyDictionary<string, DatasetItem> _itemsById;
    private readonly IReadOnlyDictionary<string, string> _itemDirectoriesById;
    private readonly ISelector<string> _authorSelector;
    private readonly ISelector<string> _titleSelector;
    private readonly string _defaultDatasetDirectory;

    public ContentCatalog(IOptions<ContentOptions> options)
        : this(options.Value.GetEffectiveDatasets(), authorSelector: null, titleSelector: null)
    {
    }

    public ContentCatalog(
        IReadOnlyDictionary<string, string> datasets,
        ISelector<string>? authorSelector = null,
        ISelector<string>? titleSelector = null)
        : this(datasets.Values.ToList(), authorSelector, titleSelector)
    {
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
    {
        _defaultDatasetDirectory = datasetDirectories.Count > 0 ? Path.GetFullPath(datasetDirectories[0]) : string.Empty;
        var result = ContentValidator.ValidateFromDirectories(datasetDirectories, out var items, out var itemDirectories);
        if (!result.IsValid)
        {
            throw new InvalidOperationException(
                "Content validation failed:" + Environment.NewLine + string.Join(Environment.NewLine, result.Errors));
        }

        _items = items;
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

    public Artwork? GetByDate(DateOnly date)
    {
        if (_items.Count == 0)
        {
            return null;
        }

        var index = (int)((uint)date.DayNumber % (uint)_items.Count);
        var item = _items[index];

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

    public string GetImagePath(Artwork artwork)
    {
        var baseDirectory = _itemDirectoriesById.GetValueOrDefault(artwork.Id, _defaultDatasetDirectory);
        var normalizedRelative = artwork.ImageFile
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.Combine(baseDirectory, normalizedRelative));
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
