using System.Globalization;
using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;
using PictureOfTheDay.Tests.Fakes;

namespace PictureOfTheDay.Tests;

public sealed class DailyArtworkSelectorTests
{
    [Fact]
    public async Task GetPlanForDateAsync_ThematicDay_ReturnsThematicPlanWithoutTouchingHistory()
    {
        var items = CreateItems(1, 2, 3);
        var catalog = new TestCatalog(items);
        var thematicDate = new DateOnly(2026, 12, 23);
        var thematicArtwork = catalog.BuildArtwork(items[2], thematicDate);
        var thematicPlan = new DailyArtworkPlan(thematicDate, thematicArtwork, "<b>День 1</b>");
        var planner = new TestSchedulePlanner(new Dictionary<DateOnly, DailyArtworkPlan> { [thematicDate] = thematicPlan });
        var historyStore = new InMemorySentHistoryStore();

        var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ => 0);
        var result = await selector.GetPlanForDateAsync(thematicDate, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("3", result.Artwork.Id);
        Assert.Equal("<b>День 1</b>", result.PreMessageText);
    }

    [Fact]
    public async Task GetPlanForDateAsync_RegularDay_PicksRandomlyFromUnsentArtworks()
    {
        var items = CreateItems(1, 2, 3, 4);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        // Mark paintings 1 and 3 as already sent (including one thematic day)
        await MarkSentAsync(historyStore, "1", new DateOnly(2026, 12, 20));
        await MarkSentAsync(historyStore, "3", new DateOnly(2026, 12, 23));

        // Unsent pool is [2, 4]; pick index 1 => id 4
        var selector = new DailyArtworkSelector(catalog, planner, historyStore, max =>
        {
            Assert.Equal(2, max);
            return 1;
        });

        var plan = await selector.GetPlanForDateAsync(new DateOnly(2026, 12, 30), CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal("4", plan.Artwork.Id);
    }

    [Fact]
    public async Task GetPlanForDateAsync_SameDateCalledTwice_ReturnsSameCachedArtwork()
    {
        var items = CreateItems(1, 2, 3);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        var nextIndex = 0;
        var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ => nextIndex++);
        var date = new DateOnly(2026, 12, 30);

        var first = await selector.GetPlanForDateAsync(date, CancellationToken.None);
        var second = await selector.GetPlanForDateAsync(date, CancellationToken.None);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first.Artwork.Id, second.Artwork.Id);
        Assert.Equal(1, nextIndex);
    }

    [Fact]
    public async Task GetPlanForDateAsync_AfterRestart_ReusesPersistedArtworkForSameDate()
    {
        var items = CreateItems(1, 2, 3);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();
        var date = new DateOnly(2026, 12, 30);

        await MarkSentAsync(historyStore, "2", date);

        var randomCalled = false;
        var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ =>
        {
            randomCalled = true;
            return 0;
        });

        var plan = await selector.GetPlanForDateAsync(date, CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal("2", plan.Artwork.Id);
        Assert.False(randomCalled);
    }

    [Fact]
    public async Task GetPlanForDateAsync_WhenNewArtworksAdded_DoesNotRepeatAlreadySent()
    {
        var initialItems = CreateItems(1, 2, 3);
        var historyStore = new InMemorySentHistoryStore();
        await MarkSentAsync(historyStore, "1", new DateOnly(2026, 12, 20));
        await MarkSentAsync(historyStore, "2", new DateOnly(2026, 12, 21));
        await MarkSentAsync(historyStore, "3", new DateOnly(2026, 12, 22));

        // Add new paintings 101 and 102
        var expandedItems = CreateItems(1, 2, 3, 101, 102);
        var catalog = new TestCatalog(expandedItems);
        var planner = new TestSchedulePlanner();

        var selector = new DailyArtworkSelector(catalog, planner, historyStore, max =>
        {
            Assert.Equal(2, max); // Only 101 and 102 are unsent
            return 0;
        });

        var plan = await selector.GetPlanForDateAsync(new DateOnly(2026, 12, 30), CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal("101", plan.Artwork.Id);
    }

    [Fact]
    public async Task GetPlanForDateAsync_WhenAllArtworksSent_PicksLeastRecentlySent()
    {
        var items = CreateItems(1, 2, 3);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        await MarkSentAsync(historyStore, "1", new DateOnly(2026, 12, 10));
        await MarkSentAsync(historyStore, "2", new DateOnly(2026, 12, 2));
        await MarkSentAsync(historyStore, "3", new DateOnly(2026, 12, 15));

        var selector = new DailyArtworkSelector(catalog, planner, historyStore, max =>
        {
            Assert.Equal(1, max);
            return 0;
        });

        var plan = await selector.GetPlanForDateAsync(new DateOnly(2026, 12, 30), CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal("2", plan.Artwork.Id);
    }

    private static async Task MarkSentAsync(InMemorySentHistoryStore store, string artworkId, DateOnly date)
    {
        var key = new SentHistoryKey(artworkId, 123, date);
        await store.MarkPhotoSentAsync(key, date.ToDateTime(new TimeOnly(3, 0), DateTimeKind.Utc), CancellationToken.None);
    }

    private static DatasetItem[] CreateItems(params int[] ids) =>
        ids.Select(id => new DatasetItem
        {
            Id = id,
            Author = $"Автор {id}",
            Title = $"Картина {id}",
            Period = "XIX век",
            Description = $"Описание {id}",
            File = $"{id}.jpg"
        }).ToArray();

    private sealed class TestSchedulePlanner(IReadOnlyDictionary<DateOnly, DailyArtworkPlan>? thematic = null)
        : IDailySchedulePlanner
    {
        public DailyArtworkPlan? GetPlanForDate(DateOnly date) => GetThematicPlanForDate(date);
        public DailyArtworkPlan? GetThematicPlanForDate(DateOnly date) => thematic?.GetValueOrDefault(date);
    }

    private sealed class TestCatalog : IContentCatalog
    {
        private readonly Dictionary<string, DatasetItem> _byId;

        public TestCatalog(IReadOnlyList<DatasetItem> items)
        {
            _byId = items.ToDictionary(i => i.Id.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal);
            ItemsByDataset = new Dictionary<string, IReadOnlyDictionary<int, DatasetItem>>(StringComparer.OrdinalIgnoreCase)
            {
                ["paintings"] = items.ToDictionary(i => i.Id)
            };
        }

        public Artwork? GetByDate(DateOnly date) => null;
        public DatasetItem? GetItemById(string artworkId) => _byId.GetValueOrDefault(artworkId);
        public DatasetItem? GetItemByRef(PictureReference reference) => null;
        public string GetImagePath(Artwork artwork) => artwork.ImageFile;
        public IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> ItemsByDataset { get; }
        public IReadOnlyList<ThematicPeriodDataset> ThematicPeriods { get; } = [];

        public Artwork BuildArtwork(DatasetItem item, DateOnly date) => new()
        {
            Id = item.Id.ToString(CultureInfo.InvariantCulture),
            ImageFile = item.File,
            AuthorQuiz = new QuizQuestion { Question = "author?", Options = [item.Author, "Другой"], CorrectOptionId = 0 },
            TitleQuiz = new QuizQuestion { Question = "title?", Options = [item.Title, "Другое"], CorrectOptionId = 0 }
        };
    }
}
