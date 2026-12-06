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

        var authorSeed = date.DayNumber;
        var authorDistractors = _authorSelector.SelectDistractors(item, QuizOptionsCount - 1, authorSeed);

        return new Artwork
        {
            Id = item.Id.ToString(CultureInfo.InvariantCulture),
            ImageFile = item.File,
            AuthorQuiz = BuildQuiz(
                question: "Кто написал эту картину?",
                correctAnswer: item.Author.Trim(),
                distractors: authorDistractors,
                explanation: BuildAuthorExplanation(item),
                seed: authorSeed),
            TitleQuiz = BuildTitleQuiz(
                question: "Как называется эта картина?",
                correctAnswer: item.Title.Trim(),
                allAnswers: _distinctTitles,
                explanation: BuildTitleExplanation(item),
                seed: HashCode.Combine(date.DayNumber, item.Id, 2))
        };
    }

    public string GetImagePath(Artwork artwork)
    {
        var normalizedRelative = artwork.ImageFile
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.Combine(_datasetDirectory, normalizedRelative));
    }

    private static QuizQuestion BuildTitleQuiz(
        string question,
        string correctAnswer,
        IReadOnlyList<string> allAnswers,
        string explanation,
        int seed)
    {
        var rng = new Random(seed);
        var distractors = allAnswers
            .Where(a => !string.Equals(a, correctAnswer, StringComparison.OrdinalIgnoreCase))
            .OrderBy(_ => rng.Next())
            .Take(QuizOptionsCount - 1)
            .ToArray();

        return BuildQuiz(question, correctAnswer, distractors, explanation, rng);
    }

    private static QuizQuestion BuildQuiz(
        string question,
        string correctAnswer,
        IReadOnlyList<string> distractors,
        string explanation,
        int seed)
        => BuildQuiz(question, correctAnswer, distractors, explanation, new Random(seed));

    private static QuizQuestion BuildQuiz(
        string question,
        string correctAnswer,
        IReadOnlyList<string> distractors,
        string explanation,
        Random rng)
    {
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

    private static string Truncate(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
        {
            return text;
        }

        return string.Concat(text.AsSpan(0, maxLength - 1), "…");
    }
}
