namespace DartsMaster.Domain;

public enum InRule
{
    Straight,
    Double,
}

public enum OutRule
{
    Single,
    Double,
    Master,
}

/// <summary>Rules and routes for checking out.</summary>
public static class Checkout
{
    private static readonly int[] DoublePreference = [20, 16, 18, 12, 10, 8, 14, 4, 6, 2, 19, 17, 15, 13, 11, 9, 7, 5, 3, 1];

    private static readonly IReadOnlyList<Dart> ByCost = [.. Dart.Fields.OrderBy(SetupCost)];

    private static readonly Dictionary<(int Score, int Darts, OutRule Rule), Dart[]?> Routes = BuildRoutes();

    public static bool CanFinishWith(Dart dart, OutRule rule) => rule switch
    {
        OutRule.Single => !dart.IsMiss,
        OutRule.Double => dart.IsDouble,
        _ => dart.IsDouble || dart.IsTriple,
    };

    /// <summary>Highest score that can be checked out with the given number of darts.</summary>
    public static int Highest(int darts, OutRule rule) =>
        ((darts - 1) * 60) + (rule == OutRule.Double ? 50 : 60);

    public static bool IsFinishable(int score, int darts, OutRule rule) => Recommend(score, darts, rule) is not null;

    /// <summary>Recommended route using as few darts as possible, otherwise null.</summary>
    public static IReadOnlyList<Dart>? Recommend(int score, int maxDarts, OutRule rule)
    {
        for (var darts = 1; darts <= Math.Min(maxDarts, 3); darts++)
        {
            if (Routes.GetValueOrDefault((score, darts, rule)) is { } route)
            {
                return route;
            }
        }

        return null;
    }

    /// <summary>Checks an arbitrary route: follows the rules, reaches exactly zero, last dart is valid.</summary>
    public static bool IsValidRoute(int score, IReadOnlyList<Dart> darts, int maxDarts, OutRule rule)
    {
        if (darts.Count == 0 || darts.Count > maxDarts)
        {
            return false;
        }

        var rest = score;
        for (var i = 0; i < darts.Count; i++)
        {
            rest -= darts[i].Value;
            var isLast = i == darts.Count - 1;
            if (!isLast && (rest <= 0 || (rest == 1 && rule != OutRule.Single)))
            {
                return false;
            }
        }

        return rest == 0 && CanFinishWith(darts[^1], rule);
    }

    private static Dictionary<(int, int, OutRule), Dart[]?> BuildRoutes()
    {
        var best = new Dictionary<(int, int, OutRule), (double Cost, Dart[] Route)>();
        foreach (var rule in Enum.GetValues<OutRule>())
        {
            foreach (var last in ByCost.Where(d => CanFinishWith(d, rule)))
            {
                Offer((last.Value, 1, rule), FinishCost(last, rule), [last]);
            }

            for (var darts = 2; darts <= 3; darts++)
            {
                foreach (var ((rest, _, _), (cost, route)) in best.Where(e => e.Key.Item2 == darts - 1 && e.Key.Item3 == rule).ToList())
                {
                    foreach (var first in ByCost)
                    {
                        // At equal cost, the higher dart comes first.
                        var order = route.Length > 1 && first.Value < route[0].Value ? 0.01 : 0;
                        Offer((rest + first.Value, darts, rule), cost + SetupCost(first) + order, [first, .. route]);
                    }
                }
            }
        }

        return best.ToDictionary(e => e.Key, e => (Dart[]?)e.Value.Route);

        void Offer((int, int, OutRule) key, double cost, Dart[] route)
        {
            if (!best.TryGetValue(key, out var current) || cost < current.Cost)
            {
                best[key] = (cost, route);
            }
        }
    }

    private static double SetupCost(Dart dart) => dart switch
    {
        { Segment: 25, Multiplier: 1 } => 4,
        { Segment: 25 } => 7,
        { Multiplier: 1 } => 1 + ((20 - dart.Segment) * 0.05),
        { Multiplier: 3 } => 3 + ((20 - dart.Segment) * 0.3),
        _ => 9 + ((20 - dart.Segment) * 0.05),
    };

    private static double FinishCost(Dart dart, OutRule rule)
    {
        if (rule == OutRule.Single && dart.Multiplier == 1)
        {
            return 0;
        }

        return dart switch
        {
            { Segment: 25 } => 6,
            { Multiplier: 2 } => Array.IndexOf(DoublePreference, dart.Segment) * 0.3,
            _ => 6 + ((20 - dart.Segment) * 0.3),
        };
    }
}
