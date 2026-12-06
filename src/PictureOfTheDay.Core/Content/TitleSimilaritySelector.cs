using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Selects plausible distractor artwork titles for a quiz based on depicted objects (IDF-weighted),
/// genres, artistic movements, creation year, country, and author similarity, using seeded weighted sampling.
/// </summary>
internal sealed class TitleSimilaritySelector
{
    private const double DepictsBonusWeight = 10.0;
    private const double DepictsCosineWeight = 50.0;
    private const double GenreBonusWeight = 5.0;
    private const double GenreJaccardWeight = 20.0;
    private const double MovementBonusWeight = 5.0;
    private const double MovementJaccardWeight = 10.0;
    private const double CreationYearWeight = 10.0;
    private const double CreationYearDecayYears = 50.0;
    private const double CountryWeight = 5.0;
    private const double SameAuthorWeight = 5.0;

    private readonly IReadOnlyList<ArtworkProfile> _profiles;
    private readonly Dictionary<int, ArtworkProfile> _profilesById;
    private readonly Dictionary<string, double> _depictsIdf;

    public TitleSimilaritySelector(IEnumerable<DatasetItem> items)
    {
        var rawProfiles = new List<ArtworkProfile>();
        var depictDocFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            var title = item.Title?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(title))
            {
                continue;
            }

            var profile = CreateProfile(item, title, depictsNorm: 0.0);
            foreach (var tag in profile.Depicts)
            {
                depictDocFreq[tag] = depictDocFreq.TryGetValue(tag, out var count) ? count + 1 : 1;
            }

            rawProfiles.Add(profile);
        }

        var docCount = Math.Max(1, rawProfiles.Count);
        _depictsIdf = new Dictionary<string, double>(depictDocFreq.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (tag, df) in depictDocFreq)
        {
            _depictsIdf[tag] = Math.Log((double)docCount / df) + 1.0;
        }

        _profiles = rawProfiles
            .Select(p => p with { DepictsNorm = ComputeDepictsNorm(p.Depicts) })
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
        if (count <= 0 || _profiles.Count == 0)
        {
            return [];
        }

        var targetTitle = targetItem.Title?.Trim() ?? string.Empty;
        if (!_profilesById.TryGetValue(targetItem.Id, out var targetProfile))
        {
            targetProfile = BuildAdHocProfile(targetItem, targetTitle);
        }

        var bestByTitle = new Dictionary<string, (string Title, double Score)>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in _profiles)
        {
            if (string.Equals(candidate.Title, targetTitle, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var score = ScoreCandidate(targetProfile, candidate);
            if (!bestByTitle.TryGetValue(candidate.Title, out var existing) || score > existing.Score)
            {
                bestByTitle[candidate.Title] = (candidate.Title, score);
            }
        }

        var rng = new Random(seed);
        var scoredCandidates = new List<(string Title, double Score, int TieBreaker)>(bestByTitle.Count);
        foreach (var entry in bestByTitle.Values)
        {
            scoredCandidates.Add((entry.Title, entry.Score, rng.Next()));
        }

        return SimilarityScoringHelpers.RankAndSample(scoredCandidates, count, rng);
    }

    private double ScoreCandidate(ArtworkProfile target, ArtworkProfile candidate)
    {
        var depictsScore = ComputeDepictsScore(target, candidate);
        var genreScore = SimilarityScoringHelpers.ComputeSetSimilarityScore(
            target.Genres,
            candidate.Genres,
            GenreBonusWeight,
            GenreJaccardWeight);
        var movementScore = SimilarityScoringHelpers.ComputeSetSimilarityScore(
            target.Movements,
            candidate.Movements,
            MovementBonusWeight,
            MovementJaccardWeight);
        var yearScore = ComputeYearScore(target.Year, candidate.Year);
        var countryScore = CountryWeight * SimilarityScoringHelpers.ComputeJaccard(target.Countries, candidate.Countries);
        var authorScore = !string.IsNullOrEmpty(target.Author) &&
                          string.Equals(target.Author, candidate.Author, StringComparison.OrdinalIgnoreCase)
            ? SameAuthorWeight
            : 0.0;

        return depictsScore + genreScore + movementScore + yearScore + countryScore + authorScore;
    }

    private double ComputeDepictsScore(ArtworkProfile target, ArtworkProfile candidate)
    {
        if (target.Depicts.Count == 0 || candidate.Depicts.Count == 0 ||
            target.DepictsNorm <= 0.0 || candidate.DepictsNorm <= 0.0)
        {
            return 0.0;
        }

        var (smaller, larger) = target.Depicts.Count <= candidate.Depicts.Count
            ? (target.Depicts, candidate.Depicts)
            : (candidate.Depicts, target.Depicts);

        var dot = 0.0;
        foreach (var tag in smaller)
        {
            if (larger.Contains(tag))
            {
                var w = GetIdf(tag);
                dot += w * w;
            }
        }

        if (dot <= 0.0)
        {
            return 0.0;
        }

        var cosine = Math.Clamp(dot / (target.DepictsNorm * candidate.DepictsNorm), 0.0, 1.0);
        return DepictsBonusWeight + (DepictsCosineWeight * cosine);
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

    private double ComputeDepictsNorm(IReadOnlySet<string> depicts)
    {
        if (depicts.Count == 0)
        {
            return 0.0;
        }

        var sumSquares = 0.0;
        foreach (var tag in depicts)
        {
            var w = GetIdf(tag);
            sumSquares += w * w;
        }

        return Math.Sqrt(sumSquares);
    }

    private double GetIdf(string tag) =>
        _depictsIdf.TryGetValue(tag, out var idf) ? idf : 1.0;

    private ArtworkProfile BuildAdHocProfile(DatasetItem item, string title)
    {
        var profile = CreateProfile(item, title, depictsNorm: 0.0);
        return profile with { DepictsNorm = ComputeDepictsNorm(profile.Depicts) };
    }

    private static ArtworkProfile CreateProfile(DatasetItem item, string title, double depictsNorm)
    {
        var movements = SimilarityScoringHelpers.NormalizeTokens(item.Movements);
        if (movements.Count == 0)
        {
            movements = SimilarityScoringHelpers.ExtractPeriodTokens(item.Period);
        }

        var year = item.CreationYear
            ?? SimilarityScoringHelpers.ComputeMidpoint(item.AuthorBirthYear, item.AuthorDeathYear);

        return new ArtworkProfile(
            item.Id,
            title,
            item.Author?.Trim() ?? string.Empty,
            SimilarityScoringHelpers.NormalizeTokens(item.Genres),
            SimilarityScoringHelpers.NormalizeTokens(item.Depicts),
            movements,
            SimilarityScoringHelpers.NormalizeTokens(item.Countries),
            year,
            depictsNorm);
    }

    private sealed record ArtworkProfile(
        int Id,
        string Title,
        string Author,
        HashSet<string> Genres,
        HashSet<string> Depicts,
        HashSet<string> Movements,
        HashSet<string> Countries,
        double? Year,
        double DepictsNorm);
}
