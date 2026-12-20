using System.Text.Json;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Tests;

public sealed class DailySchedulePlannerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _paintingsDir;
    private readonly string _themesDir;

    public DailySchedulePlannerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"potd-schedule-tests-{Guid.NewGuid():N}");
        _paintingsDir = Path.Combine(_tempDir, "paintings");
        _themesDir = Path.Combine(_tempDir, "themes");
        Directory.CreateDirectory(_paintingsDir);
        Directory.CreateDirectory(_themesDir);

        WriteArtwork(_paintingsDir, 1, "Впечатление. Восход солнца", "Клод Моне", "01.jpg");
        WriteArtwork(_paintingsDir, 2, "Звёздная ночь", "Винсент Ван Гог", "02.jpg", preMessage: "Картина с собственным пре-сообщением");
        WriteArtwork(_paintingsDir, 3, "Девушка с жемчужной серёжкой", "Ян Вермеер", "03.jpg");
        WriteArtwork(_paintingsDir, 4, "Рождение Венеры", "Сандро Боттичелли", "04.jpg");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void GetPlanForDate_ThematicPeriodOverridesDefaultAndReturnsDayPreMessage()
    {
        var themeDir = WriteThemePeriod("2027_02_impressionism", new
        {
            id = "2027-02-impressionism",
            title = "Неделя импрессионизма",
            startDate = "2027-02-01",
            endDate = "2027-02-02",
            days = new object[]
            {
                new
                {
                    date = "2027-02-01",
                    picture = new { dataset = "paintings", id = 1, title = "Впечатление. Восход солнца" },
                    preMessage = new { text = "<b>День 1!</b> Начинаем неделю." }
                },
                new
                {
                    date = "2027-02-02",
                    picture = new { dataset = "paintings", id = 2, title = "Звёздная ночь" }
                }
            }
        });

        var catalog = new ContentCatalog(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["paintings"] = _paintingsDir,
            ["2027_02_impressionism"] = themeDir
        });
        var planner = new DailySchedulePlanner(catalog);

        var day1 = planner.GetPlanForDate(new DateOnly(2027, 2, 1));
        Assert.NotNull(day1);
        Assert.Equal("1", day1.Artwork.Id);
        Assert.Equal("<b>День 1!</b> Начинаем неделю.", day1.PreMessageText);

        // Day 2 has no day-level preMessage, so it inherits the artwork's own pre_message
        var day2 = planner.GetPlanForDate(new DateOnly(2027, 2, 2));
        Assert.NotNull(day2);
        Assert.Equal("2", day2.Artwork.Id);
        Assert.Equal("Картина с собственным пре-сообщением", day2.PreMessageText);

        // Day outside thematic period falls back to default catalog rotation
        var regularDate = new DateOnly(2027, 2, 10);
        var regularPlan = planner.GetPlanForDate(regularDate);
        var expectedDefault = catalog.GetByDate(regularDate);
        Assert.NotNull(regularPlan);
        Assert.NotNull(expectedDefault);
        Assert.Equal(expectedDefault.Id, regularPlan.Artwork.Id);
    }

    [Fact]
    public void GetItemByRef_EnforcesDatasetIdAndTitleDoubleCheck()
    {
        var catalog = CreateCatalog();

        var valid = catalog.GetItemByRef(new PictureReference
        {
            Dataset = "paintings",
            Id = 1,
            Title = "  впечатление. восход солнца  "
        });
        Assert.NotNull(valid);
        Assert.Equal(1, valid.Id);

        Assert.Null(catalog.GetItemByRef(new PictureReference { Dataset = "unknown", Id = 1, Title = "Впечатление. Восход солнца" }));
        Assert.Null(catalog.GetItemByRef(new PictureReference { Dataset = "paintings", Id = 999, Title = "Впечатление. Восход солнца" }));
        Assert.Null(catalog.GetItemByRef(new PictureReference { Dataset = "paintings", Id = 1, Title = "Неверное название" }));
    }

    [Fact]
    public void ValidateFromNamedDatasets_TitleMismatch_ReturnsValidationError()
    {
        var themeDir = WriteThemePeriod("bad_title", new
        {
            id = "bad-title",
            title = "Плохая ссылка",
            startDate = "2027-03-01",
            endDate = "2027-03-01",
            days = new object[]
            {
                new
                {
                    date = "2027-03-01",
                    picture = new { dataset = "paintings", id = 1, title = "Совсем другая картина" }
                }
            }
        });

        var result = ValidateWithThemes(("bad_title", themeDir));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Title mismatch", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateFromNamedDatasets_OverlappingPeriods_ReturnsValidationError()
    {
        var periodA = WriteThemePeriod("period_a", new
        {
            id = "period-a",
            title = "Период А",
            startDate = "2027-04-01",
            endDate = "2027-04-05",
            days = new object[]
            {
                new { date = "2027-04-01", picture = new { dataset = "paintings", id = 1, title = "Впечатление. Восход солнца" } }
            }
        });
        var periodB = WriteThemePeriod("period_b", new
        {
            id = "period-b",
            title = "Период Б",
            startDate = "2027-04-05",
            endDate = "2027-04-07",
            days = new object[]
            {
                new { date = "2027-04-05", picture = new { dataset = "paintings", id = 2, title = "Звёздная ночь" } }
            }
        });

        var result = ValidateWithThemes(("period_a", periodA), ("period_b", periodB));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("overlaps", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateFromNamedDatasets_DayOutsideRangeAndInvalidPreMessage_ReturnsValidationErrors()
    {
        var themeDir = WriteThemePeriod("invalid_day", new
        {
            id = "invalid-day",
            title = "Неверная дата и сообщение",
            startDate = "2027-05-01",
            endDate = "2027-05-02",
            days = new object[]
            {
                new
                {
                    date = "2027-05-03",
                    picture = new { dataset = "paintings", id = 1, title = "Впечатление. Восход солнца" },
                    preMessage = new { text = new string('A', ContentValidator.MaxTelegramMessageLength + 1) }
                }
            }
        });

        var result = ValidateWithThemes(("invalid_day", themeDir));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("within period range", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("exceeds Telegram message limit", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("<b>Unclosed bold")]
    [InlineData("<b>Mismatched</i>")]
    [InlineData("<br>Unsupported tag")]
    [InlineData("Unescaped 1 < 2 comparison")]
    public void ValidateFromNamedDatasets_InvalidTelegramHtmlInPreMessage_ReturnsValidationError(string badHtml)
    {
        var themeDir = WriteThemePeriod("bad_html", new
        {
            id = "bad-html",
            title = "Невалидный HTML",
            startDate = "2027-06-01",
            endDate = "2027-06-01",
            days = new object[]
            {
                new
                {
                    date = "2027-06-01",
                    picture = new { dataset = "paintings", id = 1, title = "Впечатление. Восход солнца" },
                    preMessage = new { text = badHtml }
                }
            }
        });

        var result = ValidateWithThemes(("bad_html", themeDir));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("PreMessage.Text", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateFromNamedDatasets_ExtraJsonInThematicDatasetFolder_ReturnsValidationError()
    {
        var themeDir = WriteThemePeriod("extra_json", new
        {
            id = "extra-json",
            title = "Лишний файл",
            startDate = "2027-06-10",
            endDate = "2027-06-10",
            days = new object[]
            {
                new
                {
                    date = "2027-06-10",
                    picture = new { dataset = "paintings", id = 1, title = "Впечатление. Восход солнца" }
                }
            }
        });
        File.WriteAllText(Path.Combine(themeDir, "stray.json"), "{}");

        var result = ValidateWithThemes(("extra_json", themeDir));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Unexpected JSON file", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateFromNamedDatasets_DuplicateIdsDuplicateDatesAndReversedRange_ReturnsValidationErrors()
    {
        var p1 = WriteThemePeriod("p1", new
        {
            id = "dup-id",
            title = "Период 1",
            startDate = "2027-07-05",
            endDate = "2027-07-01",
            days = new object[]
            {
                new { date = "2027-07-02", picture = new { dataset = "paintings", id = 1, title = "Впечатление. Восход солнца" } },
                new { date = "2027-07-02", picture = new { dataset = "paintings", id = 2, title = "Звёздная ночь" } }
            }
        });
        var p2 = WriteThemePeriod("p2", new
        {
            id = "dup-id",
            title = "Период 2",
            startDate = "2027-08-01",
            endDate = "2027-08-01",
            days = new object[]
            {
                new { date = "2027-08-01", picture = new { dataset = "paintings", id = 1, title = "Впечатление. Восход солнца" } }
            }
        });

        var result = ValidateWithThemes(("p1", p1), ("p2", p2));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("less than or equal to EndDate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("Duplicate date", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("Duplicate period Id", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateFromNamedDatasets_DuplicateCaseInsensitiveDatasetNames_ReturnsValidationError()
    {
        var caseSensitiveDatasets = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["paintings"] = _paintingsDir,
            ["Paintings"] = _paintingsDir
        };

        var result = ContentValidator.ValidateFromNamedDatasets(caseSensitiveDatasets, out _, out _, out _);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Duplicate dataset name", StringComparison.OrdinalIgnoreCase));
    }

    private ContentCatalog CreateCatalog() =>
        new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["paintings"] = _paintingsDir
        });

    private ContentValidationResult ValidateWithThemes(params (string Name, string Dir)[] themes)
    {
        var datasets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["paintings"] = _paintingsDir
        };
        foreach (var (name, dir) in themes)
        {
            datasets[name] = dir;
        }

        return ContentValidator.ValidateFromNamedDatasets(datasets, out _, out _, out _, out _);
    }

    private string WriteThemePeriod(string folderName, object payload)
    {
        var dir = Path.Combine(_themesDir, folderName);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ContentValidator.ThematicPeriodFileName), JsonSerializer.Serialize(payload));
        return dir;
    }

    private static void WriteArtwork(string dir, int id, string title, string author, string fileName, string? preMessage = null)
    {
        File.WriteAllBytes(Path.Combine(dir, fileName), [0xFF, 0xD8, 0xFF, 0xD9]);
        var payload = preMessage is null
            ? (object)new { id, title, author, period = "XIX век", description = "Описание.", file = fileName }
            : new { id, title, author, period = "XIX век", description = "Описание.", file = fileName, pre_message = new { text = preMessage } };
        var stem = Path.GetFileNameWithoutExtension(fileName);
        File.WriteAllText(Path.Combine(dir, $"{stem}.json"), JsonSerializer.Serialize(payload));
    }
}
