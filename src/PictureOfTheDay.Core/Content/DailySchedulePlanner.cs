using Microsoft.Extensions.Options;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

public interface IDailySchedulePlanner
{
    DailyArtworkPlan? GetPlanForDate(DateOnly date);
}

/// <summary>
/// Selects the artwork and optional pre-message for a given date:
/// thematic period days take priority over the default catalog rotation.
/// </summary>
public sealed class DailySchedulePlanner : IDailySchedulePlanner
{
    private readonly IContentCatalog _catalog;
    private readonly IReadOnlyDictionary<DateOnly, ThematicDayEntry> _thematicDays;

    public DailySchedulePlanner(IContentCatalog catalog, IOptions<ContentOptions> options)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        var themesDirectory = options?.Value.ThemesDirectory;

        var validation = ContentValidator.ValidateThematicPeriods(
            themesDirectory,
            _catalog.ItemsByDataset,
            out var periods);

        if (!validation.IsValid)
        {
            throw new InvalidOperationException(
                "Thematic schedule validation failed:" + Environment.NewLine +
                string.Join(Environment.NewLine, validation.Errors));
        }

        _thematicDays = BuildDayIndex(periods);
    }

    public DailySchedulePlanner(
        IContentCatalog catalog,
        IReadOnlyList<ThematicPeriodDataset> periods)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        ArgumentNullException.ThrowIfNull(periods);

        var validation = ContentValidator.ValidateThematicPeriods(periods, _catalog.ItemsByDataset);
        if (!validation.IsValid)
        {
            throw new InvalidOperationException(
                "Thematic schedule validation failed:" + Environment.NewLine +
                string.Join(Environment.NewLine, validation.Errors));
        }

        _thematicDays = BuildDayIndex(periods);
    }

    public DailyArtworkPlan? GetPlanForDate(DateOnly date)
    {
        if (_thematicDays.TryGetValue(date, out var day))
        {
            var item = _catalog.GetItemByRef(day.Picture)
                ?? throw new InvalidOperationException(
                    $"Referenced picture '{day.Picture.Dataset}:{day.Picture.Id}' ('{day.Picture.Title}') for date {date:yyyy-MM-dd} could not be resolved.");

            var artwork = _catalog.BuildArtwork(item, date);
            var preMessageText = ResolvePreMessageText(day.PreMessage, item.PreMessage);
            return new DailyArtworkPlan(date, artwork, preMessageText);
        }

        var defaultArtwork = _catalog.GetByDate(date);
        if (defaultArtwork is null)
        {
            return null;
        }

        var defaultItem = _catalog.GetItemById(defaultArtwork.Id);
        var defaultPreMessage = ResolvePreMessageText(null, defaultItem?.PreMessage);
        return new DailyArtworkPlan(date, defaultArtwork, defaultPreMessage);
    }

    private static string? ResolvePreMessageText(PreMessageContent? dayPreMessage, PreMessageContent? itemPreMessage)
    {
        if (!string.IsNullOrWhiteSpace(dayPreMessage?.Text))
        {
            return dayPreMessage.Text;
        }

        if (!string.IsNullOrWhiteSpace(itemPreMessage?.Text))
        {
            return itemPreMessage.Text;
        }

        return null;
    }

    private static Dictionary<DateOnly, ThematicDayEntry> BuildDayIndex(IReadOnlyList<ThematicPeriodDataset> periods)
    {
        var index = new Dictionary<DateOnly, ThematicDayEntry>();
        foreach (var period in periods)
        {
            foreach (var day in period.Days)
            {
                index[day.Date] = day;
            }
        }

        return index;
    }
}
