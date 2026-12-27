using DartsMaster.Domain.Board;

namespace DartsMaster.Domain.Statistics;

/// <summary>Hit pattern for one target.</summary>
public sealed record TargetStatistics(BoardTarget Target, int Darts, int Hits, string? MostFrequentMiss)
{
    public double HitRate => (double)Hits / Darts;
}

/// <summary>An exercise from the point of view of the statistics.</summary>
public sealed record BoardRun(string ModeKey, bool IsFinished, bool UntilHit, IReadOnlyList<Visit> Visits, OutRule Out = OutRule.Double)
{
    /// <summary>Score reached at the end of a complete ladder.</summary>
    public int? LadderEnd => ModeKey == ModeKeys.BoardLadder && IsFinished && Visits is [.., { ScoreBefore: { } before } last]
        ? LadderMode.Next(before, last.ScoreAfter == 0, Out)
        : null;
}

public sealed record BoardStatistics
{
    public int Runs { get; init; }

    public int Darts { get; init; }

    public double? HitRate { get; init; }

    /// <summary>Fewest darts for a complete run in "until hit" mode.</summary>
    public int? BestRunDarts { get; init; }

    public double? AverageRunDarts { get; init; }

    public double? ScoringAverage { get; init; }

    public int? BestScoringVisit { get; init; }

    public int CheckoutVisits { get; init; }

    public int CheckoutSuccesses { get; init; }

    public double? CheckoutRate { get; init; }

    /// <summary>Highest score checked out on the ladder.</summary>
    public int? LadderBest { get; init; }

    public double? LadderEnd { get; init; }

    public IReadOnlyList<TargetStatistics> Targets { get; init; } = [];

    public static BoardStatistics Calculate(IReadOnlyCollection<BoardRun> runs)
    {
        var aimed = runs.SelectMany(r => r.Visits).SelectMany(v => v.Darts).Where(d => d.Target is not null).ToList();
        var untilHit = runs.Where(r => r is { UntilHit: true, IsFinished: true }).Select(r => r.Visits.Sum(v => v.Darts.Count)).ToList();
        var scoring = runs.Where(r => r.ModeKey == ModeKeys.BoardScoring).SelectMany(r => r.Visits).ToList();
        var scoringDarts = scoring.Sum(v => v.Darts.Count);
        var checkouts = runs.Where(r => r.ModeKey is ModeKeys.BoardCheckout or ModeKeys.BoardLadder).SelectMany(r => r.Visits).Where(v => v.IsComplete).ToList();
        var successes = checkouts.Count(v => v.ScoreAfter == 0);

        return new BoardStatistics
        {
            Runs = runs.Count,
            Darts = runs.Sum(r => r.Visits.Sum(v => v.Darts.Count)),
            HitRate = aimed.Count == 0 ? null : (double)aimed.Count(IsHit) / aimed.Count,
            BestRunDarts = untilHit.Count == 0 ? null : untilHit.Min(),
            AverageRunDarts = untilHit.Count == 0 ? null : untilHit.Average(),
            ScoringAverage = scoringDarts == 0 ? null : scoring.Sum(v => v.Points) * 3.0 / scoringDarts,
            BestScoringVisit = scoring.Count == 0 ? null : scoring.Max(v => v.Points),
            CheckoutVisits = checkouts.Count,
            CheckoutSuccesses = successes,
            CheckoutRate = checkouts.Count == 0 ? null : (double)successes / checkouts.Count,
            LadderBest = runs.Where(r => r.ModeKey == ModeKeys.BoardLadder).SelectMany(r => r.Visits).Where(v => v.ScoreAfter == 0).Max(v => v.ScoreBefore),
            LadderEnd = runs.Average(r => (double?)r.LadderEnd),
            Targets =
            [
                .. aimed.GroupBy(d => d.Target!.Value)
                    .OrderBy(g => g.Key.Multiplier ?? 0).ThenBy(g => g.Key.Segment)
                    .Select(g => new TargetStatistics(g.Key, g.Count(), g.Count(IsHit), MostFrequentMiss(g))),
            ],
        };
    }

    private static bool IsHit(ThrownDart dart) => dart.Target!.Value.IsHitBy(dart.Dart);

    private static string? MostFrequentMiss(IEnumerable<ThrownDart> darts) => darts
        .Where(d => !IsHit(d))
        .GroupBy(d => d.Dart)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key.ToString(), StringComparer.Ordinal)
        .Select(g => g.Key.ToString())
        .FirstOrDefault();
}
