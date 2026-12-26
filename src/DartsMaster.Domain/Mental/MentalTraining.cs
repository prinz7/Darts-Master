namespace DartsMaster.Domain.Mental;

public enum AskFor
{
    Remaining,
    Sum,
    Both,
}

/// <summary>Settings of both mental exercises.</summary>
public sealed record MentalConfig
{
    /// <summary>Number of tasks. 0 = unlimited, in which case a time limit must be set.</summary>
    public int Tasks { get; init; } = 10;

    /// <summary>Time limit for the run in seconds, 0 = none.</summary>
    public int TimeLimitSeconds { get; init; }

    public int MinScore { get; init; } = 101;

    public int MaxScore { get; init; } = 501;

    public AskFor Ask { get; init; } = AskFor.Remaining;

    public int MaxDarts { get; init; } = 3;

    public OutRule Out { get; init; } = OutRule.Double;

    public void Validate(string modeKey)
    {
        if (Tasks is < 0 or > 1000 || TimeLimitSeconds is < 0 or > 7200 || (Tasks == 0 && TimeLimitSeconds == 0))
        {
            throw new GameRuleException(GameRule.NoTaskLimit);
        }

        if (MinScore > MaxScore || MinScore < 2 || MaxScore > 1001)
        {
            throw new GameRuleException(GameRule.RangeInvalid);
        }

        if (modeKey == ModeKeys.MentalCheckout
            && (MaxDarts is < 1 or > 3 || !MentalTraining.CheckoutPool(this).Any()))
        {
            throw new GameRuleException(GameRule.NoCheckoutInRange);
        }
    }
}

/// <summary>Task for working out the remaining score: score before and three darts.</summary>
public sealed record RemainingPrompt(int ScoreBefore, IReadOnlyList<string> Darts);

public sealed record RemainingAnswer(int? Sum, int? Remaining);

/// <summary>Task for finding a checkout.</summary>
public sealed record CheckoutPrompt(int Score, int MaxDarts, OutRule Out);

public sealed record CheckoutAnswer(IReadOnlyList<string> Darts);

public static class MentalTraining
{
    public const int Version = 1;

    public static RemainingPrompt NextRemaining(Random random, MentalConfig config)
    {
        var before = random.Next(config.MinScore, config.MaxScore + 1);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            Dart[] darts = [RandomDart(random), RandomDart(random), RandomDart(random)];
            if (before - darts.Sum(d => d.Value) >= 2)
            {
                return new RemainingPrompt(before, [.. darts.Select(d => d.ToString())]);
            }
        }

        return new RemainingPrompt(before, ["0", "0", "0"]);
    }

    public static bool IsCorrect(RemainingPrompt prompt, RemainingAnswer answer, AskFor ask)
    {
        var sum = Sum(prompt);
        var sumOk = answer.Sum == sum;
        var restOk = answer.Remaining == prompt.ScoreBefore - sum;
        return ask switch { AskFor.Sum => sumOk, AskFor.Remaining => restOk, _ => sumOk && restOk };
    }

    public static int Sum(RemainingPrompt prompt) => prompt.Darts.Sum(d => Dart.Parse(d).Value);

    public static CheckoutPrompt NextCheckout(Random random, MentalConfig config)
    {
        var pool = CheckoutPool(config).ToArray();
        return new CheckoutPrompt(pool[random.Next(pool.Length)], config.MaxDarts, config.Out);
    }

    public static bool IsCorrect(CheckoutPrompt prompt, CheckoutAnswer answer)
    {
        var darts = new List<Dart>();
        foreach (var text in answer.Darts)
        {
            if (!Dart.TryParse(text, out var dart))
            {
                return false;
            }

            darts.Add(dart);
        }

        return Checkout.IsValidRoute(prompt.Score, darts, prompt.MaxDarts, prompt.Out);
    }

    internal static IEnumerable<int> CheckoutPool(MentalConfig config)
    {
        var max = Math.Min(config.MaxScore, Checkout.Highest(config.MaxDarts, config.Out));
        return Enumerable.Range(config.MinScore, Math.Max(0, max - config.MinScore + 1))
            .Where(s => Checkout.IsFinishable(s, config.MaxDarts, config.Out));
    }

    /// <summary>Darts as they occur in a match: mostly around 20 and 19, sometimes anywhere.</summary>
    private static Dart RandomDart(Random random) => random.Next(100) switch
    {
        < 20 => new Dart(20, 3),
        < 40 => new Dart(20, 1),
        < 48 => new Dart(1, 1),
        < 56 => new Dart(5, 1),
        < 64 => new Dart(19, 3),
        < 70 => new Dart(19, 1),
        _ => Dart.Fields[random.Next(Dart.Fields.Count)],
    };
}
