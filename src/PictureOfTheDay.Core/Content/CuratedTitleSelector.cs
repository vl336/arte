using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Selects quiz distractor titles from curated <see cref="DatasetItem.AlternativeTitles"/>.
/// </summary>
internal sealed class CuratedTitleSelector : ISelector<string>
{
    public IReadOnlyList<string> Select(DatasetItem targetItem, int count, int seed)
    {
        ArgumentNullException.ThrowIfNull(targetItem);

        if (count <= 0)
        {
            return [];
        }

        var rng = new Random(seed);
        var targetTitle = targetItem.Title?.Trim() ?? string.Empty;
        var targetWikiTitle = targetItem.WikiTitle?.Trim() ?? string.Empty;

        return SelectCuratedAlternatives(targetItem.AlternativeTitles, targetTitle, targetWikiTitle, count, rng);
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
