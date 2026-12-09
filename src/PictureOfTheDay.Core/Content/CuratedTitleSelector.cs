using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Selects quiz distractor titles from curated <see cref="DatasetItem.AlternativeTitles"/> when available,
/// falling back to <see cref="TitleSimilaritySelector"/> when fewer than <paramref name="count"/> valid
/// alternatives are present.
/// </summary>
internal sealed class CuratedTitleSelector(TitleSimilaritySelector fallbackSelector)
{
    private readonly TitleSimilaritySelector _fallbackSelector =
        fallbackSelector ?? throw new ArgumentNullException(nameof(fallbackSelector));

    public IReadOnlyList<string> SelectDistractors(DatasetItem targetItem, int count, int seed)
    {
        ArgumentNullException.ThrowIfNull(targetItem);

        if (count <= 0)
        {
            return [];
        }

        var rng = new Random(seed);
        var targetTitle = targetItem.Title?.Trim() ?? string.Empty;
        var targetWikiTitle = targetItem.WikiTitle?.Trim() ?? string.Empty;

        var selected = SelectCuratedAlternatives(targetItem.AlternativeTitles, targetTitle, targetWikiTitle, count, rng);
        if (selected.Count >= count)
        {
            return selected;
        }

        var selectedSet = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
        var fallback = _fallbackSelector.SelectDistractors(targetItem, count + 1, seed);
        foreach (var candidate in fallback)
        {
            if (selected.Count >= count)
            {
                break;
            }

            if (!string.IsNullOrEmpty(targetWikiTitle) &&
                string.Equals(candidate, targetWikiTitle, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (selectedSet.Add(candidate))
            {
                selected.Add(candidate);
            }
        }

        return selected;
    }

    private static List<string> SelectCuratedAlternatives(
        IReadOnlyList<string>? alternatives,
        string targetTitle,
        string targetWikiTitle,
        int count,
        Random rng)
    {
        if (alternatives is null || alternatives.Count == 0)
        {
            return [];
        }

        var valid = new List<string>(alternatives.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in alternatives)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.Length > ContentValidator.MaxOptionLength)
            {
                continue;
            }

            if (string.Equals(trimmed, targetTitle, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(targetWikiTitle) &&
                 string.Equals(trimmed, targetWikiTitle, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (seen.Add(trimmed))
            {
                valid.Add(trimmed);
            }
        }

        for (var i = valid.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (valid[i], valid[j]) = (valid[j], valid[i]);
        }

        if (valid.Count > count)
        {
            valid.RemoveRange(count, valid.Count - count);
        }

        return valid;
    }
}
