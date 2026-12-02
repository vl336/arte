namespace PictureOfTheDay.Core.Content;

public sealed class ContentOptions
{
    public const string SectionName = "Content";
    public string DatasetJsonPath { get; set; } = Path.Combine("dataset", "dataset.json");
    public string DatasetDirectory { get; set; } = "dataset";
}
