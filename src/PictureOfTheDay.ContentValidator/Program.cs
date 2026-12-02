using PictureOfTheDay.Core.Content;

var datasetPath = args.Length > 0 ? args[0] : Path.Combine("dataset", "dataset.json");
var datasetDir = args.Length > 1 ? args[1] : "dataset";

var result = ContentValidator.ValidateFromFiles(datasetPath, datasetDir, out var items);

if (!result.IsValid)
{
    Console.Error.WriteLine("Content validation FAILED:");
    foreach (var error in result.Errors)
    {
        Console.Error.WriteLine($"  - {error}");
    }

    return 1;
}

Console.WriteLine($"Content validation PASSED: {items.Count} artwork(s) verified.");
return 0;
