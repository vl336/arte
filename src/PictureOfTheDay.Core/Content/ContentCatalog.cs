using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

public interface IContentCatalog
{
    Artwork? GetByDate(DateOnly date);
    string GetImagePath(Artwork artwork);
}

/// <summary>
/// Loads and caches validated artworks from disk.
/// </summary>
public sealed class ContentCatalog : IContentCatalog
{
    private readonly Dictionary<DateOnly, Artwork> _byDate;
    private readonly string _imagesDirectory;

    public ContentCatalog(string artworksJsonPath, string imagesDirectory)
    {
        _imagesDirectory = Path.GetFullPath(imagesDirectory);
        var result = ContentValidator.ValidateFromFiles(artworksJsonPath, _imagesDirectory, out var artworks);
        if (!result.IsValid)
        {
            throw new InvalidOperationException(
                "Content validation failed:" + Environment.NewLine + string.Join(Environment.NewLine, result.Errors));
        }

        _byDate = artworks.ToDictionary(a => a.PublishDate);
    }

    public Artwork? GetByDate(DateOnly date) =>
        _byDate.GetValueOrDefault(date);

    public string GetImagePath(Artwork artwork) =>
        Path.GetFullPath(Path.Combine(_imagesDirectory, artwork.ImageFile));
}
