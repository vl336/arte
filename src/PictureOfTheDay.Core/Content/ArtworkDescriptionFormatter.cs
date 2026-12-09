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

        var title = EscapeHtml(item.Title.Trim());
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
            metadataLines.Add($"Автор: {EscapeHtml(authorLine)}");
        }

        var countries = (item.Countries ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => EscapeHtml(c.Trim()))
            .ToArray();
        if (countries.Length > 0)
        {
            metadataLines.Add($"Страна: {string.Join(", ", countries)}");
        }

        var movements = (item.Movements ?? [])
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => EscapeHtml(m.Trim()))
            .ToArray();
        if (movements.Length > 0)
        {
            metadataLines.Add($"Направление: {string.Join(", ", movements)}");
        }
        else if (!string.IsNullOrWhiteSpace(item.Period))
        {
            metadataLines.Add($"Период: {EscapeHtml(item.Period.Trim())}");
        }

        if (metadataLines.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.Append(string.Join(Environment.NewLine, metadataLines));
        }

        var header = sb.ToString();

        var wikiLines = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.WikiUrl))
        {
            wikiLines.Add($"<a href=\"{EscapeHtmlAttribute(item.WikiUrl.Trim())}\">Картина в Википедии</a>");
        }

        if (!string.IsNullOrWhiteSpace(item.AuthorWikiUrl))
        {
            wikiLines.Add($"<a href=\"{EscapeHtmlAttribute(item.AuthorWikiUrl.Trim())}\">Автор в Википедии</a>");
        }

        var wikiSection = wikiLines.Count > 0
            ? $"{Environment.NewLine}{Environment.NewLine}{string.Join(Environment.NewLine, wikiLines)}"
            : string.Empty;

        var description = string.IsNullOrWhiteSpace(item.Description)
            ? string.Empty
            : EscapeHtml(item.Description.Trim());

        var descriptionSection = string.IsNullOrEmpty(description)
            ? string.Empty
            : $"{Environment.NewLine}{Environment.NewLine}{description}";

        var result = string.Concat(header, descriptionSection, wikiSection);
        if (result.Length <= MaxTelegramMessageLength)
        {
            return result;
        }

        if (!string.IsNullOrEmpty(description))
        {
            var separator = $"{Environment.NewLine}{Environment.NewLine}";
            var maxDescriptionLength = MaxTelegramMessageLength - header.Length - separator.Length - wikiSection.Length - 1;
            if (maxDescriptionLength > 0)
            {
                var truncatedDescription = TruncateSafely(description, maxDescriptionLength);
                return string.Concat(header, separator, truncatedDescription, "…", wikiSection);
            }
        }

        return string.Concat(TruncateSafely(result, MaxTelegramMessageLength - 1), "…");
    }

    private static string TruncateSafely(string text, int maxLength)
    {
        var cut = Math.Min(maxLength, text.Length);
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        // Avoid cutting in the middle of an HTML entity (e.g. &amp;).
        var lastAmp = text.LastIndexOf('&', cut - 1);
        if (lastAmp >= 0 && cut - lastAmp <= 10)
        {
            var semi = text.IndexOf(';', lastAmp);
            if (semi < 0 || semi >= cut)
            {
                cut = lastAmp;
            }
        }

        return text[..cut];
    }

    private static string EscapeHtml(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);

    private static string EscapeHtmlAttribute(string value) =>
        EscapeHtml(value).Replace("\"", "&quot;", StringComparison.Ordinal);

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
