using System.Text;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Selects plausible distractor artwork titles for a quiz based on depicted objects (IDF-weighted),
/// description text (TF-IDF cosine), IDF-weighted genres, artistic movements, creation year,
/// country, and author similarity, using seeded weighted sampling.
/// </summary>
internal sealed class TitleSimilaritySelector
{
    private const double DepictsCosineWeight = 60.0;
    private const double DescriptionCosineWeight = 80.0;
    private const double GenreWeight = 25.0;
    private const double MovementWeight = 10.0;
    private const double CreationYearWeight = 8.0;
    private const double CreationYearDecayYears = 50.0;
    private const double CountryWeight = 4.0;
    private const double SameAuthorWeight = 5.0;
    private const int MinDescriptionTokenLength = 3;

    private static readonly Dictionary<string, double> EmptyTerms = new(StringComparer.Ordinal);

    private static readonly HashSet<string> DescriptionStopWords = new(StringComparer.Ordinal)
    {
        "картина", "картины", "картине", "картину", "картиной", "картин",
        "художник", "художника", "художником", "художнику", "живописец", "живописца",
        "написана", "написал", "написанная", "написано", "создана", "создал", "создания",
        "находится", "хранится", "собрании", "коллекции", "музей", "музеи", "музее", "музея", "музеев", "музеях", "галерее", "галереи", "галерея", "галерею",
        "года", "году", "годы", "годов", "годах", "века", "веке",
        "является", "была", "был", "были", "будет",
        "этой", "этого", "этот", "эту", "это", "для", "как", "что", "или",
        "при", "под", "над", "без", "из", "от", "по", "за", "во", "со", "не", "но", "же",
        "его", "их", "она", "они", "оно",
        "который", "которая", "которое", "которые", "которой", "которого",
        "холст", "масло", "маслом", "размер", "размера", "размеры", "работы", "работа", "работ", "работе", "работу",
        "также", "более", "очень", "время", "одна", "один", "два", "три",
        "после", "перед", "между", "через", "впервые", "выставке", "название", "названием",
        "париж", "париже", "москва", "москве", "петербурге", "лондоне", "французский", "французского", "русский", "русская", "русского",
        "xvi", "xvii", "xviii", "xix", "xxi",
        "the", "and", "for", "with", "was", "are", "from", "that", "this", "painting", "series"
    };

    private static readonly Dictionary<string, string[]> SimilarGenreGroups = new(StringComparer.OrdinalIgnoreCase)
    {
        ["архитектурный вид"] = ["городской пейзаж", "пейзаж"],
        ["городской пейзаж"] = ["пейзаж"],
        ["маринистический жанр"] = ["пейзаж"],
        ["автопортрет"] = ["портрет"],
        ["групповой портрет"] = ["портрет"],
        ["батальная живопись"] = ["историческая живопись"],
        ["артуровская живопись"] = ["историческая живопись", "мифологическая живопись"],
        ["натурализм"] = ["бытовой жанр"],
        ["реализм"] = ["бытовой жанр"],
        ["галантная сцена"] = ["бытовой жанр"],
        ["цветочный натюрморт"] = ["натюрморт"]
    };

    private static readonly string[] RussianSuffixes =
    [
        "иями", "ями", "ами", "ого", "его", "ому", "ему", "ыми", "ими",
        "иях", "ях", "ах", "ов", "ев", "ей", "ам", "ям", "ем", "ом", "им", "их", "ых",
        "ой", "ый", "ий", "ая", "яя", "ое", "ее", "ые", "ие", "ия", "ую", "юю",
        "а", "я", "о", "е", "у", "ю", "ы", "и", "ь"
    ];

    private readonly IReadOnlyList<ArtworkProfile> _profiles;
    private readonly Dictionary<int, ArtworkProfile> _profilesById;
    private readonly Dictionary<string, double> _depictsIdf;
    private readonly Dictionary<string, double> _genresIdf;
    private readonly Dictionary<string, double> _descriptionIdf;
    private readonly double _maxGenreIdf;

    public TitleSimilaritySelector(IEnumerable<DatasetItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var rawProfiles = new List<ArtworkProfile>();
        var depictDocFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var genreDocFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var descDocFreq = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            if (item is null)
            {
                continue;
            }

            var title = item.Title?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(title))
            {
                continue;
            }

            var profile = CreateProfile(item, title, depictsNorm: 0.0, descriptionNorm: 0.0);
            IncrementDocFreq(depictDocFreq, profile.Depicts.Keys);
            IncrementDocFreq(genreDocFreq, profile.Genres);
            IncrementDocFreq(descDocFreq, profile.DescriptionTerms.Keys);

            rawProfiles.Add(profile);
        }

        var docCount = Math.Max(1, rawProfiles.Count);
        _depictsIdf = BuildIdfTable(depictDocFreq, docCount, StringComparer.OrdinalIgnoreCase, idfSmoothing: 1.0);
        _genresIdf = BuildIdfTable(genreDocFreq, docCount, StringComparer.OrdinalIgnoreCase, idfSmoothing: 1.0);
        _descriptionIdf = BuildIdfTable(descDocFreq, docCount, StringComparer.Ordinal, idfSmoothing: 0.0);
        _maxGenreIdf = Math.Log(docCount) + 1.0;

        _profiles = rawProfiles
            .Select(p => p with
            {
                DepictsNorm = ComputeWeightedNorm(p.Depicts, _depictsIdf),
                DescriptionNorm = ComputeWeightedNorm(p.DescriptionTerms, _descriptionIdf)
            })
            .OrderBy(p => p.Id)
            .ToArray();

        _profilesById = new Dictionary<int, ArtworkProfile>(_profiles.Count);
        foreach (var profile in _profiles)
        {
            _profilesById.TryAdd(profile.Id, profile);
        }
    }

    public IReadOnlyList<string> SelectDistractors(DatasetItem targetItem, int count, int seed)
    {
        ArgumentNullException.ThrowIfNull(targetItem);

        if (count <= 0)
        {
            return [];
        }

        var rng = new Random(seed);
        var targetTitle = targetItem.Title?.Trim() ?? string.Empty;
        var targetWikiTitle = targetItem.WikiTitle?.Trim() ?? string.Empty;

        var selected = SelectCuratedAlternatives(targetItem.AlternativeTitles, targetTitle, targetWikiTitle, count, rng);
        if (selected.Count >= count || _profiles.Count == 0)
        {
            return selected;
        }

        var selectedSet = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
        if (!_profilesById.TryGetValue(targetItem.Id, out var targetProfile))
        {
            targetProfile = BuildAdHocProfile(targetItem, targetTitle);
        }

        var bestByTitle = new Dictionary<string, (string Title, double Score)>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in _profiles)
        {
            if (string.Equals(candidate.Title, targetTitle, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(targetWikiTitle) &&
                 string.Equals(candidate.Title, targetWikiTitle, StringComparison.OrdinalIgnoreCase)) ||
                selectedSet.Contains(candidate.Title))
            {
                continue;
            }

            var score = ScoreCandidate(targetProfile, candidate);
            if (!bestByTitle.TryGetValue(candidate.Title, out var existing) || score > existing.Score)
            {
                bestByTitle[candidate.Title] = (candidate.Title, score);
            }
        }

        var scoredCandidates = new List<(string Title, double Score, int TieBreaker)>(bestByTitle.Count);
        foreach (var entry in bestByTitle.Values)
        {
            scoredCandidates.Add((entry.Title, entry.Score, rng.Next()));
        }

        var fallback = SimilarityScoringHelpers.RankAndSample(scoredCandidates, count - selected.Count, rng);
        selected.AddRange(fallback);
        return selected;
    }

    private static List<string> SelectCuratedAlternatives(
        IReadOnlyList<string>? alternatives,
        string targetTitle,
        string targetWikiTitle,
        int count,
        Random rng)
    {
        if (alternatives is null || alternatives.Count == 0)
        {
            return [];
        }

        var valid = new List<string>(alternatives.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in alternatives)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.Length > ContentValidator.MaxOptionLength)
            {
                continue;
            }

            if (string.Equals(trimmed, targetTitle, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(targetWikiTitle) &&
                 string.Equals(trimmed, targetWikiTitle, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (seen.Add(trimmed))
            {
                valid.Add(trimmed);
            }
        }

        for (var i = valid.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (valid[i], valid[j]) = (valid[j], valid[i]);
        }

        if (valid.Count > count)
        {
            valid.RemoveRange(count, valid.Count - count);
        }

        return valid;
    }

    private double ScoreCandidate(ArtworkProfile target, ArtworkProfile candidate)
    {
        var depictsScore = DepictsCosineWeight * ComputeWeightedIdfCosine(
            target.Depicts,
            target.DepictsNorm,
            candidate.Depicts,
            candidate.DepictsNorm,
            _depictsIdf);

        var descriptionScore = DescriptionCosineWeight * ComputeWeightedIdfCosine(
            target.DescriptionTerms,
            target.DescriptionNorm,
            candidate.DescriptionTerms,
            candidate.DescriptionNorm,
            _descriptionIdf);

        var genreScore = ComputeGenreScore(target.Genres, candidate.Genres);
        var movementScore = MovementWeight * SimilarityScoringHelpers.ComputeJaccard(target.Movements, candidate.Movements);
        var yearScore = ComputeYearScore(target.Year, candidate.Year);
        var countryScore = CountryWeight * SimilarityScoringHelpers.ComputeJaccard(target.Countries, candidate.Countries);
        var authorScore = !string.IsNullOrEmpty(target.Author) &&
                          string.Equals(target.Author, candidate.Author, StringComparison.OrdinalIgnoreCase)
            ? SameAuthorWeight
            : 0.0;

        return depictsScore + descriptionScore + genreScore + movementScore + yearScore + countryScore + authorScore;
    }

    private double ComputeGenreScore(IReadOnlySet<string> targetGenres, IReadOnlySet<string> candidateGenres)
    {
        var jaccard = SimilarityScoringHelpers.ComputeJaccard(targetGenres, candidateGenres);
        if (jaccard <= 0.0 || _maxGenreIdf <= 0.0)
        {
            return 0.0;
        }

        var bestMatchedIdf = 0.0;
        foreach (var genre in targetGenres)
        {
            if (candidateGenres.Contains(genre))
            {
                var idf = GetIdf(_genresIdf, genre);
                if (idf > bestMatchedIdf)
                {
                    bestMatchedIdf = idf;
                }
            }
        }

        return GenreWeight * jaccard * (bestMatchedIdf / _maxGenreIdf);
    }

    private static double ComputeWeightedIdfCosine(
        Dictionary<string, double> target,
        double targetNorm,
        Dictionary<string, double> candidate,
        double candidateNorm,
        Dictionary<string, double> idfTable)
    {
        if (target.Count == 0 || candidate.Count == 0 || targetNorm <= 0.0 || candidateNorm <= 0.0)
        {
            return 0.0;
        }

        var (smaller, larger) = target.Count <= candidate.Count
            ? (target, candidate)
            : (candidate, target);

        var dot = 0.0;
        foreach (var (term, tfA) in smaller)
        {
            if (larger.TryGetValue(term, out var tfB))
            {
                var idf = GetIdf(idfTable, term);
                dot += tfA * tfB * idf * idf;
            }
        }

        return dot > 0.0 ? Math.Clamp(dot / (targetNorm * candidateNorm), 0.0, 1.0) : 0.0;
    }

    private static double ComputeYearScore(double? targetYear, double? candidateYear)
    {
        if (!targetYear.HasValue || !candidateYear.HasValue)
        {
            return 0.0;
        }

        var diff = Math.Abs(targetYear.Value - candidateYear.Value);
        return CreationYearWeight * Math.Exp(-diff / CreationYearDecayYears);
    }

    private static double ComputeWeightedNorm(Dictionary<string, double> terms, Dictionary<string, double> idfTable)
    {
        if (terms.Count == 0)
        {
            return 0.0;
        }

        var sumSquares = 0.0;
        foreach (var (term, tf) in terms)
        {
            var w = tf * GetIdf(idfTable, term);
            sumSquares += w * w;
        }

        return Math.Sqrt(sumSquares);
    }

    private static double GetIdf(Dictionary<string, double> idfTable, string token) =>
        idfTable.TryGetValue(token, out var idf) ? idf : 0.0;

    private static void IncrementDocFreq(Dictionary<string, int> docFreq, IEnumerable<string> tokens)
    {
        foreach (var token in tokens)
        {
            docFreq[token] = docFreq.TryGetValue(token, out var count) ? count + 1 : 1;
        }
    }

    private static Dictionary<string, double> BuildIdfTable(
        Dictionary<string, int> docFreq,
        int docCount,
        StringComparer comparer,
        double idfSmoothing)
    {
        var table = new Dictionary<string, double>(docFreq.Count, comparer);
        foreach (var (token, df) in docFreq)
        {
            table[token] = Math.Log((double)docCount / df) + idfSmoothing;
        }

        return table;
    }

    private ArtworkProfile BuildAdHocProfile(DatasetItem item, string title)
    {
        var profile = CreateProfile(item, title, depictsNorm: 0.0, descriptionNorm: 0.0);
        return profile with
        {
            DepictsNorm = ComputeWeightedNorm(profile.Depicts, _depictsIdf),
            DescriptionNorm = ComputeWeightedNorm(profile.DescriptionTerms, _descriptionIdf)
        };
    }

    private static ArtworkProfile CreateProfile(
        DatasetItem item,
        string title,
        double depictsNorm,
        double descriptionNorm)
    {
        var movements = SimilarityScoringHelpers.NormalizeTokens(item.Movements);
        if (movements.Count == 0)
        {
            movements = SimilarityScoringHelpers.ExtractPeriodTokens(item.Period);
        }

        var year = item.CreationYear
            ?? SimilarityScoringHelpers.ComputeMidpoint(item.AuthorBirthYear, item.AuthorDeathYear);

        var depicts = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in SimilarityScoringHelpers.NormalizeTokens(item.Depicts))
        {
            depicts[tag] = 1.0;
        }

        return new ArtworkProfile(
            item.Id,
            title,
            item.Author?.Trim() ?? string.Empty,
            ExpandGenres(item.Genres),
            depicts,
            movements,
            SimilarityScoringHelpers.NormalizeTokens(item.Countries),
            TokenizeDescription(item.Description),
            year,
            depictsNorm,
            descriptionNorm);
    }

    private static HashSet<string> ExpandGenres(IEnumerable<string?>? genres)
    {
        var expanded = SimilarityScoringHelpers.NormalizeTokens(genres);
        if (expanded.Count == 0)
        {
            return expanded;
        }

        foreach (var genre in expanded.ToArray())
        {
            if (SimilarGenreGroups.TryGetValue(genre, out var related))
            {
                foreach (var parent in related)
                {
                    expanded.Add(parent);
                }
            }
        }

        return expanded;
    }

    private static Dictionary<string, double> TokenizeDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return EmptyTerms;
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var buffer = new StringBuilder();
        foreach (var ch in description)
        {
            if (char.IsLetter(ch))
            {
                var lower = char.ToLowerInvariant(ch);
                buffer.Append(lower == 'ё' ? 'е' : lower);
            }
            else if (buffer.Length > 0)
            {
                AddDescriptionToken(buffer, counts);
                buffer.Clear();
            }
        }

        if (buffer.Length > 0)
        {
            AddDescriptionToken(buffer, counts);
        }

        if (counts.Count == 0)
        {
            return EmptyTerms;
        }

        var weighted = new Dictionary<string, double>(counts.Count, StringComparer.Ordinal);
        foreach (var (term, count) in counts)
        {
            weighted[term] = 1.0 + Math.Log(count);
        }

        return weighted;
    }

    private static void AddDescriptionToken(StringBuilder buffer, Dictionary<string, int> counts)
    {
        if (buffer.Length < MinDescriptionTokenLength)
        {
            return;
        }

        var token = buffer.ToString();
        if (DescriptionStopWords.Contains(token))
        {
            return;
        }

        var stemmed = StemRussianToken(token);
        counts[stemmed] = counts.TryGetValue(stemmed, out var count) ? count + 1 : 1;
    }

    private static string StemRussianToken(string word)
    {
        if (word.Length <= 3)
        {
            return word;
        }

        foreach (var suffix in RussianSuffixes)
        {
            if (word.EndsWith(suffix, StringComparison.Ordinal) && word.Length - suffix.Length >= 3)
            {
                return word[..^suffix.Length];
            }
        }

        return word;
    }

    private sealed record ArtworkProfile(
        int Id,
        string Title,
        string Author,
        HashSet<string> Genres,
        Dictionary<string, double> Depicts,
        HashSet<string> Movements,
        HashSet<string> Countries,
        Dictionary<string, double> DescriptionTerms,
        double? Year,
        double DepictsNorm,
        double DescriptionNorm);
}
