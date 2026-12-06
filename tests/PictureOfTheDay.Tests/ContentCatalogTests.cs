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

        Assert.Equal(4, artDay1.TitleQuiz.Options.Count);
        Assert.Equal(4, artDay1.TitleQuiz.Options.Distinct().Count());
        Assert.InRange(artDay1.TitleQuiz.CorrectOptionId, 0, 3);

        var itemById = catalog.GetItemById(artDay1.Id);
        Assert.NotNull(itemById);
        Assert.Null(catalog.GetItemById("non-existent-id"));

        Assert.True(File.Exists(catalog.GetImagePath(artDay1)));
    }

    [Fact]
    public void ArtworkDescriptionFormatter_IncludesAvailableMetadataAndHandlesMissingFields()
    {
        var fullItem = new DatasetItem
        {
            Id = 1,
            Title = "Впечатление. Восход солнца",
            Author = "Клод Моне",
            Period = "XIX век · Импрессионизм",
            Description = "Картина, давшая название импрессионизму.",
            CreationYear = 1872,
            AuthorBirthYear = 1840,
            AuthorDeathYear = 1926,
            Movements = ["импрессионизм"],
            Countries = ["Франция"]
        };

        var formattedFull = ArtworkDescriptionFormatter.Format(fullItem);
        Assert.Contains("«Впечатление. Восход солнца» (1872)", formattedFull);
        Assert.Contains("Автор: Клод Моне (1840–1926)", formattedFull);
        Assert.Contains("Страна: Франция", formattedFull);
        Assert.Contains("Направление: импрессионизм", formattedFull);
        Assert.Contains("Картина, давшая название импрессионизму.", formattedFull);

        var minimalItem = new DatasetItem
        {
            Id = 2,
            Title = "Без названия",
            Author = "Неизвестный художник",
            Period = "XVIII век",
            Description = string.Empty
        };

        var formattedMinimal = ArtworkDescriptionFormatter.Format(minimalItem);
        Assert.Contains("«Без названия»", formattedMinimal);
        Assert.Contains("Автор: Неизвестный художник", formattedMinimal);
        Assert.Contains("Период: XVIII век", formattedMinimal);
        Assert.DoesNotContain("Страна:", formattedMinimal);

        var partialYearsAndNullLists = new DatasetItem
        {
            Id = 3,
            Title = "Античная фреска",
            Author = "Мастер",
            CreationYear = -450,
            AuthorBirthYear = -500,
            AuthorDeathYear = null,
            Countries = null!,
            Movements = null!,
            Description = new string('А', 5000)
        };

        var formattedBc = ArtworkDescriptionFormatter.Format(partialYearsAndNullLists);
        Assert.Contains("«Античная фреска» (450 до н. э.)", formattedBc);
        Assert.Contains("Автор: Мастер (род. 500 до н. э.)", formattedBc);
        Assert.Equal(ArtworkDescriptionFormatter.MaxTelegramMessageLength, formattedBc.Length);
        Assert.EndsWith("…", formattedBc);
    }
}
