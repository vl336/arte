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

        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ => 0);
        var result = await selector.GetPlanForDateAsync(thematicDate, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("3", result.Artwork.Id);
        Assert.Equal("<b>День 1</b>", result.PreMessageText);
    }

    [Fact]
    public async Task GetPlanForDateAsync_EmptyCatalog_ReturnsNull()
    {
        var catalog = new TestCatalog([]);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ => 0);
        var result = await selector.GetPlanForDateAsync(new DateOnly(2026, 12, 30), CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetPlanForDateAsync_RegularDay_PicksRandomlyFromUnsentArtworks()
    {
        var items = CreateItems(1, 2, 3, 4);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        // Mark paintings 1 and 3 as already sent (including one thematic day)
        await MarkPhotoSentAsync(historyStore, "1", new DateOnly(2026, 12, 20));
        await MarkPhotoSentAsync(historyStore, "3", new DateOnly(2026, 12, 23));

        // Unsent pool is [2, 4]; pick index 1 => id 4
        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, max =>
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
        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ => nextIndex++);
        var date = new DateOnly(2026, 12, 30);

        var first = await selector.GetPlanForDateAsync(date, CancellationToken.None);
        var second = await selector.GetPlanForDateAsync(date, CancellationToken.None);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first.Artwork.Id, second.Artwork.Id);
        Assert.Equal(1, nextIndex);
    }

    [Fact]
    public async Task GetPlanForDateAsync_ConcurrentCallsForSameDate_SelectsOnlyOnce()
    {
        var items = CreateItems(1, 2, 3, 4);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        var calls = 0;
        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ =>
        {
            Interlocked.Increment(ref calls);
            return 2;
        });

        var date = new DateOnly(2026, 12, 30);
        var results = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => selector.GetPlanForDateAsync(date, CancellationToken.None)));

        Assert.Equal(1, calls);
        Assert.All(results, plan =>
        {
            Assert.NotNull(plan);
            Assert.Equal("3", plan.Artwork.Id);
        });
    }

    [Fact]
    public async Task GetPlanForDateAsync_AfterRestart_ReusesPersistedArtworkForSameDate()
    {
        var items = CreateItems(1, 2, 3);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();
        var date = new DateOnly(2026, 12, 30);

        await MarkPhotoSentAsync(historyStore, "2", date);

        var randomCalled = false;
        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ =>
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
    public async Task GetPlanForDateAsync_MultipleRowsForSameDate_PrefersPhotoSentOverPreMessageOnlyWithNewerUpdatedAt()
    {
        var items = CreateItems(1, 2, 3);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();
        var date = new DateOnly(2026, 12, 30);

        await historyStore.MarkPhotoSentAsync(
            new SentHistoryKey("2", 100, date),
            new DateTimeOffset(2026, 12, 30, 3, 0, 0, TimeSpan.Zero),
            CancellationToken.None);
        await historyStore.MarkPreMessageSentAsync(
            new SentHistoryKey("1", 101, date),
            new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero),
            CancellationToken.None);

        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ => 0);
        var plan = await selector.GetPlanForDateAsync(date, CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal("2", plan.Artwork.Id);
    }

    [Fact]
    public async Task GetPlanForDateAsync_PersistedArtworkRemovedFromCatalog_FallsBackToValidItem()
    {
        var items = CreateItems(2, 3);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();
        var date = new DateOnly(2026, 12, 30);

        await MarkPhotoSentAsync(historyStore, "999", date);

        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ => 1);
        var plan = await selector.GetPlanForDateAsync(date, CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal("3", plan.Artwork.Id);
    }

    [Fact]
    public async Task GetPlanForDateAsync_PartialDeliveryPreMessageOnly_ReusedSameDayAndUnsentNextDay()
    {
        var items = CreateItems(1, 2);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();
        var day1 = new DateOnly(2026, 12, 30);
        var day2 = new DateOnly(2026, 12, 31);

        await historyStore.MarkPreMessageSentAsync(
            new SentHistoryKey("1", 123, day1),
            day1.ToDateTime(new TimeOnly(3, 0), DateTimeKind.Utc),
            CancellationToken.None);
        await MarkPhotoSentAsync(historyStore, "2", new DateOnly(2026, 12, 20));

        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ => 0);

        var day1Plan = await selector.GetPlanForDateAsync(day1, CancellationToken.None);
        var day2Plan = await selector.GetPlanForDateAsync(day2, CancellationToken.None);

        Assert.NotNull(day1Plan);
        Assert.Equal("1", day1Plan.Artwork.Id);

        Assert.NotNull(day2Plan);
        Assert.Equal("1", day2Plan.Artwork.Id);
    }

    [Fact]
    public async Task GetPlanForDateAsync_WhenNewArtworksAdded_DoesNotRepeatAlreadySent()
    {
        var historyStore = new InMemorySentHistoryStore();
        await MarkPhotoSentAsync(historyStore, "1", new DateOnly(2026, 12, 20));
        await MarkPhotoSentAsync(historyStore, "2", new DateOnly(2026, 12, 21));
        await MarkPhotoSentAsync(historyStore, "3", new DateOnly(2026, 12, 22));

        // Add new paintings 101 and 102
        var expandedItems = CreateItems(1, 2, 3, 101, 102);
        var catalog = new TestCatalog(expandedItems);
        var planner = new TestSchedulePlanner();

        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, max =>
        {
            Assert.Equal(2, max); // Only 101 and 102 are unsent
            return 0;
        });

        var plan = await selector.GetPlanForDateAsync(new DateOnly(2026, 12, 30), CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal("101", plan.Artwork.Id);
    }

    [Fact]
    public async Task GetPlanForDateAsync_IgnoresFutureDatedSentHistory()
    {
        var items = CreateItems(1, 2);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        await MarkPhotoSentAsync(historyStore, "1", new DateOnly(2026, 12, 20));
        await MarkPhotoSentAsync(historyStore, "2", new DateOnly(2027, 1, 10));

        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, max =>
        {
            Assert.Equal(1, max); // Only id 2 is unsent as of 2026-12-30
            return 0;
        });

        var plan = await selector.GetPlanForDateAsync(new DateOnly(2026, 12, 30), CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal("2", plan.Artwork.Id);
    }

    [Fact]
    public async Task GetPlanForDateAsync_WhenAllArtworksSent_PicksRandomlyFromTiedOldestDate()
    {
        var items = CreateItems(1, 2, 3, 4);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        await MarkPhotoSentAsync(historyStore, "1", new DateOnly(2026, 12, 10));
        await MarkPhotoSentAsync(historyStore, "2", new DateOnly(2026, 12, 2));
        await MarkPhotoSentAsync(historyStore, "3", new DateOnly(2026, 12, 15));
        await MarkPhotoSentAsync(historyStore, "4", new DateOnly(2026, 12, 2));

        // Tied oldest pool is [2, 4]; pick index 1 => id 4
        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, max =>
        {
            Assert.Equal(2, max);
            return 1;
        });

        var plan = await selector.GetPlanForDateAsync(new DateOnly(2026, 12, 30), CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal("4", plan.Artwork.Id);
    }

    [Fact]
    public void Constructor_NullArguments_ThrowArgumentNullException()
    {
        var catalog = new TestCatalog(CreateItems(1));
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        Assert.Throws<ArgumentNullException>(() => new DailyArtworkSelector(null!, planner, historyStore, _ => 0));
        Assert.Throws<ArgumentNullException>(() => new DailyArtworkSelector(catalog, null!, historyStore, _ => 0));
        Assert.Throws<ArgumentNullException>(() => new DailyArtworkSelector(catalog, planner, null!, _ => 0));
        Assert.Throws<ArgumentNullException>(() => new DailyArtworkSelector(catalog, planner, historyStore, null!));
    }

    [Fact]
    public async Task GetPlanForDateAsync_RegularDayWithItemPreMessage_IncludesItemPreMessage()
    {
        var item = new DatasetItem
        {
            Id = 7,
            Author = "Автор 7",
            Title = "Картина 7",
            Period = "XIX век",
            Description = "Описание",
            File = "7.jpg",
            PreMessage = new PreMessageContent { Text = "<i>Особый выпуск</i>" }
        };
        var catalog = new TestCatalog([item]);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, _ => 0);
        var plan = await selector.GetPlanForDateAsync(new DateOnly(2026, 12, 30), CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal("7", plan.Artwork.Id);
        Assert.Equal("<i>Особый выпуск</i>", plan.PreMessageText);
    }

    [Fact]
    public async Task GetPlanForDateAsync_EvictsCachedDatesOlderThanRetentionWindow()
    {
        var items = CreateItems(1, 2, 3);
        var catalog = new TestCatalog(items);
        var planner = new TestSchedulePlanner();
        var historyStore = new InMemorySentHistoryStore();

        var randomCalls = 0;
        using var selector = new DailyArtworkSelector(catalog, planner, historyStore, max =>
        {
            return Interlocked.Increment(ref randomCalls) % max;
        });

        var day1 = new DateOnly(2026, 12, 1);
        var day9 = day1.AddDays(8); // Beyond 7-day retention cutoff -> evicts day1

        await selector.GetPlanForDateAsync(day1, CancellationToken.None);
        Assert.Equal(1, randomCalls);

        // Still cached while within retention window
        await selector.GetPlanForDateAsync(day1, CancellationToken.None);
        Assert.Equal(1, randomCalls);

        // Resolving a date > 7 days later evicts day1 from the in-memory cache
        await selector.GetPlanForDateAsync(day9, CancellationToken.None);
        Assert.Equal(2, randomCalls);

        // Requesting day1 again now misses cache and re-resolves
        await selector.GetPlanForDateAsync(day1, CancellationToken.None);
        Assert.Equal(3, randomCalls);
    }

    private static async Task MarkPhotoSentAsync(InMemorySentHistoryStore store, string artworkId, DateOnly date)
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
        public DailyArtworkPlan? GetThematicPlanForDate(DateOnly date) => thematic?.GetValueOrDefault(date);
    }

    private sealed class TestCatalog : IContentCatalog
    {
        private readonly Dictionary<string, DatasetItem> _byId;

        public TestCatalog(IReadOnlyList<DatasetItem> items)
        {
            Items = items;
            _byId = items.ToDictionary(i => i.Id.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal);
            ItemsByDataset = new Dictionary<string, IReadOnlyDictionary<int, DatasetItem>>(StringComparer.OrdinalIgnoreCase)
            {
                ["paintings"] = items.ToDictionary(i => i.Id)
            };
        }

        public DatasetItem? GetItemById(string artworkId) => _byId.GetValueOrDefault(artworkId);
        public DatasetItem? GetItemByRef(PictureReference reference) => null;
        public string GetImagePath(Artwork artwork) => artwork.ImageFile;
        public IReadOnlyList<DatasetItem> Items { get; }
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
