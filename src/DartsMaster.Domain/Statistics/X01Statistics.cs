namespace DartsMaster.Domain.Statistics;

/// <summary>A leg from the point of view of one player.</summary>
public sealed record PlayerLeg(int StartScore, OutRule Out, bool IsWon, long StartedAt, IReadOnlyList<Visit> Visits, InRule In = InRule.Straight);

/// <summary>Absolute numbers behind a rate, for example 3 of 4.</summary>
public sealed record Ratio(int Hits, int Attempts)
{
    public override string ToString() => $"{Hits}/{Attempts}";
}

/// <summary>Metrics for X01. Rates are null if there is nothing to base them on.</summary>
public sealed record X01Statistics
{
    public int Legs { get; init; }

    public int LegsWon { get; init; }

    public int Darts { get; init; }

    public int Points { get; init; }

    public double? Average { get; init; }

    public double? FirstNineAverage { get; init; }

    public int CheckoutAttempts { get; init; }

    public int CheckoutHits { get; init; }

    public double? CheckoutRate { get; init; }

    /// <summary>Null without attempts, like the rate.</summary>
    public Ratio? CheckoutRatio => CheckoutAttempts == 0 ? null : new Ratio(CheckoutHits, CheckoutAttempts);

    public int ScoringVisits { get; init; }

    public int TriplelessVisits { get; init; }

    public double? TriplelessRate { get; init; }

    public int Count60 { get; init; }

    public int Count100 { get; init; }

    public int Count140 { get; init; }

    public int Count180 { get; init; }

    public int? HighestVisit { get; init; }

    public int? HighFinish { get; init; }

    /// <summary>Fewest darts for a leg won, per start score.</summary>
    public IReadOnlyDictionary<int, int> BestLegs { get; init; } = new Dictionary<int, int>();

    public static X01Statistics Calculate(IReadOnlyCollection<PlayerLeg> legs)
    {
        var visits = legs.SelectMany(l => l.Visits).ToList();
        var complete = visits.Where(v => v.IsComplete).ToList();
        var darts = visits.Sum(CountedDarts);
        var points = visits.Sum(v => v.Points);
        var firstNine = legs.SelectMany(l => l.Visits.Take(3)).ToList();
        var doubleOut = legs.Where(l => l.Out == OutRule.Double).ToList();
        var attempts = doubleOut.Sum(l => l.Visits.Sum(v => CountCheckoutAttempts(v, l)));
        var hits = doubleOut.Count(l => l.IsWon);
        var scoring = complete.Where(v => v.Darts.Count == 3 && v.ScoreBefore > 170).ToList();
        var tripleless = scoring.Count(v => !v.Darts.Any(d => d.Dart.IsTriple));
        var finishes = legs.Where(l => l.IsWon && l.Visits.Count > 0).Select(l => l.Visits[^1].ScoreBefore!.Value).ToList();

        return new X01Statistics
        {
            Legs = legs.Count,
            LegsWon = legs.Count(l => l.IsWon),
            Darts = darts,
            Points = points,
            Average = PerThree(points, darts),
            FirstNineAverage = PerThree(firstNine.Sum(v => v.Points), firstNine.Sum(CountedDarts)),
            CheckoutAttempts = attempts,
            CheckoutHits = hits,
            CheckoutRate = Rate(hits, attempts),
            ScoringVisits = scoring.Count,
            TriplelessVisits = tripleless,
            TriplelessRate = Rate(tripleless, scoring.Count),
            Count60 = complete.Count(v => v.Points is >= 60 and < 100),
            Count100 = complete.Count(v => v.Points is >= 100 and < 140),
            Count140 = complete.Count(v => v.Points is >= 140 and < 180),
            Count180 = complete.Count(v => v.Points == 180),
            HighestVisit = complete.Count == 0 ? null : complete.Max(v => v.Points),
            HighFinish = finishes.Count == 0 ? null : finishes.Max(),
            BestLegs = legs.Where(l => l.IsWon)
                .GroupBy(l => l.StartScore)
                .ToDictionary(g => g.Key, g => g.Min(l => l.Visits.Sum(CountedDarts))),
        };
    }

    /// <summary>A bust counts as a full visit of three darts.</summary>
    internal static int CountedDarts(Visit visit) => visit.IsBust ? 3 : visit.Darts.Count;

    internal static int CountCheckoutAttempts(Visit visit, PlayerLeg leg)
    {
        var rest = visit.ScoreBefore!.Value;
        var isOpen = leg.In == InRule.Straight || rest != leg.StartScore;
        var attempts = 0;
        for (var i = 0; i < visit.Darts.Count; i++)
        {
            var dart = visit.Darts[i];
            var automatic = rest is >= 2 and <= 40 && rest % 2 == 0
                || (rest == 50 && (dart.Dart.Segment == 25 || i == 2));
            attempts += dart.CheckoutAttempt ?? automatic ? 1 : 0;
            isOpen |= dart.Dart.IsDouble;
            rest -= isOpen ? dart.Dart.Value : 0;
        }

        return attempts;
    }

    private static double? PerThree(int points, int darts) => darts == 0 ? null : points * 3.0 / darts;

    private static double? Rate(int part, int total) => total == 0 ? null : (double)part / total;
}
