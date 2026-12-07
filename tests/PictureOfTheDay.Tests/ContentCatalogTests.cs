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
    public void GetByDate_PrefersSimilarArtworksForTitleQuizAndVariesAcrossDates()
    {
        var similarArtworks = new[]
        {
            ("Впечатление. Восход солнца", "Клод Моне", 1872, new[] { "море", "парусная лодка", "небо", "восход" }),
            ("Скалы в Этрета", "Клод Моне", 1885, new[] { "море", "парусная лодка", "небо", "скала" }),
            ("Пляж в Трувиле", "Эжен Буден", 1865, new[] { "море", "небо", "парусная лодка", "пляж" }),
            ("Лодки в Аржантее", "Эдуард Мане", 1874, new[] { "парусная лодка", "небо", "вода" }),
            ("Регата в Молеси", "Альфред Сислей", 1874, new[] { "парусная лодка", "небо", "облако" }),
            ("Море в Сент-Мари", "Винсент ван Гог", 1888, new[] { "море", "парусная лодка", "небо" })
        };

        var distantArtworks = new[]
        {
            ("Ночной дозор", "Рембрандт", 1642, new[] { "мужчина", "шляпа", "ружьё" }),
            ("Девушка с жемчужной серёжкой", "Ян Вермеер", 1665, new[] { "женщина", "серьга", "тюрбан" }),
            ("Смеющийся кавалер", "Франс Халс", 1624, new[] { "мужчина", "кружево", "усы" }),
            ("Весёлая компания", "Ян Стен", 1663, new[] { "мужчина", "женщина", "бокал" }),
            ("Молочница", "Ян Вермеер", 1658, new[] { "женщина", "кувшин", "хлеб" })
        };

        var items = new List<DatasetItem>();
        var id = 1;

        foreach (var (title, author, year, depicts) in similarArtworks)
        {
            items.Add(CreateItem(id++, author, 1840, 1920, year, ["импрессионизм"], ["Франция"], title, ["маринистический жанр"], depicts));
        }

        foreach (var (title, author, year, depicts) in distantArtworks)
        {
            items.Add(CreateItem(id++, author, 1606, 1675, year, ["барокко"], ["Республика Соединённых провинций"], title, ["портрет"], depicts));
        }

        var jsonPath = Path.Combine(_tempDir, "dataset-similar-titles.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(items));

        var catalog = new ContentCatalog(jsonPath, _tempDir);
        var similarTitles = similarArtworks.Select(a => a.Item1).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var baseDate = new DateOnly(2026, 1, 1);
        var offset = (0 - (baseDate.DayNumber % items.Count) + items.Count) % items.Count;
        var targetDate = baseDate.AddDays(offset);

        var first = catalog.GetByDate(targetDate);
        var sameDay = catalog.GetByDate(targetDate);
        Assert.NotNull(first);
        Assert.NotNull(sameDay);
        Assert.Equal("1", first.Id);
        Assert.Equal(first.TitleQuiz.Options, sameDay.TitleQuiz.Options);

        var distinctOptionSets = new HashSet<string>(StringComparer.Ordinal);
        for (var cycle = 0; cycle < 10; cycle++)
        {
            var artwork = catalog.GetByDate(targetDate.AddDays(cycle * items.Count));
            Assert.NotNull(artwork);
            Assert.Equal("1", artwork.Id);
            Assert.Equal(4, artwork.TitleQuiz.Options.Count);
            Assert.Equal(4, artwork.TitleQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(artwork.TitleQuiz.Options, opt => Assert.Contains(opt, similarTitles));

            var sortedKey = string.Join("|", artwork.TitleQuiz.Options.OrderBy(o => o, StringComparer.Ordinal));
            distinctOptionSets.Add(sortedKey);
        }

        Assert.True(distinctOptionSets.Count > 1, "Expected different wrap-around dates to produce different title combinations.");
    }

    [Fact]
    public void GetByDate_DeduplicatesDuplicateTitlesInTitleQuiz()
    {
        var items = new[]
        {
            CreateItem(1, "Эдуард Мане", 1832, 1883, 1863, ["реализм"], ["Франция"], "Завтрак на траве", ["бытовой жанр"], ["женщина", "мужчина"]),
            CreateItem(2, "Клод Моне", 1840, 1926, 1865, ["импрессионизм"], ["Франция"], "Завтрак на траве", ["бытовой жанр"], ["женщина", "мужчина"]),
            CreateItem(3, "Жан Оноре Фрагонар", 1732, 1806, 1767, ["рококо"], ["Франция"], "Качели", ["галантная сцена"], ["женщина", "качели"]),
            CreateItem(4, "Пьер Огюст Ренуар", 1841, 1919, 1876, ["импрессионизм"], ["Франция"], "Качели", ["бытовой жанр"], ["женщина", "качели"]),
            CreateItem(5, "Клод Моне", 1840, 1926, 1872, ["импрессионизм"], ["Франция"], "Впечатление", ["пейзаж"], ["море"]),
            CreateItem(6, "Клод Моне", 1840, 1926, 1916, ["импрессионизм"], ["Франция"], "Кувшинки", ["пейзаж"], ["цветок"])
        };

        var jsonPath = Path.Combine(_tempDir, "dataset-dup-titles.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(items));

        var catalog = new ContentCatalog(jsonPath, _tempDir);
        var baseDate = new DateOnly(2026, 1, 1);
        var offset = (0 - (baseDate.DayNumber % items.Length) + items.Length) % items.Length;
        var artwork = catalog.GetByDate(baseDate.AddDays(offset));

        Assert.NotNull(artwork);
        Assert.Equal("1", artwork.Id);
        Assert.Equal(4, artwork.TitleQuiz.Options.Count);
        Assert.Equal(4, artwork.TitleQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("Завтрак на траве", artwork.TitleQuiz.Options);
    }

    [Fact]
    public void GetByDate_WeightsRareDepictsTagsHigherThanCommonOnes()
    {
        var items = new List<DatasetItem>
        {
            CreateItem(1, "Автор 1", 1850, 1900, 1880, ["реализм"], ["Франция"], "Скрипачка", ["портрет"], ["женщина", "скрипка"])
        };

        var violinTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Скрипачка" };
        for (var i = 2; i <= 11; i++)
        {
            var title = $"Скрипка {i}";
            violinTitles.Add(title);
            items.Add(CreateItem(i, $"Автор {i}", 1850, 1900, 1880, ["реализм"], ["Франция"], title, ["портрет"], ["скрипка"]));
        }

        for (var i = 12; i <= 36; i++)
        {
            items.Add(CreateItem(i, $"Автор {i}", 1850, 1900, 1880, ["реализм"], ["Франция"], $"Дама {i}", ["портрет"], ["женщина"]));
        }

        var jsonPath = Path.Combine(_tempDir, "dataset-idf.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(items));

        var catalog = new ContentCatalog(jsonPath, _tempDir);
        var baseDate = new DateOnly(2026, 1, 1);
        var offset = (0 - (baseDate.DayNumber % items.Count) + items.Count) % items.Count;
        var artwork = catalog.GetByDate(baseDate.AddDays(offset));

        Assert.NotNull(artwork);
        Assert.Equal("1", artwork.Id);
        Assert.All(artwork.TitleQuiz.Options, opt => Assert.Contains(opt, violinTitles));
    }

    [Fact]
    public void GetByDate_HandlesZeroScoreDisjointMetadata()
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
                Period = $"Эпоха {i}",
                Description = "Описание",
                File = rel,
                Movements = [$"Направление {i}"],
                Countries = [$"Страна {i}"],
                Genres = [$"Жанр {i}"],
                Depicts = [$"Объект {i}"]
            };
        }).ToArray();

        var jsonPath = Path.Combine(_tempDir, "dataset-disjoint.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(items));

        var catalog = new ContentCatalog(jsonPath, _tempDir);
        var artwork = catalog.GetByDate(new DateOnly(2026, 12, 6));

        Assert.NotNull(artwork);
        Assert.Equal(4, artwork.TitleQuiz.Options.Count);
        Assert.Equal(4, artwork.TitleQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.InRange(artwork.TitleQuiz.CorrectOptionId, 0, 3);
    }

    [Fact]
    public void GetByDate_MatchesSimilarDescriptionsWhenOtherMetadataIsDisjoint()
    {
        var items = new List<DatasetItem>();
        var matchingDescriptions = new[]
        {
            ("Сборщицы колосьев", "Три крестьянки в золотом поле собирают колосья пшеницы после жатвы урожая."),
            ("Жатва в полях", "Крестьянка работает в полем и полем неба, связывая колосья пшеницы в снопы."),
            ("Уборка урожая", "На горизонте видны стога сена и крестьянки, убирающие золотую пшеницу."),
            ("Крестьянский полдень", "Отдых крестьянок среди поля пшеницы в разгар летней жатвы.")
        };

        var id = 1;
        var matchingTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (title, desc) in matchingDescriptions)
        {
            matchingTitles.Add(title);
            items.Add(CreateItem(id, $"Автор {id}", 1800, 1870, 1850 + id, [$"Направление {id}"], [$"Страна {id}"], title, [$"Жанр {id}"], [], desc));
            id++;
        }

        for (; id <= 12; id++)
        {
            items.Add(CreateItem(id, $"Автор {id}", 1800, 1870, 1850 + id, [$"Направление {id}"], [$"Страна {id}"], $"Морской порт {id}", [$"Жанр {id}"], [], "Парусный корабль входит в бухту на закате среди высоких волн и скал."));
        }

        var jsonPath = Path.Combine(_tempDir, "dataset-desc.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(items));

        var catalog = new ContentCatalog(jsonPath, _tempDir);
        var baseDate = new DateOnly(2026, 1, 1);
        var offset = (0 - (baseDate.DayNumber % items.Count) + items.Count) % items.Count;
        var artwork = catalog.GetByDate(baseDate.AddDays(offset));

        Assert.NotNull(artwork);
        Assert.Equal("1", artwork.Id);
        Assert.All(artwork.TitleQuiz.Options, opt => Assert.Contains(opt, matchingTitles));
    }

    [Fact]
    public void GetByDate_WeightsRareGenresHigherThanCommonGenres()
    {
        var items = new List<DatasetItem>
        {
            CreateItem(1, "Автор 1", 1840, 1900, 1870, ["импрессионизм"], ["Франция"], "Буря на море", ["маринистический жанр", "бытовой жанр"], [])
        };

        var rareGenreTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Буря на море" };
        for (var i = 2; i <= 11; i++)
        {
            var title = $"Марина {i}";
            rareGenreTitles.Add(title);
            items.Add(CreateItem(i, $"Автор {i}", 1840, 1900, 1870, ["импрессионизм"], ["Франция"], title, ["маринистический жанр"], []));
        }

        for (var i = 12; i <= 36; i++)
        {
            items.Add(CreateItem(i, $"Автор {i}", 1840, 1900, 1870, ["импрессионизм"], ["Франция"], $"Сцена {i}", ["бытовой жанр"], []));
        }

        var jsonPath = Path.Combine(_tempDir, "dataset-genre-idf.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(items));

        var catalog = new ContentCatalog(jsonPath, _tempDir);
        var baseDate = new DateOnly(2026, 1, 1);
        var offset = (0 - (baseDate.DayNumber % items.Count) + items.Count) % items.Count;
        var artwork = catalog.GetByDate(baseDate.AddDays(offset));

        Assert.NotNull(artwork);
        Assert.Equal("1", artwork.Id);
        Assert.All(artwork.TitleQuiz.Options, opt => Assert.Contains(opt, rareGenreTitles));
    }

    [Fact]
    public void GetByDate_MatchesRelatedGenresViaSimilarGenreGroups()
    {
        var items = new List<DatasetItem>
        {
            CreateItem(1, "Автор 1", 1840, 1900, 1880, ["реализм"], ["Франция"], "Автопортрет мастера", ["автопортрет"], [], string.Empty)
        };

        var portraitTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Автопортрет мастера" };
        for (var i = 2; i <= 11; i++)
        {
            var title = $"Портрет {i}";
            portraitTitles.Add(title);
            items.Add(CreateItem(i, $"Автор {i}", 1840, 1900, 1880, ["реализм"], ["Франция"], title, ["портрет"], [], string.Empty));
        }

        for (var i = 12; i <= 20; i++)
        {
            items.Add(CreateItem(i, $"Автор {i}", 1840, 1900, 1880, ["реализм"], ["Франция"], $"Пейзаж {i}", ["пейзаж"], [], string.Empty));
        }

        var jsonPath = Path.Combine(_tempDir, "dataset-related-genres.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(items));

        var catalog = new ContentCatalog(jsonPath, _tempDir);
        var baseDate = new DateOnly(2026, 1, 1);
        var offset = (0 - (baseDate.DayNumber % items.Count) + items.Count) % items.Count;
        var artwork = catalog.GetByDate(baseDate.AddDays(offset));

        Assert.NotNull(artwork);
        Assert.Equal("1", artwork.Id);
        Assert.All(artwork.TitleQuiz.Options, opt => Assert.Contains(opt, portraitTitles));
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
            "countries": null,
            "genres": null,
            "depicts": null
          },
          {
            "id": 2,
            "title": "Картина 1",
            "author": "Автор А",
            "period": "XIX век",
            "description": "Описание 2",
            "file": "images/2.jpg",
            "movements": [null, "  "],
            "countries": [],
            "genres": [null, " "],
            "depicts": []
          },
          {
            "id": 3,
            "title": "Картина 3",
            "author": "Автор Б",
            "period": "XIX век",
            "description": "Описание 3",
            "file": "images/3.jpg",
            "movements": null,
            "countries": null,
            "genres": null,
            "depicts": [null, "  "]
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

        Assert.Equal(2, artwork.TitleQuiz.Options.Count);
        Assert.Equal(2, artwork.TitleQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.InRange(artwork.TitleQuiz.CorrectOptionId, 0, 1);
    }

    private DatasetItem CreateItem(
        int id,
        string author,
        int birthYear,
        int deathYear,
        int creationYear,
        string[] movements,
        string[] countries,
        string? title = null,
        string[]? genres = null,
        string[]? depicts = null,
        string? description = null)
    {
        var rel = $"images/{id}.jpg";
        File.WriteAllBytes(Path.Combine(_tempDir, "images", $"{id}.jpg"), [1, 2, 3]);
        return new DatasetItem
        {
            Id = id,
            Author = author,
            Title = title ?? $"Картина {id}",
            Period = "Test",
            Description = description ?? "Описание",
            File = rel,
            AuthorBirthYear = birthYear,
            AuthorDeathYear = deathYear,
            CreationYear = creationYear,
            Movements = movements,
            Countries = countries,
            Genres = genres ?? [],
            Depicts = depicts ?? []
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
