using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Selects plausible distractor authors for a quiz based on artistic movement,
/// lifespan/creation era, and country similarity, using seeded weighted sampling.
/// </summary>
internal sealed class AuthorSimilaritySelector : ISelector<string>
{
    private const double MovementBonusWeight = 10.0;
    private const double MovementJaccardWeight = 40.0;
    private const double MidpointWeight = 25.0;
    private const double MidpointDecayYears = 50.0;
    private const double ActiveYearWeight = 15.0;
    private const double ActiveYearDecayYears = 30.0;
    private const double CountryWeight = 10.0;
    private const int TypicalAdultStartAge = 15;

    private readonly IReadOnlyList<AuthorProfile> _profiles;
    private readonly Dictionary<string, AuthorProfile> _profilesByName;

    public AuthorSimilaritySelector(IEnumerable<DatasetItem> items)
    {
        var profiles = new Dictionary<string, MutableAuthorProfile>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            var authorName = item.Author?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(authorName))
            {
                continue;
            }

            if (!profiles.TryGetValue(authorName, out var profile))
            {
                profile = new MutableAuthorProfile(authorName);
                profiles[authorName] = profile;
            }

            profile.AddItem(item);
        }

        _profiles = profiles.Values
            .Select(p => p.Build())
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToArray();

        _profilesByName = _profiles.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> Select(DatasetItem targetItem, int count, int seed)
    {
        ArgumentNullException.ThrowIfNull(targetItem);

        if (count <= 0 || _profiles.Count <= 1)
        {
            return [];
        }

        var targetAuthor = targetItem.Author?.Trim() ?? string.Empty;
        _profilesByName.TryGetValue(targetAuthor, out var targetProfile);

        var targetMovements = ResolveTargetMovements(targetItem, targetProfile);
        var targetCountries = ResolveTargetCountries(targetItem, targetProfile);
        var targetMidpoint = ResolveTargetMidpoint(targetItem, targetProfile);

        var rng = new Random(seed);
        var scoredCandidates = new List<(string Name, double Score, int TieBreaker)>(_profiles.Count - 1);
        foreach (var candidate in _profiles)
        {
            if (string.Equals(candidate.Name, targetAuthor, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var score = ScoreCandidate(
                targetItem,
                targetProfile,
                targetMovements,
                targetCountries,
                targetMidpoint,
                candidate);

            scoredCandidates.Add((candidate.Name, score, rng.Next()));
        }

        return SimilarityScoringHelpers.RankAndSample(scoredCandidates, count, rng);
    }

    private static double ScoreCandidate(
        DatasetItem targetItem,
        AuthorProfile? targetProfile,
        IReadOnlySet<string> targetMovements,
        IReadOnlySet<string> targetCountries,
        double? targetMidpoint,
        AuthorProfile candidate)
    {
        var movementScore = SimilarityScoringHelpers.ComputeSetSimilarityScore(
            targetMovements,
            candidate.Movements,
            MovementBonusWeight,
            MovementJaccardWeight);
        var lifespanScore = ComputeLifespanScore(targetItem, targetProfile, targetMidpoint, candidate);
        var countryScore = CountryWeight * SimilarityScoringHelpers.ComputeJaccard(targetCountries, candidate.Countries);

        return movementScore + lifespanScore + countryScore;
    }

    private static double ComputeLifespanScore(
        DatasetItem targetItem,
        AuthorProfile? targetProfile,
        double? targetMidpoint,
        AuthorProfile candidate)
    {
        var score = 0.0;

        if (targetMidpoint.HasValue && candidate.MidpointYear.HasValue)
        {
            var yearDiff = Math.Abs(targetMidpoint.Value - candidate.MidpointYear.Value);
            score += MidpointWeight * Math.Exp(-yearDiff / MidpointDecayYears);
        }

        if (targetItem.CreationYear.HasValue && candidate.BirthYear.HasValue && candidate.DeathYear.HasValue)
        {
            var activeEnd = candidate.DeathYear.Value;
            var activeStart = Math.Min(candidate.BirthYear.Value + TypicalAdultStartAge, activeEnd);
            var creationYear = targetItem.CreationYear.Value;

            if (creationYear >= activeStart && creationYear <= activeEnd)
            {
                score += ActiveYearWeight;
            }
            else
            {
                var distance = creationYear < activeStart
                    ? activeStart - creationYear
                    : creationYear - activeEnd;
                score += ActiveYearWeight * Math.Exp(-distance / ActiveYearDecayYears);
            }
        }
        else if (targetProfile?.BirthYear is int tb && targetProfile.DeathYear is int td &&
                 candidate.BirthYear is int cb && candidate.DeathYear is int cd)
        {
            var overlapStart = Math.Max(tb, cb);
            var overlapEnd = Math.Min(td, cd);
            if (overlapEnd > overlapStart)
            {
                var unionSpan = (long)Math.Max(td, cd) - Math.Min(tb, cb);
                if (unionSpan > 0)
                {
                    score += ActiveYearWeight * ((double)((long)overlapEnd - overlapStart) / unionSpan);
                }
            }
        }

        return score;
    }

    private static IReadOnlySet<string> ResolveTargetMovements(DatasetItem item, AuthorProfile? profile)
    {
        if (item.Movements is { Count: > 0 })
        {
            var normalized = SimilarityScoringHelpers.NormalizeTokens(item.Movements);
            if (normalized.Count > 0)
            {
                return normalized;
            }
        }

        if (profile is not null && profile.Movements.Count > 0)
        {
            return profile.Movements;
        }

        return SimilarityScoringHelpers.ExtractPeriodTokens(item.Period);
    }

    private static IReadOnlySet<string> ResolveTargetCountries(DatasetItem item, AuthorProfile? profile)
    {
        if (item.Countries is { Count: > 0 })
        {
            var normalized = SimilarityScoringHelpers.NormalizeTokens(item.Countries);
            if (normalized.Count > 0)
            {
                return normalized;
            }
        }

        return profile?.Countries ?? SimilarityScoringHelpers.EmptySet;
    }

    private static double? ResolveTargetMidpoint(DatasetItem item, AuthorProfile? profile)
    {
        if (item.AuthorBirthYear.HasValue && item.AuthorDeathYear.HasValue)
        {
            return SimilarityScoringHelpers.ComputeMidpoint(item.AuthorBirthYear, item.AuthorDeathYear);
        }

        if (profile?.MidpointYear is double profileMid)
        {
            return profileMid;
        }

        return SimilarityScoringHelpers.ComputeMidpoint(item.AuthorBirthYear, item.AuthorDeathYear) ?? item.CreationYear;
    }

    private sealed record AuthorProfile(
        string Name,
        int? BirthYear,
        int? DeathYear,
        double? MidpointYear,
        HashSet<string> Movements,
        HashSet<string> Countries);

    private sealed class MutableAuthorProfile(string name)
    {
        private int? _birthYear;
        private int? _deathYear;
        private readonly List<int> _creationYears = [];
        private readonly HashSet<string> _movements = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _countries = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _periodTokens = new(StringComparer.OrdinalIgnoreCase);

        public void AddItem(DatasetItem item)
        {
            _birthYear ??= item.AuthorBirthYear;
            _deathYear ??= item.AuthorDeathYear;

            if (item.CreationYear.HasValue)
            {
                _creationYears.Add(item.CreationYear.Value);
            }

            if (item.Movements is not null)
            {
                foreach (var movement in item.Movements)
                {
                    if (!string.IsNullOrWhiteSpace(movement))
                    {
                        _movements.Add(movement.Trim());
                    }
                }
            }

            if (item.Countries is not null)
            {
                foreach (var country in item.Countries)
                {
                    if (!string.IsNullOrWhiteSpace(country))
                    {
                        _countries.Add(country.Trim());
                    }
                }
            }

            foreach (var token in SimilarityScoringHelpers.ExtractPeriodTokens(item.Period))
            {
                _periodTokens.Add(token);
            }
        }

        public AuthorProfile Build()
        {
            var movements = _movements.Count > 0 ? _movements : _periodTokens;
            var midpoint = SimilarityScoringHelpers.ComputeMidpoint(_birthYear, _deathYear);
            if (!midpoint.HasValue && _creationYears.Count > 0)
            {
                midpoint = _creationYears.Average();
            }

            return new AuthorProfile(
                name,
                _birthYear,
                _deathYear,
                midpoint,
                movements,
                _countries);
        }
    }
}
