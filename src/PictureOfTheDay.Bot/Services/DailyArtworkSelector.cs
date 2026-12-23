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
public sealed class DailyArtworkSelector : IDailyArtworkSelector, IDisposable
{
    private const int CacheRetentionDays = 7;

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
                    CacheResolvedArtwork(date, persistedArtworkId);
                    return BuildPlan(persistedItem, date);
                }
            }

            var allItems = _catalog.Items;
            if (allItems.Count == 0)
            {
                return null;
            }

            var lastSentDates = await _sentHistoryStore.GetLastSentDatesByArtworkAsync(date, cancellationToken);
            var (selectedItem, selectedId) = SelectNextItem(allItems, lastSentDates);

            CacheResolvedArtwork(date, selectedId);
            return BuildPlan(selectedItem, date);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();

    private void CacheResolvedArtwork(DateOnly date, string artworkId)
    {
        _resolvedByDate[date] = artworkId;

        var cutoff = date.AddDays(-CacheRetentionDays);
        List<DateOnly>? expired = null;
        foreach (var existingDate in _resolvedByDate.Keys)
        {
            if (existingDate < cutoff)
            {
                expired ??= [];
                expired.Add(existingDate);
            }
        }

        if (expired is not null)
        {
            foreach (var expiredDate in expired)
            {
                _resolvedByDate.Remove(expiredDate);
            }
        }
    }

    private (DatasetItem Item, string Id) SelectNextItem(
        IReadOnlyList<DatasetItem> allItems,
        IReadOnlyDictionary<string, DateOnly> lastSentDates)
    {
        var candidates = allItems
            .Select(item => (Item: item, Id: item.Id.ToString(CultureInfo.InvariantCulture)))
            .ToList();

        var unsent = candidates
            .Where(c => !lastSentDates.ContainsKey(c.Id))
            .ToList();

        if (unsent.Count > 0)
        {
            return unsent[_nextRandomIndex(unsent.Count)];
        }

        var oldestDate = candidates.Min(c => lastSentDates[c.Id]);
        var leastRecentlySent = candidates
            .Where(c => lastSentDates[c.Id] == oldestDate)
            .ToList();

        return leastRecentlySent[_nextRandomIndex(leastRecentlySent.Count)];
    }

    private DailyArtworkPlan BuildPlan(DatasetItem item, DateOnly date)
    {
        var artwork = _catalog.BuildArtwork(item, date);
        var preMessageText = DailySchedulePlanner.ResolvePreMessageText(null, item.PreMessage);
        return new DailyArtworkPlan(date, artwork, preMessageText);
    }
}
