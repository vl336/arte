using PictureOfTheDay.Core.Content;

namespace PictureOfTheDay.Tests;

public sealed class ItalianRenaissanceWeekScheduleTests
{
    private const string PeriodId = "2026-12-italian-renaissance";
    private const string PeriodTitle = "Неделя итальянского Возрождения";

    private static readonly (DateOnly Date, int DayNumber, string ExpectedId, string ExpectedTitle, string ExpectedAuthor)[] ExpectedDays =
    [
        (new DateOnly(2026, 12, 23), 1, "101", "Бичевание Христа", "Пьеро делла Франческа"),
        (new DateOnly(2026, 12, 24), 2, "102", "Мёртвый Христос", "Андреа Мантенья"),
        (new DateOnly(2026, 12, 25), 3, "103", "Благовещение из Честелло", "Сандро Боттичелли"),
        (new DateOnly(2026, 12, 26), 4, "104", "Дама с горностаем", "Леонардо да Винчи"),
        (new DateOnly(2026, 12, 27), 5, "105", "Дож Леонардо Лоредан", "Джованни Беллини"),
        (new DateOnly(2026, 12, 28), 6, "106", "Любовь небесная и Любовь земная", "Тициан"),
        (new DateOnly(2026, 12, 29), 7, "107", "Портрет Бальдассаре Кастильоне", "Рафаэль Санти")
    ];

    [Fact]
    public void ValidateFromNamedDatasets_RealDatasets_ContainsItalianRenaissancePeriodWithSevenDays()
    {
        var datasets = GetRealDatasets();

        var result = ContentValidator.ValidateFromNamedDatasets(
            datasets,
            out _,
            out _,
            out _,
            out var thematicPeriods);

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Errors));

        var period = Assert.Single(thematicPeriods, p => string.Equals(p.Id, PeriodId, StringComparison.Ordinal));
        Assert.Equal(PeriodTitle, period.Title);
        Assert.Equal(new DateOnly(2026, 12, 23), period.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 29), period.EndDate);
        Assert.Equal(7, period.Days.Count);
    }

    [Fact]
    public void GetPlanForDate_ItalianRenaissanceWeek_ServesExactExpectedPaintingsAndPreMessages()
    {
        var catalog = new ContentCatalog(GetRealDatasets());
        var planner = new DailySchedulePlanner(catalog);

        foreach (var (date, dayNumber, expectedId, expectedTitle, expectedAuthor) in ExpectedDays)
        {
            var plan = planner.GetPlanForDate(date);
            Assert.NotNull(plan);
            Assert.Equal(date, plan.Date);
            Assert.Equal(expectedId, plan.Artwork.Id);

            var item = catalog.GetItemById(plan.Artwork.Id);
            Assert.NotNull(item);
            Assert.Equal(expectedTitle, item.Title);
            Assert.Equal(expectedAuthor, item.Author);

            Assert.Equal(expectedTitle, plan.Artwork.TitleQuiz.Options[plan.Artwork.TitleQuiz.CorrectOptionId]);
            Assert.Equal(expectedAuthor, plan.Artwork.AuthorQuiz.Options[plan.Artwork.AuthorQuiz.CorrectOptionId]);

            Assert.False(string.IsNullOrWhiteSpace(plan.PreMessageText));
            Assert.Contains($"День {dayNumber} из 7", plan.PreMessageText, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(2026, 12, 22)]
    [InlineData(2026, 12, 30)]
    public void GetPlanForDate_BoundaryDates_DoNotServeItalianRenaissanceThematicDay(int year, int month, int day)
    {
        var catalog = new ContentCatalog(GetRealDatasets());
        var planner = new DailySchedulePlanner(catalog);
        var date = new DateOnly(year, month, day);

        var plan = planner.GetPlanForDate(date);
        var defaultArtwork = catalog.GetByDate(date);

        Assert.NotNull(plan);
        Assert.NotNull(defaultArtwork);
        Assert.Equal(defaultArtwork.Id, plan.Artwork.Id);
        Assert.DoesNotContain(PeriodTitle, plan.PreMessageText ?? string.Empty, StringComparison.Ordinal);
    }

    private static IReadOnlyDictionary<string, string> GetRealDatasets()
    {
        var repoRoot = FindRepoRoot();
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["paintings"] = Path.Combine(repoRoot, "dataset", "paintings"),
            ["test_theme"] = Path.Combine(repoRoot, "dataset", "test_theme"),
            ["italian_renaissance_week"] = Path.Combine(repoRoot, "dataset", "italian_renaissance_week")
        };
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "dataset", "paintings")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing dataset/paintings.");
    }
}
