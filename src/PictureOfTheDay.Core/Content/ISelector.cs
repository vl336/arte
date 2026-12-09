using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Selects up to <c>count</c> items of type <typeparamref name="T"/> for a target dataset item.
/// </summary>
public interface ISelector<T>
{
    IReadOnlyList<T> Select(DatasetItem targetItem, int count, int seed);
}
