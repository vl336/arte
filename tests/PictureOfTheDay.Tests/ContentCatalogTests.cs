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

    private void WriteDatasetItems(IEnumerable<DatasetItem> items)
    {
        foreach (var item in items)
        {
            var stem = Path.GetFileNameWithoutExtension(item.File);
            File.WriteAllText(Path.Combine(_tempDir, $"{stem}.json"), JsonSerializer.Serialize(item));
        }
    }

    [Fact]
    public void BuildArtwork_IsDeterministicAndBuildsValidQuizzes()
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

        WriteDatasetItems(items);

        var catalog = new ContentCatalog(_tempDir);
        var item1 = catalog.GetItemById("1");
        var item2 = catalog.GetItemById("2");
        Assert.NotNull(item1);
        Assert.NotNull(item2);

        var day1 = new DateOnly(2026, 12, 2);
        var artDay1 = catalog.BuildArtwork(item1, day1);
        var artDay1Again = catalog.BuildArtwork(item1, day1);
        var artOther = catalog.BuildArtwork(item2, day1);

        Assert.NotNull(artDay1);
        Assert.NotNull(artDay1Again);
        Assert.NotNull(artOther);

        // Same item and day return identical artwork and quizzes
        Assert.Equal(artDay1.Id, artDay1Again.Id);
        Assert.Equal(artDay1.AuthorQuiz.Options, artDay1Again.AuthorQuiz.Options);
        Assert.Equal(artDay1.TitleQuiz.Options, artDay1Again.TitleQuiz.Options);

        // Different item yields a different artwork id
        Assert.NotEqual(artDay1.Id, artOther.Id);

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
    public void BuildArtwork_PrefersSimilarAuthorsAndVariesAcrossDates()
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

        WriteDatasetItems(items);
        var catalog = new ContentCatalog(_tempDir);
        var similarSet = similarAuthors.Select(a => a.Item1).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var targetDate = new DateOnly(2026, 1, 1);

        var first = catalog.BuildArtwork(targetItem, targetDate);
        var sameDay = catalog.BuildArtwork(targetItem, targetDate);
        Assert.Equal("1", first.Id);

        // Same day stays deterministic
        Assert.Equal(first.AuthorQuiz.Options, sameDay.AuthorQuiz.Options);

        // Across multiple dates for the same painting, all options come from similar authors
        // and different dates produce varied distractor sets.
        var distinctOptionSets = new HashSet<string>(StringComparer.Ordinal);
        for (var cycle = 0; cycle < 10; cycle++)
        {
            var artwork = catalog.BuildArtwork(targetItem, targetDate.AddDays(cycle));
            Assert.Equal("1", artwork.Id);
            Assert.Equal(4, artwork.AuthorQuiz.Options.Count);
            Assert.All(artwork.AuthorQuiz.Options, opt => Assert.Contains(opt, similarSet));

            var sortedKey = string.Join("|", artwork.AuthorQuiz.Options.OrderBy(o => o, StringComparer.Ordinal));
            distinctOptionSets.Add(sortedKey);
        }

        Assert.True(distinctOptionSets.Count > 1, "Expected different dates to produce different author combinations.");
    }

    [Fact]
    public void BuildArtwork_PrefersSimilarArtworksForTitleQuizAndVariesAcrossDates()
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

        WriteDatasetItems(items);
        var catalog = new ContentCatalog(_tempDir);
        var similarTitles = similarArtworks.Select(a => a.Item1).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var targetDate = new DateOnly(2026, 1, 1);

        var first = catalog.BuildArtwork(targetItem, targetDate);
        var sameDay = catalog.BuildArtwork(targetItem, targetDate);
        Assert.Equal("1", first.Id);
        Assert.Equal(first.TitleQuiz.Options, sameDay.TitleQuiz.Options);

        var distinctOptionSets = new HashSet<string>(StringComparer.Ordinal);
        for (var cycle = 0; cycle < 10; cycle++)
        {
            var artwork = catalog.BuildArtwork(targetItem, targetDate.AddDays(cycle));
            Assert.Equal("1", artwork.Id);
            Assert.Equal(4, artwork.TitleQuiz.Options.Count);
            Assert.Equal(4, artwork.TitleQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(artwork.TitleQuiz.Options, opt => Assert.Contains(opt, similarTitles));

            var sortedKey = string.Join("|", artwork.TitleQuiz.Options.OrderBy(o => o, StringComparer.Ordinal));
            distinctOptionSets.Add(sortedKey);
        }

        Assert.True(distinctOptionSets.Count > 1, "Expected different dates to produce different title combinations.");
    }

    [Fact]
    public void BuildArtwork_DeduplicatesDuplicateTitlesInTitleQuiz()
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

        WriteDatasetItems(items);
        var catalog = new ContentCatalog(_tempDir);
        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var artwork = catalog.BuildArtwork(targetItem, new DateOnly(2026, 1, 1));

        Assert.Equal("1", artwork.Id);
        Assert.Equal(4, artwork.TitleQuiz.Options.Count);
        Assert.Equal(4, artwork.TitleQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("Завтрак на траве", artwork.TitleQuiz.Options);
    }

    [Fact]
    public void BuildArtwork_WeightsRareDepictsTagsHigherThanCommonOnes()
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

        WriteDatasetItems(items);
        var catalog = new ContentCatalog(_tempDir);
        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var artwork = catalog.BuildArtwork(targetItem, new DateOnly(2026, 1, 1));

        Assert.Equal("1", artwork.Id);
        Assert.All(artwork.TitleQuiz.Options, opt => Assert.Contains(opt, violinTitles));
    }

    [Fact]
    public void BuildArtwork_HandlesZeroScoreDisjointMetadata()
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

        WriteDatasetItems(items);
        var catalog = new ContentCatalog(_tempDir);
        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var artwork = catalog.BuildArtwork(targetItem, new DateOnly(2026, 12, 6));

        Assert.Equal(4, artwork.TitleQuiz.Options.Count);
        Assert.Equal(4, artwork.TitleQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.InRange(artwork.TitleQuiz.CorrectOptionId, 0, 3);
    }

    [Fact]
    public void BuildArtwork_MatchesSimilarDescriptionsWhenOtherMetadataIsDisjoint()
    {
        var items = new List<DatasetItem>();
        var matchingDescriptions = new[]
        {
            ("Сборщицы колосьев", "Три крестьянки в золотом поле собирают колосья пшеницы после жатвы урожая."),
            ("Жатва в полях", "Крестьянка работает в поле под небом и связывает колосья пшеницы в снопы."),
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

        WriteDatasetItems(items);
        var catalog = new ContentCatalog(_tempDir);
        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var artwork = catalog.BuildArtwork(targetItem, new DateOnly(2026, 1, 1));

        Assert.Equal("1", artwork.Id);
        Assert.All(artwork.TitleQuiz.Options, opt => Assert.Contains(opt, matchingTitles));
    }

    [Fact]
    public void BuildArtwork_WeightsRareGenresHigherThanCommonGenres()
    {
        var items = new List<DatasetItem>
        {
            CreateItem(1, "Автор 1", 1840, 1900, 1870, ["импрессионизм"], ["Франция"], "Аллегория весны", ["аллегория", "бытовой жанр"], [])
        };

        var rareGenreTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Аллегория весны" };
        for (var i = 2; i <= 11; i++)
        {
            var title = $"Аллегория {i}";
            rareGenreTitles.Add(title);
            items.Add(CreateItem(i, $"Автор {i}", 1840, 1900, 1870, ["импрессионизм"], ["Франция"], title, ["аллегория"], []));
        }

        for (var i = 12; i <= 36; i++)
        {
            items.Add(CreateItem(i, $"Автор {i}", 1840, 1900, 1870, ["импрессионизм"], ["Франция"], $"Сцена {i}", ["бытовой жанр"], []));
        }

        WriteDatasetItems(items);
        var catalog = new ContentCatalog(_tempDir);
        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var artwork = catalog.BuildArtwork(targetItem, new DateOnly(2026, 1, 1));

        Assert.Equal("1", artwork.Id);
        Assert.All(artwork.TitleQuiz.Options, opt => Assert.Contains(opt, rareGenreTitles));
    }

    [Fact]
    public void BuildArtwork_MatchesRelatedGenresViaSimilarGenreGroups()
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

        WriteDatasetItems(items);
        var catalog = new ContentCatalog(_tempDir);
        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var artwork = catalog.BuildArtwork(targetItem, new DateOnly(2026, 1, 1));

        Assert.Equal("1", artwork.Id);
        Assert.All(artwork.TitleQuiz.Options, opt => Assert.Contains(opt, portraitTitles));
    }

    [Fact]
    public void BuildArtwork_HandlesFewerThanFourAuthorsAndNullMetadataCollections()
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

        using var doc = JsonDocument.Parse(json);
        var idx = 1;
        foreach (var element in doc.RootElement.EnumerateArray())
        {
            File.WriteAllText(Path.Combine(_tempDir, $"nulls-{idx++}.json"), element.GetRawText());
        }

        var catalog = new ContentCatalog(_tempDir);
        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var artwork = catalog.BuildArtwork(targetItem, new DateOnly(2026, 12, 6));

        Assert.Equal(2, artwork.AuthorQuiz.Options.Count);
        Assert.Equal(2, artwork.AuthorQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.InRange(artwork.AuthorQuiz.CorrectOptionId, 0, 1);

        Assert.Equal(2, artwork.TitleQuiz.Options.Count);
        Assert.Equal(2, artwork.TitleQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.InRange(artwork.TitleQuiz.CorrectOptionId, 0, 1);
    }

    [Fact]
    public void BuildArtwork_UsesCuratedAlternativeTitlesAndVariesAcrossDates()
    {
        var alternatives = new[]
        {
            "Утренний туман над лесом",
            "Сосны на рассвете",
            "Пробуждение чащи",
            "Медведи в сосновом бору",
            "Лесная глушь утром",
            "Заря в старом лесу"
        };

        var items = new[]
        {
            CreateItem(1, "Иван Шишкин", 1832, 1898, 1889, ["реализм"], ["Россия"],
                title: "Утро в сосновом лесу", alternativeTitles: alternatives),
            CreateItem(2, "Алексей Саврасов", 1830, 1897, 1871, ["реализм"], ["Россия"], title: "Грачи прилетели"),
            CreateItem(3, "Исаак Левитан", 1860, 1900, 1894, ["реализм"], ["Россия"], title: "Над вечным покоем"),
            CreateItem(4, "Василий Поленов", 1844, 1927, 1878, ["реализм"], ["Россия"], title: "Московский дворик")
        };

        var jsonPath = WriteDataset(items);
        var catalog = new ContentCatalog(_tempDir);

        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var startDate = new DateOnly(2026, 12, 1);

        var distinctOptionSets = new HashSet<string>(StringComparer.Ordinal);
        for (var cycle = 0; cycle < 10; cycle++)
        {
            var date = startDate.AddDays(cycle);
            var artwork = catalog.BuildArtwork(targetItem, date);
            Assert.Equal("1", artwork.Id);
            Assert.Equal(4, artwork.TitleQuiz.Options.Count);
            Assert.Equal("Утро в сосновом лесу", artwork.TitleQuiz.Options[artwork.TitleQuiz.CorrectOptionId]);

            var distractors = artwork.TitleQuiz.Options
                .Where((_, idx) => idx != artwork.TitleQuiz.CorrectOptionId)
                .ToList();
            Assert.Equal(3, distractors.Count);
            Assert.All(distractors, d => Assert.Contains(d, alternatives));

            distinctOptionSets.Add(string.Join("|", distractors.OrderBy(d => d, StringComparer.Ordinal)));
        }

        Assert.True(distinctOptionSets.Count > 1, "Expected 6 alternative titles to produce varying distractor subsets across dates.");
    }

    [Fact]
    public void BuildArtwork_PartialAlternativeTitles_FallsBackToSimilarityForRemainingOptions()
    {
        var alternatives = new[]
        {
            "Портрет знатной дамы",
            "Женщина на фоне пейзажа"
        };

        var items = new[]
        {
            CreateItem(1, "Леонардо да Винчи", 1452, 1519, 1503, ["Высокое Возрождение"], ["Италия"],
                title: "Мона Лиза", wikiTitle: "Джоконда", alternativeTitles: alternatives),
            CreateItem(2, "Рафаэль Санти", 1483, 1520, 1506, ["Высокое Возрождение"], ["Италия"], title: "Мадонна с щеглом"),
            CreateItem(3, "Сандро Боттичелли", 1445, 1510, 1485, ["Раннее Возрождение"], ["Италия"], title: "Рождение Венеры"),
            CreateItem(4, "Ян Вермеер", 1632, 1675, 1665, ["барокко"], ["Нидерланды"], title: "Девушка с жемчужной серёжкой")
        };

        var jsonPath = WriteDataset(items);
        var catalog = new ContentCatalog(_tempDir);

        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var artwork = catalog.BuildArtwork(targetItem, new DateOnly(2026, 12, 1));
        Assert.Equal("1", artwork.Id);
        Assert.Equal(4, artwork.TitleQuiz.Options.Count);
        Assert.Equal(4, artwork.TitleQuiz.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("Портрет знатной дамы", artwork.TitleQuiz.Options);
        Assert.Contains("Женщина на фоне пейзажа", artwork.TitleQuiz.Options);
        Assert.DoesNotContain("Джоконда", artwork.TitleQuiz.Options);
    }

    [Fact]
    public void BuildArtwork_TitleSimilarity_ExcludesTargetWikiTitle()
    {
        var items = new[]
        {
            CreateItem(1, "Леонардо да Винчи", 1452, 1519, 1503, ["Высокое Возрождение"], ["Италия"],
                title: "Мона Лиза", wikiTitle: "Джоконда", genres: ["портрет"], depicts: ["женщина"]),
            CreateItem(2, "Неизвестный мастер", 1500, 1560, 1520, ["Высокое Возрождение"], ["Италия"],
                title: "Джоконда", genres: ["портрет"], depicts: ["женщина"]),
            CreateItem(3, "Рафаэль Санти", 1483, 1520, 1506, ["Высокое Возрождение"], ["Италия"],
                title: "Мадонна с щеглом", genres: ["портрет"], depicts: ["мадонна"]),
            CreateItem(4, "Сандро Боттичелли", 1445, 1510, 1485, ["Раннее Возрождение"], ["Италия"],
                title: "Рождение Венеры", genres: ["мифология"], depicts: ["венера"]),
            CreateItem(5, "Тициан", 1488, 1576, 1538, ["Высокое Возрождение"], ["Италия"],
                title: "Венера Урбинская", genres: ["портрет"], depicts: ["женщина"])
        };

        var jsonPath = WriteDataset(items);
        var catalog = new ContentCatalog(_tempDir);

        var targetItem = catalog.GetItemById("1");
        Assert.NotNull(targetItem);
        var artwork = catalog.BuildArtwork(targetItem, new DateOnly(2026, 12, 1));
        Assert.Equal("1", artwork.Id);
        Assert.Equal(4, artwork.TitleQuiz.Options.Count);
        Assert.DoesNotContain("Джоконда", artwork.TitleQuiz.Options);
    }

    [Fact]
    public void ProductionDataset_AllItemsHaveValidAlternativeTitles()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? repoRoot = null;
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "dataset", "paintings")))
            {
                repoRoot = dir.FullName;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(repoRoot);
        var datasetDir = Path.Combine(repoRoot, "dataset", "paintings");

        var validation = ContentValidator.ValidateFromDirectory(datasetDir, out var items);
        Assert.True(validation.IsValid, string.Join(Environment.NewLine, validation.Errors));
        Assert.NotEmpty(items);

        foreach (var item in items)
        {
            Assert.Equal(6, item.AlternativeTitles.Count);
            Assert.All(item.AlternativeTitles, alt =>
            {
                Assert.False(string.IsNullOrWhiteSpace(alt));
                Assert.InRange(alt.Trim().Length, 1, ContentValidator.MaxOptionLength);
                Assert.NotEqual(item.Title.Trim(), alt.Trim(), StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(item.WikiTitle))
                {
                    Assert.NotEqual(item.WikiTitle.Trim(), alt.Trim(), StringComparer.OrdinalIgnoreCase);
                }
            });
            Assert.Equal(6, item.AlternativeTitles.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }

    private string WriteDataset(DatasetItem[] items)
    {
        WriteDatasetItems(items);
        return _tempDir;
    }

    [Fact]
    public void ValidateFromDirectories_SupportsMultipleDatasetsAndEmptyDirectory()
    {
        var dirA = Path.Combine(_tempDir, "a");
        var dirB = Path.Combine(_tempDir, "b");
        var dirEmpty = Path.Combine(_tempDir, "placeholder");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        Directory.CreateDirectory(dirEmpty);

        File.WriteAllBytes(Path.Combine(dirA, "001.jpg"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(dirA, "001.json"), JsonSerializer.Serialize(new DatasetItem
        {
            Id = 1, Title = "Картина 1", Author = "Автор 1", File = "001.jpg"
        }));

        File.WriteAllBytes(Path.Combine(dirB, "002.jpg"), [4, 5, 6]);
        File.WriteAllText(Path.Combine(dirB, "002.json"), JsonSerializer.Serialize(new DatasetItem
        {
            Id = 2, Title = "Картина 2", Author = "Автор 2", File = "002.jpg"
        }));

        var catalog = new ContentCatalog([dirA, dirEmpty, dirB]);
        var day0 = DateOnly.FromDayNumber(0);
        var day1 = DateOnly.FromDayNumber(1);
        var item1 = catalog.GetItemById("1");
        var item2 = catalog.GetItemById("2");

        Assert.NotNull(item1);
        Assert.NotNull(item2);

        var art1 = catalog.BuildArtwork(item1, day0);
        var art2 = catalog.BuildArtwork(item2, day1);

        Assert.Equal("1", art1.Id);
        Assert.Equal("2", art2.Id);
        Assert.Equal(Path.GetFullPath(Path.Combine(dirA, "001.jpg")), catalog.GetImagePath(art1));
        Assert.Equal(Path.GetFullPath(Path.Combine(dirB, "002.jpg")), catalog.GetImagePath(art2));
    }

    [Fact]
    public void ValidateFromDirectories_RejectsDuplicateIdAcrossDatasets()
    {
        var dirA = Path.Combine(_tempDir, "dupA");
        var dirB = Path.Combine(_tempDir, "dupB");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);

        File.WriteAllBytes(Path.Combine(dirA, "001.jpg"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(dirA, "001.json"), JsonSerializer.Serialize(new DatasetItem
        {
            Id = 1, Title = "Картина 1", Author = "Автор 1", File = "001.jpg"
        }));

        File.WriteAllBytes(Path.Combine(dirB, "001.jpg"), [4, 5, 6]);
        File.WriteAllText(Path.Combine(dirB, "001.json"), JsonSerializer.Serialize(new DatasetItem
        {
            Id = 1, Title = "Картина 2", Author = "Автор 2", File = "001.jpg"
        }));

        var result = ContentValidator.ValidateFromDirectories([dirA, dirB], out _, out _);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Duplicate Id 1"));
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
        string? description = null,
        string? wikiTitle = null,
        string[]? alternativeTitles = null)
    {
        var rel = $"images/{id}.jpg";
        File.WriteAllBytes(Path.Combine(_tempDir, "images", $"{id}.jpg"), [1, 2, 3]);
        return new DatasetItem
        {
            Id = id,
            Author = author,
            Title = title ?? $"Картина {id}",
            WikiTitle = wikiTitle,
            Period = "Test",
            Description = description ?? "Описание",
            File = rel,
            AuthorBirthYear = birthYear,
            AuthorDeathYear = deathYear,
            CreationYear = creationYear,
            Movements = movements,
            Countries = countries,
            Genres = genres ?? [],
            Depicts = depicts ?? [],
            AlternativeTitles = alternativeTitles ?? []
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
        Assert.Contains("<a href=\"https://ru.wikipedia.org/wiki/Impression\">Картина в Википедии</a>", formattedFull);
        Assert.Contains("<a href=\"https://ru.wikipedia.org/wiki/Monet\">Автор в Википедии</a>", formattedFull);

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

    [Fact]
    public void ArtworkDescriptionFormatter_EscapesHtmlAndPreservesWikiLinksWhenTruncated()
    {
        var item = new DatasetItem
        {
            Id = 4,
            Title = "A & B <Test>",
            Author = "Художник & Ко",
            Description = new string('Б', 4500) + " <script>alert(1)</script>",
            WikiUrl = "https://en.wikipedia.org/wiki/Test?a=1&b=\"2\"",
            AuthorWikiUrl = "https://en.wikipedia.org/wiki/Author"
        };

        var formatted = ArtworkDescriptionFormatter.Format(item);

        Assert.True(formatted.Length <= ArtworkDescriptionFormatter.MaxTelegramMessageLength);
        Assert.Contains("«A &amp; B &lt;Test&gt;»", formatted);
        Assert.Contains("Автор: Художник &amp; Ко", formatted);
        Assert.Contains("<a href=\"https://en.wikipedia.org/wiki/Test?a=1&amp;b=&quot;2&quot;\">Картина в Википедии</a>", formatted);
        Assert.Contains("<a href=\"https://en.wikipedia.org/wiki/Author\">Автор в Википедии</a>", formatted);
        Assert.Contains("…", formatted);
        Assert.DoesNotContain("<script>", formatted);
    }

    [Fact]
    public void ArtworkDescriptionFormatter_HandlesEdgeCaseTruncationAndInvalidUrls()
    {
        // Truncation landing inside an HTML entity (&amp;) or surrogate pair must not throw or leave broken entities
        var entityBoundaryItem = new DatasetItem
        {
            Id = 5,
            Title = "Картина",
            Author = "Автор",
            Description = string.Concat(Enumerable.Repeat("А&", 2100)),
            WikiUrl = "https://ru.wikipedia.org/wiki/Art"
        };

        var formattedEntity = ArtworkDescriptionFormatter.Format(entityBoundaryItem);
        Assert.True(formattedEntity.Length <= ArtworkDescriptionFormatter.MaxTelegramMessageLength);
        Assert.DoesNotContain("&amp…", formattedEntity);
        Assert.DoesNotContain("&am…", formattedEntity);
        Assert.DoesNotContain("&a…", formattedEntity);
        Assert.Contains("<a href=\"https://ru.wikipedia.org/wiki/Art\">Картина в Википедии</a>", formattedEntity);

        // Fallback when header + wikiSection exceeds MaxTelegramMessageLength must not split <a> tags
        var hugeHeaderItem = new DatasetItem
        {
            Id = 6,
            Title = new string('Ш', 4090),
            Author = "Автор",
            Description = "Описание",
            WikiUrl = "https://ru.wikipedia.org/wiki/Art"
        };

        var formattedHuge = ArtworkDescriptionFormatter.Format(hugeHeaderItem);
        Assert.Equal(ArtworkDescriptionFormatter.MaxTelegramMessageLength, formattedHuge.Length);
        Assert.EndsWith("…", formattedHuge);
        Assert.DoesNotContain("<a href=", formattedHuge);

        // Non-http/https URLs must not be emitted as clickable links
        var invalidUrlItem = new DatasetItem
        {
            Id = 7,
            Title = "Тест",
            Author = "Автор",
            WikiUrl = "javascript:alert(1)",
            AuthorWikiUrl = "ftp://example.com/author"
        };

        var formattedInvalidUrl = ArtworkDescriptionFormatter.Format(invalidUrlItem);
        Assert.DoesNotContain("<a href=", formattedInvalidUrl);
    }

    [Fact]
    public void ContentOptions_GetEffectiveDatasets_ReturnsConfiguredOrFallsBackToDatasetDirectory()
    {
        var defaultOptions = new ContentOptions { DatasetDirectory = "/custom/paintings" };
        var fallback = defaultOptions.GetEffectiveDatasets();
        Assert.Single(fallback);
        Assert.Equal("/custom/paintings", fallback[DatasetNames.Paintings]);

        var configuredOptions = new ContentOptions
        {
            DatasetDirectory = "/ignored",
            Datasets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["paintings"] = "/ds/paintings",
                ["theme"] = "/ds/theme"
            }
        };
        var configured = configuredOptions.GetEffectiveDatasets();
        Assert.Equal(2, configured.Count);
        Assert.Equal("/ds/paintings", configured["paintings"]);
        Assert.Equal("/ds/theme", configured["theme"]);
    }
}
