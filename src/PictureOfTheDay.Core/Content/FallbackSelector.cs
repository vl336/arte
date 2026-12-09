using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Composes a primary <see cref="ISelector{T}"/> with a fallback <see cref="ISelector{T}"/>,
/// filling any remaining slots up to <c>count</c> while deduplicating results.
/// </summary>
public sealed class FallbackSelector<T>(
    ISelector<T> primary,
    ISelector<T> fallback,
    IEqualityComparer<T>? comparer = null) : ISelector<T>
{
    private readonly ISelector<T> _primary =
        primary ?? throw new ArgumentNullException(nameof(primary));
    private readonly ISelector<T> _fallback =
        fallback ?? throw new ArgumentNullException(nameof(fallback));
    private readonly IEqualityComparer<T> _comparer = comparer ?? EqualityComparer<T>.Default;

    public IReadOnlyList<T> Select(DatasetItem targetItem, int count, int seed)
    {
        ArgumentNullException.ThrowIfNull(targetItem);

        if (count <= 0)
        {
            return [];
        }

        var primaryResults = _primary.Select(targetItem, count, seed);
        if (primaryResults.Count >= count)
        {
            return primaryResults.Count == count
                ? primaryResults
                : primaryResults.Take(count).ToArray();
        }

        var selected = new List<T>(count);
        var seen = new HashSet<T>(_comparer);
        foreach (var item in primaryResults)
        {
            if (seen.Add(item))
            {
                selected.Add(item);
            }
        }

        if (selected.Count >= count)
        {
            return selected;
        }

        var fallbackResults = _fallback.Select(targetItem, count, seed);
        foreach (var candidate in fallbackResults)
        {
            if (selected.Count >= count)
            {
                break;
            }

            if (seen.Add(candidate))
            {
                selected.Add(candidate);
            }
        }

        return selected;
    }
}

/// <summary>
/// Fluent extension methods for composing <see cref="ISelector{T}"/> instances.
/// </summary>
public static class SelectorExtensions
{
    /// <summary>
    /// Returns a selector that falls back to <paramref name="fallback"/> when
    /// <paramref name="primary"/> returns fewer than <c>count</c> items.
    /// </summary>
    public static ISelector<T> WithFallback<T>(
        this ISelector<T> primary,
        ISelector<T> fallback,
        IEqualityComparer<T>? comparer = null) =>
        new FallbackSelector<T>(primary, fallback, comparer);
}
