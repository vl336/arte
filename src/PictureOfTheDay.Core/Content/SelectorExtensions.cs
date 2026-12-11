namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Fluent extension methods for composing <see cref="ISelector{T}"/> instances.
/// </summary>
public static class SelectorExtensions
{
    /// <summary>
    /// Returns a selector that falls back to <paramref name="fallback"/> when
    /// <paramref name="primary"/> returns fewer than <c>count</c> unique items.
    /// </summary>
    public static ISelector<T> WithFallback<T>(
        this ISelector<T> primary,
        ISelector<T> fallback,
        IEqualityComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(fallback);

        if (primary is FallbackSelector<T> existing)
        {
            var effectiveComparer = comparer ?? existing.Comparer;
            if (Equals(effectiveComparer, existing.Comparer))
            {
                return new FallbackSelector<T>([.. existing.Selectors, fallback], effectiveComparer);
            }
        }

        return new FallbackSelector<T>(primary, fallback, comparer);
    }
}
