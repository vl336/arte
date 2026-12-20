namespace PictureOfTheDay.Core.Content;

public sealed class ContentOptions
{
    public const string SectionName = "Content";
    public string DatasetDirectory { get; set; } = Path.Combine("dataset", "paintings");
    public List<string> DatasetDirectories { get; set; } = [];

    public IReadOnlyList<string> GetEffectiveDatasetDirectories() =>
        DatasetDirectories.Count > 0 ? DatasetDirectories : [DatasetDirectory];
}
