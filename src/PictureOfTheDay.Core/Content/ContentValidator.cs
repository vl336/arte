using System.Text.Json;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

public sealed record ContentValidationResult(bool IsValid, IReadOnlyList<string> Errors);

/// <summary>
/// Validates artworks.json structure, Telegram quiz constraints, and image file presence.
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
        string artworksJsonPath,
        string imagesDirectory,
        out IReadOnlyList<Artwork> artworks)
    {
        artworks = [];
        var errors = new List<string>();

        if (!File.Exists(artworksJsonPath))
        {
            errors.Add($"Metadata file not found: '{artworksJsonPath}'.");
            return new ContentValidationResult(false, errors);
        }

        if (!Directory.Exists(imagesDirectory))
        {
            errors.Add($"Images directory not found: '{imagesDirectory}'.");
            return new ContentValidationResult(false, errors);
        }

        List<Artwork>? parsed;
        try
        {
            var json = File.ReadAllText(artworksJsonPath);
            parsed = JsonSerializer.Deserialize<List<Artwork>>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            errors.Add($"Invalid JSON in '{artworksJsonPath}': {ex.Message}");
            return new ContentValidationResult(false, errors);
        }

        if (parsed is null || parsed.Count == 0)
        {
            errors.Add("artworks.json must contain a non-empty array of artworks.");
            return new ContentValidationResult(false, errors);
        }

        var result = Validate(parsed, imagesDirectory);
        artworks = parsed;
        return result;
    }

    public static ContentValidationResult Validate(
        IEnumerable<Artwork> artworks,
        string imagesDirectory)
    {
        var errors = new List<string>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenDates = new HashSet<DateOnly>();
        var fullImagesRoot = Path.GetFullPath(imagesDirectory);
        var index = 0;

        foreach (var artwork in artworks)
        {
            var prefix = $"Artwork[{index}] (Id='{artwork.Id}')";

            if (string.IsNullOrWhiteSpace(artwork.Id))
            {
                errors.Add($"{prefix}: Id is required.");
            }
            else if (!seenIds.Add(artwork.Id))
            {
                errors.Add($"{prefix}: Duplicate Id '{artwork.Id}'.");
            }

            if (artwork.PublishDate == default)
            {
                errors.Add($"{prefix}: PublishDate is required (format YYYY-MM-DD).");
            }
            else if (!seenDates.Add(artwork.PublishDate))
            {
                errors.Add($"{prefix}: Duplicate PublishDate '{artwork.PublishDate:yyyy-MM-dd}'.");
            }

            ValidateImageFile(prefix, artwork.ImageFile, fullImagesRoot, errors);
            ValidateQuiz($"{prefix}.AuthorQuiz", artwork.AuthorQuiz, errors);
            ValidateQuiz($"{prefix}.TitleQuiz", artwork.TitleQuiz, errors);

            index++;
        }

        return new ContentValidationResult(errors.Count == 0, errors);
    }

    private static void ValidateImageFile(
        string prefix,
        string imageFile,
        string fullImagesRoot,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(imageFile))
        {
            errors.Add($"{prefix}: ImageFile is required.");
            return;
        }

        var combinedPath = Path.GetFullPath(Path.Combine(fullImagesRoot, imageFile));
        if (!combinedPath.StartsWith(fullImagesRoot, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"{prefix}: ImageFile '{imageFile}' must reside inside '{fullImagesRoot}'.");
            return;
        }

        if (!File.Exists(combinedPath))
        {
            errors.Add($"{prefix}: Image file not found at '{combinedPath}'.");
        }
    }

    private static void ValidateQuiz(string prefix, QuizQuestion? quiz, List<string> errors)
    {
        if (quiz is null)
        {
            errors.Add($"{prefix}: Quiz object is required.");
            return;
        }

        if (string.IsNullOrWhiteSpace(quiz.Question))
        {
            errors.Add($"{prefix}: Question is required.");
        }
        else if (quiz.Question.Length > MaxQuestionLength)
        {
            errors.Add($"{prefix}: Question length ({quiz.Question.Length}) exceeds Telegram limit of {MaxQuestionLength}.");
        }

        if (quiz.Options is null || quiz.Options.Count < MinOptionsCount || quiz.Options.Count > MaxOptionsCount)
        {
            errors.Add($"{prefix}: Options must contain between {MinOptionsCount} and {MaxOptionsCount} items.");
        }
        else
        {
            for (var i = 0; i < quiz.Options.Count; i++)
            {
                var option = quiz.Options[i];
                if (string.IsNullOrWhiteSpace(option))
                {
                    errors.Add($"{prefix}.Options[{i}]: Option cannot be empty.");
                }
                else if (option.Length > MaxOptionLength)
                {
                    errors.Add($"{prefix}.Options[{i}]: Option length ({option.Length}) exceeds Telegram limit of {MaxOptionLength}.");
                }
            }

            if (quiz.CorrectOptionId < 0 || quiz.CorrectOptionId >= quiz.Options.Count)
            {
                errors.Add($"{prefix}: CorrectOptionId ({quiz.CorrectOptionId}) is out of range [0..{quiz.Options.Count - 1}].");
            }
        }

        if (quiz.Explanation is not null && quiz.Explanation.Length > MaxExplanationLength)
        {
            errors.Add($"{prefix}: Explanation length ({quiz.Explanation.Length}) exceeds limit of {MaxExplanationLength} characters.");
        }
    }
}
