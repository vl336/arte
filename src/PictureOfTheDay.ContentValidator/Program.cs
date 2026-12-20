using PictureOfTheDay.Core.Content;

var datasetDirs = args.Length > 0 ? args : [Path.Combine("dataset", "paintings")];

var result = ContentValidator.ValidateFromDirectories(datasetDirs, out var items, out _);

if (!result.IsValid)
{
    Console.Error.WriteLine("Content validation FAILED:");
    foreach (var error in result.Errors)
    {
        Console.Error.WriteLine($"  - {error}");
    }

    return 1;
}

Console.WriteLine($"Content validation PASSED: {items.Count} artwork(s) verified across {datasetDirs.Length} dataset director(ies).");
return 0;
