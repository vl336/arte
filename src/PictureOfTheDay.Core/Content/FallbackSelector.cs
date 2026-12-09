using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Composes an ordered chain of <see cref="ISelector{T}"/> instances,
/// querying subsequent selectors when earlier ones return fewer than <c>count</c> unique items.
/// </summary>
public sealed class FallbackSelector<T> : ISelector<T>
{
    internal IReadOnlyList<ISelector<T>> Selectors { get; }
    internal IEqualityComparer<T> Comparer { get; }

    public FallbackSelector(
        ISelector<T> primary,
        ISelector<T> fallback,
        IEqualityComparer<T>? comparer = null)
        : this(
            [
                primary ?? throw new ArgumentNullException(nameof(primary)),
                fallback ?? throw new ArgumentNullException(nameof(fallback))
            ],
            comparer)
    {
    }

    public FallbackSelector(
        IEnumerable<ISelector<T>> selectors,
        IEqualityComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(selectors);

        var materialized = selectors.ToArray();
        if (materialized.Length == 0)
        {
            throw new ArgumentException("At least one selector must be provided.", nameof(selectors));
        }

        foreach (var selector in materialized)
        {
            ArgumentNullException.ThrowIfNull(selector, nameof(selectors));
        }

        Selectors = materialized;
        Comparer = comparer ?? EqualityComparer<T>.Default;
    }

    public IReadOnlyList<T> Select(DatasetItem targetItem, int count, int seed)
    {
        ArgumentNullException.ThrowIfNull(targetItem);

        if (count <= 0)
        {
            return [];
        }

        var selected = new List<T>(count);
        var seen = new HashSet<T>(Comparer);

        for (var i = 0; i < Selectors.Count && selected.Count < count; i++)
        {
            var stepSeed = i == 0 ? seed : HashCode.Combine(seed, i);
            var candidates = Selectors[i].Select(targetItem, count, stepSeed);
            foreach (var candidate in candidates)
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
        }

        return selected;
    }
}
