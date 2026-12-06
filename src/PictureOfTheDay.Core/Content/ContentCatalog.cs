using System.Globalization;
using Microsoft.Extensions.Options;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

public interface IContentCatalog
{
    Artwork? GetByDate(DateOnly date);
    string GetImagePath(Artwork artwork);
}

/// <summary>
/// Loads and caches validated dataset items from disk and generates daily quiz artworks.
/// </summary>
public sealed class ContentCatalog : IContentCatalog
{
    private const int QuizOptionsCount = 4;

    private readonly IReadOnlyList<DatasetItem> _items;
    private readonly AuthorSimilaritySelector _authorSelector;
    private readonly IReadOnlyList<string> _distinctTitles;
    private readonly string _datasetDirectory;

    public ContentCatalog(IOptions<ContentOptions> options)
        : this(options.Value.DatasetJsonPath, options.Value.DatasetDirectory)
    {
    }

    public ContentCatalog(string datasetJsonPath, string datasetDirectory)
    {
        _datasetDirectory = Path.GetFullPath(datasetDirectory);
        var result = ContentValidator.ValidateFromFiles(datasetJsonPath, _datasetDirectory, out var items);
        if (!result.IsValid)
        {
            throw new InvalidOperationException(
                "Content validation failed:" + Environment.NewLine + string.Join(Environment.NewLine, result.Errors));
        }

        _items = items;
        _authorSelector = new AuthorSimilaritySelector(items);
        _distinctTitles = items
            .Select(i => i.Title.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public Artwork? GetByDate(DateOnly date)
    {
        if (_items.Count == 0)
        {
            return null;
        }

        var index = (int)((uint)date.DayNumber % (uint)_items.Count);
        var item = _items[index];

        var authorSelectSeed = CombineDeterministicSeed(date.DayNumber, item.Id, 1);
        var authorShuffleSeed = CombineDeterministicSeed(date.DayNumber, item.Id, 2);
        var authorDistractors = _authorSelector.SelectDistractors(item, QuizOptionsCount - 1, authorSelectSeed);

        var titleSelectSeed = CombineDeterministicSeed(date.DayNumber, item.Id, 3);
        var titleShuffleSeed = CombineDeterministicSeed(date.DayNumber, item.Id, 4);
        var correctTitle = item.Title.Trim();
        var titleDistractors = SelectRandomDistractors(correctTitle, _distinctTitles, QuizOptionsCount - 1, titleSelectSeed);

        return new Artwork
        {
            Id = item.Id.ToString(CultureInfo.InvariantCulture),
            ImageFile = item.File,
            AuthorQuiz = BuildQuiz(
                question: "Кто написал эту картину?",
                correctAnswer: item.Author.Trim(),
                distractors: authorDistractors,
                explanation: BuildAuthorExplanation(item),
                seed: authorShuffleSeed),
            TitleQuiz = BuildQuiz(
                question: "Как называется эта картина?",
                correctAnswer: correctTitle,
                distractors: titleDistractors,
                explanation: BuildTitleExplanation(item),
                seed: titleShuffleSeed)
        };
    }

    public string GetImagePath(Artwork artwork)
    {
        var normalizedRelative = artwork.ImageFile
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.Combine(_datasetDirectory, normalizedRelative));
    }

    private static IReadOnlyList<string> SelectRandomDistractors(
        string correctAnswer,
        IReadOnlyList<string> allAnswers,
        int count,
        int seed)
    {
        var rng = new Random(seed);
        return allAnswers
            .Where(a => !string.Equals(a, correctAnswer, StringComparison.OrdinalIgnoreCase))
            .OrderBy(_ => rng.Next())
            .Take(count)
            .ToArray();
    }

    private static QuizQuestion BuildQuiz(
        string question,
        string correctAnswer,
        IReadOnlyList<string> distractors,
        string explanation,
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
            CorrectOptionId = correctOptionId,
            Explanation = Truncate(explanation, ContentValidator.MaxExplanationLength)
        };
    }

    private static string BuildAuthorExplanation(DatasetItem item)
    {
        var baseText = $"{item.Author} — «{item.Title}»";
        return string.IsNullOrWhiteSpace(item.Period)
            ? baseText
            : $"{baseText} ({item.Period})";
    }

    private static string BuildTitleExplanation(DatasetItem item)
    {
        var header = $"«{item.Title}» — {item.Author}";
        return string.IsNullOrWhiteSpace(item.Description)
            ? header
            : $"{header}. {item.Description.Trim()}";
    }

    private static int CombineDeterministicSeed(int dayNumber, int itemId, int salt)
    {
        unchecked
        {
            uint hash = 2166136261u;
            hash = (hash ^ (uint)dayNumber) * 16777619u;
            hash = (hash ^ (uint)itemId) * 16777619u;
            hash = (hash ^ (uint)salt) * 16777619u;
            hash ^= hash >> 16;
            hash *= 0x85ebca6bu;
            hash ^= hash >> 13;
            return (int)hash;
        }
    }

    private static string Truncate(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
        {
            return text;
        }

        return string.Concat(text.AsSpan(0, maxLength - 1), "…");
    }
}
