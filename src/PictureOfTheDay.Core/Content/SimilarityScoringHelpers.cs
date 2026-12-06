namespace PictureOfTheDay.Core.Content;

/// <summary>
/// Shared set-similarity, token-normalization, and weighted-sampling helpers
/// used by quiz distractor selectors.
/// </summary>
internal static class SimilarityScoringHelpers
{
    public const int DefaultCandidatePoolSize = 10;
    public const double DefaultPoolScoreThresholdRatio = 0.35;
    public const double DefaultSamplingTemperature = 12.0;
    private const double HalfCareerOffsetYears = 35.0;

    public static readonly IReadOnlySet<string> EmptySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<T> RankAndSample<T>(
        List<(T Item, double Score, int TieBreaker)> scoredCandidates,
        int count,
        Random rng,
        int candidatePoolSize = DefaultCandidatePoolSize,
        double poolScoreThresholdRatio = DefaultPoolScoreThresholdRatio,
        double samplingTemperature = DefaultSamplingTemperature)
    {
        if (count <= 0 || scoredCandidates.Count == 0)
        {
            return [];
        }

        if (scoredCandidates.Count <= count)
        {
            return scoredCandidates.Select(c => c.Item).ToArray();
        }

        var ranked = scoredCandidates
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.TieBreaker)
            .Take(Math.Max(count, candidatePoolSize))
            .ToList();

        var topScore = ranked[0].Score;
        var minPoolScore = topScore * poolScoreThresholdRatio;
        var pool = new List<(T Item, double Score)>(ranked.Count);
        for (var i = 0; i < ranked.Count; i++)
        {
            if (i < count || ranked[i].Score >= minPoolScore)
            {
                pool.Add((ranked[i].Item, ranked[i].Score));
            }
        }

        return SampleWeightedWithoutReplacement(pool, count, topScore, samplingTemperature, rng);
    }

    public static double ComputeSetSimilarityScore(
        IReadOnlySet<string> a,
        IReadOnlySet<string> b,
        double bonusWeight,
        double jaccardWeight)
    {
        var jaccard = ComputeJaccard(a, b);
        return jaccard > 0.0 ? bonusWeight + (jaccardWeight * jaccard) : 0.0;
    }

    public static double ComputeJaccard(IReadOnlySet<string> a, IReadOnlySet<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return 0.0;
        }

        var intersection = CountIntersection(a, b);
        if (intersection == 0)
        {
            return 0.0;
        }

        var union = a.Count + b.Count - intersection;
        return union > 0 ? (double)intersection / union : 0.0;
    }

    public static int CountIntersection(IReadOnlySet<string> a, IReadOnlySet<string> b)
    {
        var (smaller, larger) = a.Count <= b.Count ? (a, b) : (b, a);
        var count = 0;
        foreach (var item in smaller)
        {
            if (larger.Contains(item))
            {
                count++;
            }
        }

        return count;
    }

    public static HashSet<string> NormalizeTokens(IEnumerable<string?>? values)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (values is null)
        {
            return set;
        }

        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            set.Add(value.Trim());
        }

        return set;
    }

    public static HashSet<string> ExtractPeriodTokens(string? period)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(period))
        {
            return set;
        }

        foreach (var part in period.Split(['·', ',', ';', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!string.IsNullOrEmpty(part))
            {
                set.Add(part);
            }
        }

        return set;
    }

    public static double? ComputeMidpoint(int? birthYear, int? deathYear) => (birthYear, deathYear) switch
    {
        (int b, int d) => ((long)b + d) / 2.0,
        (int b, null) => b + HalfCareerOffsetYears,
        (null, int d) => d - HalfCareerOffsetYears,
        _ => null
    };

    private static IReadOnlyList<T> SampleWeightedWithoutReplacement<T>(
        List<(T Item, double Score)> pool,
        int count,
        double topScore,
        double samplingTemperature,
        Random rng)
    {
        var selected = new List<T>(count);
        var weights = new List<double>(pool.Count);
        foreach (var entry in pool)
        {
            weights.Add(Math.Exp((entry.Score - topScore) / samplingTemperature));
        }

        for (var i = 0; i < count && pool.Count > 0; i++)
        {
            var totalWeight = 0.0;
            foreach (var w in weights)
            {
                totalWeight += w;
            }

            var pickIndex = weights.Count - 1;
            if (totalWeight > 0.0 && double.IsFinite(totalWeight))
            {
                var roll = rng.NextDouble() * totalWeight;
                var cumulative = 0.0;
                for (var j = 0; j < weights.Count; j++)
                {
                    cumulative += weights[j];
                    if (j == weights.Count - 1 || roll <= cumulative)
                    {
                        pickIndex = j;
                        break;
                    }
                }
            }
            else
            {
                pickIndex = rng.Next(pool.Count);
            }

            selected.Add(pool[pickIndex].Item);
            pool.RemoveAt(pickIndex);
            weights.RemoveAt(pickIndex);
        }

        return selected;
    }
}
