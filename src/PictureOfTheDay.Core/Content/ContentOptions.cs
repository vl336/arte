namespace PictureOfTheDay.Core.Content;

public static class DatasetNames
{
    public const string Paintings = "paintings";
    public const string Placeholder = "placeholder";
}

public sealed class ContentOptions
{
    public const string SectionName = "Content";
    public string DatasetDirectory { get; set; } = Path.Combine("dataset", DatasetNames.Paintings);
    public string DefaultDataset { get; set; } = DatasetNames.Paintings;
    public string? ThemesDirectory { get; set; } = Path.Combine("dataset", "themes");
    public Dictionary<string, string> Datasets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> GetEffectiveDatasets() =>
        Datasets.Count > 0
            ? Datasets
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [DatasetNames.Paintings] = DatasetDirectory
            };
}
