using PictureOfTheDay.Core.Content;

var artworksPath = args.Length > 0 ? args[0] : Path.Combine("Content", "artworks.json");
var imagesDir = args.Length > 1 ? args[1] : Path.Combine("Content", "images");

var result = ContentValidator.ValidateFromFiles(artworksPath, imagesDir, out var artworks);

if (!result.IsValid)
{
    Console.Error.WriteLine("Content validation FAILED:");
    foreach (var error in result.Errors)
    {
        Console.Error.WriteLine($"  - {error}");
    }

    return 1;
}

Console.WriteLine($"Content validation PASSED: {artworks.Count} artwork(s) verified.");
return 0;
