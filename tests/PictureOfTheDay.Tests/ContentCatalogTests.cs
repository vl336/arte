using System.Text.Json;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Tests;

public sealed class ContentCatalogTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"potd-catalog-{Guid.NewGuid():N}");

    public ContentCatalogTests()
    {
        Directory.CreateDirectory(Path.Combine(_tempDir, "images"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void GetByDate_CyclesDeterministicallyAndBuildsValidQuizzes()
    {
        var items = Enumerable.Range(1, 5).Select(i =>
        {
            var rel = $"images/{i}.jpg";
            File.WriteAllBytes(Path.Combine(_tempDir, "images", $"{i}.jpg"), [1, 2, 3]);
            return new DatasetItem
            {
                Id = i,
                Author = $"Автор {i}",
                Title = $"Картина {i}",
                Period = "XIX век",
                Description = new string('о', 250),
                File = rel
            };
        }).ToArray();

        var jsonPath = Path.Combine(_tempDir, "dataset.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(items));

        var catalog = new ContentCatalog(jsonPath, _tempDir);

        var day1 = new DateOnly(2026, 12, 2);
        var artDay1 = catalog.GetByDate(day1);
        var artDay1Again = catalog.GetByDate(day1);
        var artDay2 = catalog.GetByDate(day1.AddDays(1));
        var artDay6 = catalog.GetByDate(day1.AddDays(5));

        Assert.NotNull(artDay1);
        Assert.NotNull(artDay1Again);
        Assert.NotNull(artDay2);
        Assert.NotNull(artDay6);

        // Same day returns identical artwork and quizzes
        Assert.Equal(artDay1.Id, artDay1Again.Id);
        Assert.Equal(artDay1.AuthorQuiz.Options, artDay1Again.AuthorQuiz.Options);
        Assert.Equal(artDay1.TitleQuiz.Options, artDay1Again.TitleQuiz.Options);

        // Next day returns a different artwork; day + 5 wraps around to same item
        Assert.NotEqual(artDay1.Id, artDay2.Id);
        Assert.Equal(artDay1.Id, artDay6.Id);

        // Quiz structure and constraints
        Assert.Equal(4, artDay1.AuthorQuiz.Options.Count);
        Assert.Equal(4, artDay1.AuthorQuiz.Options.Distinct().Count());
        Assert.InRange(artDay1.AuthorQuiz.CorrectOptionId, 0, 3);
        Assert.True((artDay1.AuthorQuiz.Explanation?.Length ?? 0) <= ContentValidator.MaxExplanationLength);

        Assert.Equal(4, artDay1.TitleQuiz.Options.Count);
        Assert.Equal(4, artDay1.TitleQuiz.Options.Distinct().Count());
        Assert.InRange(artDay1.TitleQuiz.CorrectOptionId, 0, 3);
        Assert.True((artDay1.TitleQuiz.Explanation?.Length ?? 0) <= ContentValidator.MaxExplanationLength);

        Assert.True(File.Exists(catalog.GetImagePath(artDay1)));
    }
}
