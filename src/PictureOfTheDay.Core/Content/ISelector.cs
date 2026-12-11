using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Selects up to <c>count</c> distinct items of type <typeparamref name="T"/> for a target dataset item.
/// </summary>
/// <remarks>
/// Implementations must throw <see cref="ArgumentNullException"/> if <paramref name="targetItem"/> is <see langword="null"/>,
/// return an empty list when <paramref name="count"/> is less than or equal to zero,
/// and produce deterministic results for the same inputs and <paramref name="seed"/>.
/// </remarks>
public interface ISelector<T>
{
    IReadOnlyList<T> Select(DatasetItem targetItem, int count, int seed);
}
