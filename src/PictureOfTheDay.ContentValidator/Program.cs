using PictureOfTheDay.Core.Content;

var datasetDirs = args.Length > 0
    ? args
    : Directory.Exists("dataset")
        ? Directory.GetDirectories("dataset", "*", SearchOption.TopDirectoryOnly)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToArray()
        : [Path.Combine("dataset", DatasetNames.Paintings)];

var datasets = ContentValidator.ToNamedDatasets(datasetDirs);
var result = ContentValidator.ValidateFromNamedDatasets(
    datasets,
    out var items,
    out _,
    out _,
    out var periods);

if (!result.IsValid)
{
    Console.Error.WriteLine("Content validation FAILED:");
    foreach (var error in result.Errors)
    {
        Console.Error.WriteLine($"  - {error}");
    }

    return 1;
}

Console.WriteLine(
    $"Content validation PASSED: {items.Count} artwork(s) and {periods.Count} thematic period(s) verified across {datasets.Count} dataset(s).");
return 0;
