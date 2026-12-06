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
    public void GetByDate_PrefersSimilarAuthorsAndVariesAcrossDates()
    {
        var similarAuthors = new[]
        {
            ("Клод Моне", 1840, 1926, 1872),
            ("Пьер Огюст Ренуар", 1841, 1919, 1876),
            ("Эдгар Дега", 1834, 1917, 1874),
            ("Камиль Писсарро", 1830, 1903, 1873),
            ("Берта Моризо", 1841, 1895, 1872),
            ("Альфред Сислей", 1839, 1899, 1874)
        };

        var distantAuthors = new[]
        {
            ("Рембрандт", 1606, 1669, 1642),
            ("Ян Вермеер", 1632, 1675, 1665),
            ("Франс Халс", 1582, 1666, 1624),
            ("Ян Стен", 1626, 1679, 1663),
            ("Питер де Хох", 1629, 1684, 1658)
        };

        var items = new List<DatasetItem>();
        var id = 1;

        foreach (var (author, birth, death, created) in similarAuthors)
        {
            items.Add(CreateItem(id++, author, birth, death, created, ["импрессионизм"], ["Франция"]));
        }

        foreach (var (author, birth, death, created) in distantAuthors)
        {
            items.Add(CreateItem(id++, author, birth, death, created, ["барокко"], ["Республика Соединённых провинций"]));
        }

        var jsonPath = Path.Combine(_tempDir, "dataset-similar.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(items));

        var catalog = new ContentCatalog(jsonPath, _tempDir);
        var similarSet = similarAuthors.Select(a => a.Item1).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Find a date that lands on Id=1 ("Клод Моне")
        var baseDate = new DateOnly(2026, 1, 1);
        var offset = (0 - (baseDate.DayNumber % items.Count) + items.Count) % items.Count;
        var targetDate = baseDate.AddDays(offset);

        var first = catalog.GetByDate(targetDate);
        var sameDay = catalog.GetByDate(targetDate);
        Assert.NotNull(first);
        Assert.NotNull(sameDay);
        Assert.Equal("1", first.Id);

        // Same day stays deterministic
        Assert.Equal(first.AuthorQuiz.Options, sameDay.AuthorQuiz.Options);

        // Across multiple wrap-around dates for the same painting, all options come from similar authors
        // and different dates produce varied distractor sets.
        var distinctOptionSets = new HashSet<string>(StringComparer.Ordinal);
        for (var cycle = 0; cycle < 10; cycle++)
        {
            var artwork = catalog.GetByDate(targetDate.AddDays(cycle * items.Count));
            Assert.NotNull(artwork);
            Assert.Equal("1", artwork.Id);
            Assert.Equal(4, artwork.AuthorQuiz.Options.Count);
            Assert.All(artwork.AuthorQuiz.Options, opt => Assert.Contains(opt, similarSet));

            var sortedKey = string.Join("|", artwork.AuthorQuiz.Options.OrderBy(o => o, StringComparer.Ordinal));
            distinctOptionSets.Add(sortedKey);
        }

        Assert.True(distinctOptionSets.Count > 1, "Expected different wrap-around dates to produce different author combinations.");
    }

    [Fact]
    public void GetByDate_HandlesFewerThanFourAuthorsAndNullMetadataCollections()
    {
        File.WriteAllBytes(Path.Combine(_tempDir, "images", "1.jpg"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(_tempDir, "images", "2.jpg"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(_tempDir, "images", "3.jpg"), [1, 2, 3]);

        const string json = """
        [
          {
            "id": 1,
            "title": "Картина 1",
            "author": "Автор А",
            "period": "XIX век",
            "description": "Описание 1",
            "file": "images/1.jpg",
            "movements": null,
            "countries": null
          },
          {
            "id": 2,
            "title": "Картина 2",
            "author": "Автор А",
            "period": "XIX век",
            "description": "Описание 2",
            "file": "images/2.jpg",
            "movements": [null, "  "],
            "countries": []
          },
          {
            "id": 3,
            "title": "Картина 3",
            "author": "Автор Б",
            "period": "XIX век",
            "description": "Описание 3",
            "file": "images/3.jpg",
            "movements": null,
            "countries": null
          }
        ]
        """;

        var jsonPath = Path.Combine(_tempDir, "dataset-nulls.json");
        File.WriteAllText(jsonPath, json);

        var catalog = new ContentCatalog(jsonPath, _tempDir);
        var artwork = catalog.GetByDate(new DateOnly(2026, 12, 6));

        Assert.NotNull(artwork);
        Assert.Equal(2, artwork.AuthorQuiz.Options.Count);
        Assert.Equal(2, artwork.AuthorQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.InRange(artwork.AuthorQuiz.CorrectOptionId, 0, 1);
    }

    private DatasetItem CreateItem(
        int id,
        string author,
        int birthYear,
        int deathYear,
        int creationYear,
        string[] movements,
        string[] countries)
    {
        var rel = $"images/{id}.jpg";
        File.WriteAllBytes(Path.Combine(_tempDir, "images", $"{id}.jpg"), [1, 2, 3]);
        return new DatasetItem
        {
            Id = id,
            Author = author,
            Title = $"Картина {id}",
            Period = "Test",
            Description = "Описание",
            File = rel,
            AuthorBirthYear = birthYear,
            AuthorDeathYear = deathYear,
            CreationYear = creationYear,
            Movements = movements,
            Countries = countries
        };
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
            Countries = ["Франция"],
            WikiUrl = "https://ru.wikipedia.org/wiki/Impression",
            AuthorWikiUrl = "https://ru.wikipedia.org/wiki/Monet"
        };

        var formattedFull = ArtworkDescriptionFormatter.Format(fullItem);
        Assert.Contains("«Впечатление. Восход солнца» (1872)", formattedFull);
        Assert.Contains("Автор: Клод Моне (1840–1926)", formattedFull);
        Assert.Contains("Страна: Франция", formattedFull);
        Assert.Contains("Направление: импрессионизм", formattedFull);
        Assert.Contains("Картина, давшая название импрессионизму.", formattedFull);
        Assert.Contains("Картина в Википедии: https://ru.wikipedia.org/wiki/Impression", formattedFull);
        Assert.Contains("Автор в Википедии: https://ru.wikipedia.org/wiki/Monet", formattedFull);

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
