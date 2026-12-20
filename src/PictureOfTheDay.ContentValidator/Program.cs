using PictureOfTheDay.Core.Content;

var datasets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
string? themesDir = null;

for (var i = 0; i < args.Length; i++)
{
    var arg = args[i];
    if (string.Equals(arg, "--themes", StringComparison.OrdinalIgnoreCase))
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("Missing directory path after --themes.");
            return 1;
        }

        themesDir = args[++i];
        continue;
    }

    var separatorIndex = arg.IndexOf('=');
    if (separatorIndex > 0)
    {
        var name = arg[..separatorIndex].Trim();
        var path = arg[(separatorIndex + 1)..].Trim();
        datasets[name] = path;
    }
    else
    {
        var folderName = Path.GetFileName(arg.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var name = string.IsNullOrWhiteSpace(folderName) || datasets.ContainsKey(folderName)
            ? $"dataset_{datasets.Count}"
            : folderName;
        datasets[name] = arg;
    }
}

if (datasets.Count == 0)
{
    datasets[DatasetNames.Paintings] = Path.Combine("dataset", DatasetNames.Paintings);
    themesDir ??= Path.Combine("dataset", "themes");
}

var datasetResult = ContentValidator.ValidateFromNamedDatasets(
    datasets,
    out var items,
    out _,
    out var itemsByDataset);

var errors = new List<string>(datasetResult.Errors);
IReadOnlyList<PictureOfTheDay.Core.Models.ThematicPeriodDataset> periods = [];

if (datasetResult.IsValid)
{
    var themesResult = ContentValidator.ValidateThematicPeriods(themesDir, itemsByDataset, out periods);
    errors.AddRange(themesResult.Errors);
}

if (errors.Count > 0)
{
    Console.Error.WriteLine("Content validation FAILED:");
    foreach (var error in errors)
    {
        Console.Error.WriteLine($"  - {error}");
    }

    return 1;
}

Console.WriteLine(
    $"Content validation PASSED: {items.Count} artwork(s) across {datasets.Count} dataset(s) and {periods.Count} thematic period(s) verified.");
return 0;
