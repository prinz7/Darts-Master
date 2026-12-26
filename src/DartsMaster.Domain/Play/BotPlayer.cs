namespace DartsMaster.Domain.Play;

/// <summary>Strength of a simulated opponent.</summary>
/// <param name="Average">3-dart average over whole legs.</param>
/// <param name="CheckoutPercent">Share of checkout attempts that hit, in percent.</param>
public sealed record BotLevel(int Average = 50, int CheckoutPercent = 25)
{
    public const int MinAverage = 20;
    public const int MaxAverage = 120;
    public const int MinCheckout = 5;
    public const int MaxCheckout = 100;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid =>
        Average is >= MinAverage and <= MaxAverage && CheckoutPercent is >= MinCheckout and <= MaxCheckout;
}

/// <summary>
/// Simulated opponent. It aims like a person and misses by a random distance. How far it
/// scatters is chosen so that whole legs reach the requested average, including the darts
/// spent on the finish. If both values do not fit together, the average gives way.
/// </summary>
public sealed class BotPlayer
{
    private const double TripleRadius = 103;
    private const double DoubleRadius = 166;
    private const double SingleRadius = 135;

    /// <summary>Segments clockwise, starting at the top.</summary>
    private static readonly int[] Order = [20, 1, 18, 4, 13, 6, 10, 15, 2, 17, 3, 19, 7, 16, 8, 11, 14, 9, 12, 5];

    private static readonly Dart Treble20 = new(20, 3);

    private readonly OutRule _out;
    private readonly double _checkoutRate;
    private readonly double _scatter;

    private BotPlayer(OutRule rule, double checkoutRate, double scatter)
    {
        _out = rule;
        _checkoutRate = checkoutRate;
        _scatter = scatter;
    }

    /// <summary>Finds the scatter by playing practice legs. Takes a moment, so the result should be kept.</summary>
    public static BotPlayer Create(X01Config config, BotLevel level)
    {
        double low = 1, high = 200;
        for (var i = 0; i < 12; i++)
        {
            var middle = (low + high) / 2;
            var candidate = new BotPlayer(config.Out, level.CheckoutPercent / 100.0, middle);
            if (candidate.Practise(config) > level.Average)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return new BotPlayer(config.Out, level.CheckoutPercent / 100.0, (low + high) / 2);
    }

    /// <summary>Next dart of the participant whose turn it is.</summary>
    public Dart Throw(X01State state, Random random) =>
        Throw(state.Remaining(state.CurrentSeat), 3 - state.CurrentDarts.Count, state.IsOpen(state.CurrentSeat), random);

    private Dart Throw(int rest, int dartsLeft, bool isOpen, Random random)
    {
        var target = isOpen ? Target(rest, dartsLeft) : new Dart(20, 2);
        var isAttempt = !isOpen || (target.Value == rest && Checkout.CanFinishWith(target, _out));
        if (!isAttempt || target.Multiplier == 1)
        {
            return Scatter(target, _scatter, random);
        }

        if (random.NextDouble() < _checkoutRate)
        {
            return target;
        }

        // A miss lands nearby, but not in the field itself.
        for (var i = 0; i < 20; i++)
        {
            var miss = Scatter(target, Math.Max(_scatter, 10), random);
            if (miss != target)
            {
                return miss;
            }
        }

        return Dart.Miss;
    }

    private Dart Target(int rest, int dartsLeft)
    {
        // With darts in hand, two smaller steps are easier than the bull.
        if (rest == 50 && dartsLeft > 1 && _out == OutRule.Double)
        {
            return new Dart(10, 1);
        }

        var route = Checkout.Recommend(rest, dartsLeft, _out) ?? (rest <= 60 ? Checkout.Recommend(rest, 3, _out) : null);
        return route?[0] ?? Treble20;
    }

    /// <summary>Average over practice legs. The fixed sequence of random numbers makes it comparable.</summary>
    private double Practise(X01Config config)
    {
        var random = new Random(1);
        var legs = Math.Clamp(500_000 / config.StartScore, 50, 1000);
        long points = 0;
        long darts = 0;
        for (var leg = 0; leg < legs; leg++)
        {
            var rest = config.StartScore;
            var isOpen = config.In == InRule.Straight;
            while (rest > 0)
            {
                var before = rest;
                for (var left = 3; left > 0 && rest > 0; left--)
                {
                    var dart = Throw(rest, left, isOpen, random);
                    isOpen |= dart.IsDouble;
                    var next = rest - (isOpen ? dart.Value : 0);
                    if (X01Mode.IsBust(next, dart, config.Out))
                    {
                        darts += left;
                        rest = before;
                        break;
                    }

                    darts++;
                    rest = next;
                }

                points += before - rest;
            }
        }

        return points * 3.0 / darts;
    }

    /// <summary>Lands around the target, normally distributed in both directions (millimetres).</summary>
    private static Dart Scatter(Dart target, double scatter, Random random)
    {
        var radius = target switch
        {
            { Segment: 25, Multiplier: 2 } => 0,
            { Segment: 25 } => 11,
            { Multiplier: 3 } => TripleRadius,
            { Multiplier: 2 } => DoubleRadius,
            _ => SingleRadius,
        };
        var angle = target.Segment == 25 ? 0 : Array.IndexOf(Order, target.Segment) * Math.PI / 10;
        var length = scatter * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble()));
        var direction = 2 * Math.PI * random.NextDouble();
        return At((radius * Math.Sin(angle)) + (length * Math.Sin(direction)), (radius * Math.Cos(angle)) + (length * Math.Cos(direction)));
    }

    /// <summary>Field at a position on a standard board, measured in millimetres from the centre.</summary>
    public static Dart At(double x, double y)
    {
        var radius = Math.Sqrt((x * x) + (y * y));
        if (radius > 170)
        {
            return Dart.Miss;
        }

        if (radius <= 15.9)
        {
            return new Dart(25, radius <= 6.35 ? 2 : 1);
        }

        var index = (int)Math.Round(Math.Atan2(x, y) / (Math.PI / 10));
        return new Dart(Order[(index + 20) % 20], radius switch { >= 162 => 2, >= 99 and <= 107 => 3, _ => 1 });
    }
}
