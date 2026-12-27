using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Tests;

public sealed class ContentValidatorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"potd-test-{Guid.NewGuid():N}");

    public ContentValidatorTests()
    {
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(Path.Combine(_tempDir, "images"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Validate_ValidDataset_ReturnsSuccess()
    {
        CreateImage("images/1.jpg");
        CreateImage("images/2.jpg");

        var items = new[]
        {
            CreateItem(1, "Автор 1", "Картина 1", "images/1.jpg"),
            CreateItem(2, "Автор 2", "Картина 2", "images/2.jpg")
        };

        var result = ContentValidator.Validate(items, _tempDir);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_MissingImageFile_ReturnsError()
    {
        CreateImage("images/1.jpg");

        var items = new[]
        {
            CreateItem(1, "Автор 1", "Картина 1", "images/1.jpg"),
            CreateItem(2, "Автор 2", "Картина 2", "images/missing.jpg")
        };

        var result = ContentValidator.Validate(items, _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Image file not found"));
    }

    [Fact]
    public void Validate_DuplicateId_ReturnsError()
    {
        CreateImage("images/1.jpg");
        CreateImage("images/2.jpg");

        var items = new[]
        {
            CreateItem(1, "Автор 1", "Картина 1", "images/1.jpg"),
            CreateItem(1, "Автор 2", "Картина 2", "images/2.jpg")
        };

        var result = ContentValidator.Validate(items, _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Duplicate Id 1"));
    }

    [Fact]
    public void Validate_TitleExceeds100Chars_ReturnsError()
    {
        CreateImage("images/1.jpg");
        CreateImage("images/2.jpg");

        var items = new[]
        {
            CreateItem(1, "Автор 1", new string('A', 101), "images/1.jpg"),
            CreateItem(2, "Автор 2", "Картина 2", "images/2.jpg")
        };

        var result = ContentValidator.Validate(items, _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Title length (101)"));
    }

    [Fact]
    public void Validate_SingleAuthorAcrossDataset_ReturnsError()
    {
        CreateImage("images/1.jpg");
        CreateImage("images/2.jpg");

        var items = new[]
        {
            CreateItem(1, "Один автор", "Картина 1", "images/1.jpg"),
            CreateItem(2, "Один автор", "Картина 2", "images/2.jpg")
        };

        var result = ContentValidator.Validate(items, _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("distinct authors"));
    }

    [Fact]
    public void Validate_PathTraversalInFile_ReturnsError()
    {
        CreateImage("images/1.jpg");

        var items = new[]
        {
            CreateItem(1, "Автор 1", "Картина 1", "images/1.jpg"),
            CreateItem(2, "Автор 2", "Картина 2", "../outside.jpg")
        };

        var result = ContentValidator.Validate(items, _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("must reside inside"));
    }

    [Fact]
    public void Validate_SiblingDirectoryWithSharedPrefix_ReturnsError()
    {
        CreateImage("images/1.jpg");
        var siblingDir = _tempDir + "_other";
        Directory.CreateDirectory(siblingDir);
        try
        {
            var siblingFile = Path.Combine(siblingDir, "evil.jpg");
            File.WriteAllBytes(siblingFile, [1, 2, 3]);
            var relativeToSibling = $"../{Path.GetFileName(siblingDir)}/evil.jpg";

            var items = new[]
            {
                CreateItem(1, "Автор 1", "Картина 1", "images/1.jpg"),
                CreateItem(2, "Автор 2", "Картина 2", relativeToSibling)
            };

            var result = ContentValidator.Validate(items, _tempDir);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.Contains("must reside inside"));
        }
        finally
        {
            if (Directory.Exists(siblingDir))
            {
                Directory.Delete(siblingDir, recursive: true);
            }
        }
    }

    [Fact]
    public void Validate_AlternativeTitleExceedingMaxLength_ReturnsError()
    {
        CreateImage("images/1.jpg");
        CreateImage("images/2.jpg");

        var items = new[]
        {
            new DatasetItem
            {
                Id = 1,
                Author = "Автор 1",
                Title = "Картина 1",
                Period = "XIX век",
                Description = "Описание",
                File = "images/1.jpg",
                AlternativeTitles = [new string('А', ContentValidator.MaxOptionLength + 1)]
            },
            CreateItem(2, "Автор 2", "Картина 2", "images/2.jpg")
        };

        var result = ContentValidator.Validate(items, _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("AlternativeTitles[0]"));
    }

    [Fact]
    public void Validate_EmptyAlternativeTitle_ReturnsError()
    {
        CreateImage("images/1.jpg");
        CreateImage("images/2.jpg");

        var items = new[]
        {
            new DatasetItem
            {
                Id = 1,
                Author = "Автор 1",
                Title = "Картина 1",
                Period = "XIX век",
                Description = "Описание",
                File = "images/1.jpg",
                AlternativeTitles = ["   "]
            },
            CreateItem(2, "Автор 2", "Картина 2", "images/2.jpg")
        };

        var result = ContentValidator.Validate(items, _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("AlternativeTitles[0] must not be empty"));
    }

    [Fact]
    public void Validate_DuplicateOrTitleMatchingAlternativeTitle_ReturnsError()
    {
        CreateImage("images/1.jpg");
        CreateImage("images/2.jpg");

        var items = new[]
        {
            new DatasetItem
            {
                Id = 1,
                Author = "Автор 1",
                Title = "Мона Лиза",
                WikiTitle = "Джоконда",
                Period = "XVI век",
                Description = "Описание",
                File = "images/1.jpg",
                AlternativeTitles = ["мона лиза", "джоконда", "Портрет дамы", "портрет дамы"]
            },
            CreateItem(2, "Автор 2", "Картина 2", "images/2.jpg")
        };

        var result = ContentValidator.Validate(items, _tempDir);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("AlternativeTitles[0]") && e.Contains("Title or WikiTitle"));
        Assert.Contains(result.Errors, e => e.Contains("AlternativeTitles[1]") && e.Contains("Title or WikiTitle"));
        Assert.Contains(result.Errors, e => e.Contains("Duplicate AlternativeTitles[3]"));
    }

    private void CreateImage(string relativePath)
    {
        var fullPath = Path.Combine(_tempDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllBytes(fullPath, [1, 2, 3]);
    }

    private static DatasetItem CreateItem(int id, string author, string title, string file) => new()
    {
        Id = id,
        Author = author,
        Title = title,
        Period = "XIX век",
        Description = "Описание картины.",
        File = file
    };
}
