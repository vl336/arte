using System.Text;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Formats an artwork's metadata and description into a Telegram message shown after both quizzes are answered.
/// </summary>
public static class ArtworkDescriptionFormatter
{
    public const int MaxTelegramMessageLength = 4096;

    public static string Format(DatasetItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var sb = new StringBuilder();

        var title = item.Title.Trim();
        if (item.CreationYear is { } creationYear)
        {
            sb.Append($"«{title}» ({FormatYear(creationYear)})");
        }
        else
        {
            sb.Append($"«{title}»");
        }

        var metadataLines = new List<string>();

        var authorLine = FormatAuthor(item);
        if (!string.IsNullOrEmpty(authorLine))
        {
            metadataLines.Add($"Автор: {authorLine}");
        }

        var countries = (item.Countries ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .ToArray();
        if (countries.Length > 0)
        {
            metadataLines.Add($"Страна: {string.Join(", ", countries)}");
        }

        var movements = (item.Movements ?? [])
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .ToArray();
        if (movements.Length > 0)
        {
            metadataLines.Add($"Направление: {string.Join(", ", movements)}");
        }
        else if (!string.IsNullOrWhiteSpace(item.Period))
        {
            metadataLines.Add($"Период: {item.Period.Trim()}");
        }

        if (metadataLines.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.Append(string.Join(Environment.NewLine, metadataLines));
        }

        if (!string.IsNullOrWhiteSpace(item.Description))
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.Append(item.Description.Trim());
        }

        var wikiLines = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.WikiUrl))
        {
            wikiLines.Add($"Картина в Википедии: {item.WikiUrl.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(item.AuthorWikiUrl))
        {
            wikiLines.Add($"Автор в Википедии: {item.AuthorWikiUrl.Trim()}");
        }

        if (wikiLines.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.Append(string.Join(Environment.NewLine, wikiLines));
        }

        var result = sb.ToString();
        if (result.Length <= MaxTelegramMessageLength)
        {
            return result;
        }

        var cut = MaxTelegramMessageLength - 1;
        if (cut > 0 && char.IsHighSurrogate(result[cut - 1]))
        {
            cut--;
        }

        return string.Concat(result.AsSpan(0, cut), "…");
    }

    private static string FormatAuthor(DatasetItem item)
    {
        var author = item.Author.Trim();
        if (string.IsNullOrEmpty(author))
        {
            return string.Empty;
        }

        return (item.AuthorBirthYear, item.AuthorDeathYear) switch
        {
            ({ } birth, { } death) => $"{author} ({FormatYear(birth)}–{FormatYear(death)})",
            ({ } birth, null) => $"{author} (род. {FormatYear(birth)})",
            (null, { } death) => $"{author} (ум. {FormatYear(death)})",
            _ => author
        };
    }

    private static string FormatYear(int year) =>
        year < 0 ? $"{-year} до н. э." : year.ToString();
}
