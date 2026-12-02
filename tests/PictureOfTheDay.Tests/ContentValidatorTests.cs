using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Tests;

public sealed class ContentValidatorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"potd-test-{Guid.NewGuid():N}");

    public ContentValidatorTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Validate_ValidArtwork_ReturnsSuccess()
    {
        var imagePath = Path.Combine(_tempDir, "pic.png");
        File.WriteAllBytes(imagePath, [1, 2, 3]);

        var artwork = CreateValidArtwork("art-1", new DateOnly(2026, 12, 2), "pic.png");
        var result = ContentValidator.Validate([artwork], _tempDir);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_ExplanationExceeds200Chars_ReturnsError()
    {
        var imagePath = Path.Combine(_tempDir, "pic.png");
        File.WriteAllBytes(imagePath, [1, 2, 3]);

        var artwork = new Artwork
        {
            Id = "art-1",
            PublishDate = new DateOnly(2026, 12, 2),
            ImageFile = "pic.png",
            AuthorQuiz = new QuizQuestion
            {
                Question = "Кто автор?",
                Options = ["A", "B"],
                CorrectOptionId = 0,
                Explanation = new string('x', 201)
            },
            TitleQuiz = new QuizQuestion
            {
                Question = "Название?",
                Options = ["X", "Y"],
                CorrectOptionId = 1,
                Explanation = "OK"
            }
        };

        var result = ContentValidator.Validate([artwork], _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Explanation length (201)"));
    }

    [Fact]
    public void Validate_MissingImageFile_ReturnsError()
    {
        var artwork = CreateValidArtwork("art-1", new DateOnly(2026, 12, 2), "missing.png");
        var result = ContentValidator.Validate([artwork], _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Image file not found"));
    }

    [Fact]
    public void Validate_DuplicatePublishDate_ReturnsError()
    {
        var imagePath = Path.Combine(_tempDir, "pic.png");
        File.WriteAllBytes(imagePath, [1, 2, 3]);

        var a1 = CreateValidArtwork("art-1", new DateOnly(2026, 12, 2), "pic.png");
        var a2 = CreateValidArtwork("art-2", new DateOnly(2026, 12, 2), "pic.png");

        var result = ContentValidator.Validate([a1, a2], _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Duplicate PublishDate"));
    }

    [Fact]
    public void Validate_InvalidCorrectOptionId_ReturnsError()
    {
        var imagePath = Path.Combine(_tempDir, "pic.png");
        File.WriteAllBytes(imagePath, [1, 2, 3]);

        var artwork = new Artwork
        {
            Id = "art-1",
            PublishDate = new DateOnly(2026, 12, 2),
            ImageFile = "pic.png",
            AuthorQuiz = new QuizQuestion
            {
                Question = "Кто автор?",
                Options = ["A", "B"],
                CorrectOptionId = 5,
                Explanation = "OK"
            },
            TitleQuiz = new QuizQuestion
            {
                Question = "Название?",
                Options = ["X", "Y"],
                CorrectOptionId = 0,
                Explanation = "OK"
            }
        };

        var result = ContentValidator.Validate([artwork], _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("CorrectOptionId (5) is out of range"));
    }

    private static Artwork CreateValidArtwork(string id, DateOnly date, string imageFile) => new()
    {
        Id = id,
        PublishDate = date,
        ImageFile = imageFile,
        AuthorQuiz = new QuizQuestion
        {
            Question = "Кто автор?",
            Options = ["А", "Б"],
            CorrectOptionId = 0,
            Explanation = "Краткое пояснение."
        },
        TitleQuiz = new QuizQuestion
        {
            Question = "Как называется?",
            Options = ["В", "Г"],
            CorrectOptionId = 1,
            Explanation = "Краткое пояснение."
        }
    };
}
