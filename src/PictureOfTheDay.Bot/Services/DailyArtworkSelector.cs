using System.Globalization;
using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Bot.Services;

public interface IDailyArtworkSelector
{
    Task<DailyArtworkPlan?> GetPlanForDateAsync(DateOnly date, CancellationToken cancellationToken);
}

/// <summary>
/// Resolves the daily artwork plan: thematic period days take priority; regular days
/// pick randomly from unsent artworks (or least-recently-sent once all have been shown)
/// using SentHistory, caching the choice per date so all subscribers receive the same painting.
/// </summary>
public sealed class DailyArtworkSelector : IDailyArtworkSelector
{
    private readonly IContentCatalog _catalog;
    private readonly IDailySchedulePlanner _schedulePlanner;
    private readonly ISentHistoryStore _sentHistoryStore;
    private readonly Func<int, int> _nextRandomIndex;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<DateOnly, string> _resolvedByDate = new();

    public DailyArtworkSelector(
        IContentCatalog catalog,
        IDailySchedulePlanner schedulePlanner,
        ISentHistoryStore sentHistoryStore)
        : this(catalog, schedulePlanner, sentHistoryStore, static maxExclusive => Random.Shared.Next(maxExclusive))
    {
    }

    public DailyArtworkSelector(
        IContentCatalog catalog,
        IDailySchedulePlanner schedulePlanner,
        ISentHistoryStore sentHistoryStore,
        Func<int, int> nextRandomIndex)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _schedulePlanner = schedulePlanner ?? throw new ArgumentNullException(nameof(schedulePlanner));
        _sentHistoryStore = sentHistoryStore ?? throw new ArgumentNullException(nameof(sentHistoryStore));
        _nextRandomIndex = nextRandomIndex ?? throw new ArgumentNullException(nameof(nextRandomIndex));
    }

    public async Task<DailyArtworkPlan?> GetPlanForDateAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var thematicPlan = _schedulePlanner.GetThematicPlanForDate(date);
        if (thematicPlan is not null)
        {
            return thematicPlan;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_resolvedByDate.TryGetValue(date, out var cachedArtworkId))
            {
                var cachedItem = _catalog.GetItemById(cachedArtworkId);
                if (cachedItem is not null)
                {
                    return BuildPlan(cachedItem, date);
                }
            }

            var persistedArtworkId = await _sentHistoryStore.GetArtworkIdByPublishDateAsync(date, cancellationToken);
            if (!string.IsNullOrEmpty(persistedArtworkId))
            {
                var persistedItem = _catalog.GetItemById(persistedArtworkId);
                if (persistedItem is not null)
                {
                    _resolvedByDate[date] = persistedArtworkId;
                    return BuildPlan(persistedItem, date);
                }
            }

            var allItems = _catalog.ItemsByDataset.Values
                .SelectMany(d => d.Values)
                .DistinctBy(i => i.Id)
                .OrderBy(i => i.Id)
                .ToList();

            if (allItems.Count == 0)
            {
                return null;
            }

            var lastSentDates = await _sentHistoryStore.GetLastSentDatesByArtworkAsync(cancellationToken);
            var selected = SelectNextItem(allItems, lastSentDates);
            var selectedId = selected.Id.ToString(CultureInfo.InvariantCulture);

            _resolvedByDate[date] = selectedId;
            return BuildPlan(selected, date);
        }
        finally
        {
            _lock.Release();
        }
    }

    private DatasetItem SelectNextItem(
        IReadOnlyList<DatasetItem> allItems,
        IReadOnlyDictionary<string, DateOnly> lastSentDates)
    {
        var unsent = allItems
            .Where(item => !lastSentDates.ContainsKey(item.Id.ToString(CultureInfo.InvariantCulture)))
            .ToList();

        if (unsent.Count > 0)
        {
            return unsent[_nextRandomIndex(unsent.Count)];
        }

        var oldestDate = allItems
            .Min(item => lastSentDates[item.Id.ToString(CultureInfo.InvariantCulture)]);

        var leastRecentlySent = allItems
            .Where(item => lastSentDates[item.Id.ToString(CultureInfo.InvariantCulture)] == oldestDate)
            .ToList();

        return leastRecentlySent[_nextRandomIndex(leastRecentlySent.Count)];
    }

    private DailyArtworkPlan BuildPlan(DatasetItem item, DateOnly date)
    {
        var artwork = _catalog.BuildArtwork(item, date);
        var preMessageText = string.IsNullOrWhiteSpace(item.PreMessage?.Text) ? null : item.PreMessage.Text;
        return new DailyArtworkPlan(date, artwork, preMessageText);
    }
}
