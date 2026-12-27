using System.Collections.Immutable;

namespace DartsMaster.Domain.Board;

public enum AdvanceRule
{
    /// <summary>Stay on the target until it has been hit.</summary>
    UntilHit,

    /// <summary>Exactly three darts per target.</summary>
    ThreeDarts,
}

/// <summary>Settings of all board exercises. Each exercise only uses its own fields.</summary>
public sealed record BoardConfig
{
    // Singles and doubles
    public AdvanceRule Advance { get; init; } = AdvanceRule.UntilHit;

    public bool IncludeBull { get; init; } = true;

    /// <summary>Singles only: the double and triple of the number count as well.</summary>
    public bool AnyRing { get; init; }

    // Scoring and ladder
    public int Visits { get; init; } = 10;

    public int TargetSegment { get; init; } = 20;

    public int TargetMultiplier { get; init; } = 3;

    // Ladder
    public int StartScore { get; init; } = 21;

    // Checkout
    public IReadOnlyList<int> Scores { get; init; } = [];

    public int VisitsPerScore { get; init; } = 1;

    // Checkout and ladder
    public OutRule Out { get; init; } = OutRule.Double;

    // Records would otherwise compare lists by reference.
    public bool Equals(BoardConfig? other) => other is not null && ToString() == other.ToString() && Scores.SequenceEqual(other.Scores);

    public override int GetHashCode() => HashCode.Combine(Advance, Visits, TargetSegment, Scores.Count);
}

/// <summary>State of an exercise. All darts belong to a single leg.</summary>
/// <param name="Level">Ladder only: the score to check out, at the end the one reached.</param>
public sealed record BoardState(BoardConfig Config, Leg Leg, int Index, int Total, BoardTarget? Target, int? Rest, bool IsFinished, int? Level = null)
{
    public int DartCount => Leg.Visits.Sum(v => v.Darts.Count);

    public int Points => Leg.Visits.Sum(v => v.Points);

    public int Hits => Leg.Visits.Sum(v => v.Darts.Count(d => d.Target?.IsHitBy(d.Dart) == true));

    public int Successes => Leg.Visits.Count(v => v.ScoreAfter == 0);

    /// <summary>Highest score checked out in one visit.</summary>
    public int? HighFinish => Leg.Visits.Where(v => v.ScoreAfter == 0).Max(v => v.ScoreBefore);

    public IReadOnlyList<ThrownDart> CurrentDarts => Leg.Visits is [.., { IsComplete: false } visit] ? visit.Darts : [];
}

public abstract class BoardMode : IGameMode<BoardConfig, BoardState, ThrownDart>
{
    public static IReadOnlyList<BoardMode> All { get; } =
        [new SequenceMode(ModeKeys.BoardSingles, 1), new SequenceMode(ModeKeys.BoardDoubles, 2), new ScoringMode(), new CheckoutMode(), new LadderMode()];

    public abstract string Key { get; }

    public int Version => 1;

    public static BoardMode Get(string key) =>
        All.FirstOrDefault(m => m.Key == key) ?? throw new GameRuleException(GameRule.UnknownMode);

    public BoardState Start(BoardConfig config, int seatCount)
    {
        if (seatCount != 1)
        {
            throw new GameRuleException(GameRule.PlayerCount);
        }

        return Begin(config, new Leg(1, 1, 1, null, 0, null, []));
    }

    public BoardState Apply(BoardState state, ThrownDart input)
    {
        if (state.IsFinished)
        {
            throw new GameRuleException(GameRule.AlreadyFinished);
        }

        if (state.Leg.Visits.Count == 0)
        {
            state = state with { Leg = state.Leg with { StartedAt = input.At } };
        }

        state = Throw(state, input with { Target = state.Target });
        return state.IsFinished
            ? state with { Leg = state.Leg with { FinishedAt = input.At, Winner = 1 }, Target = null, Rest = null }
            : state;
    }

    protected abstract BoardState Begin(BoardConfig config, Leg leg);

    protected abstract BoardState Throw(BoardState state, ThrownDart input);

    /// <summary>Appends the dart to the current visit or to a new one.</summary>
    protected static (Leg Leg, Visit Visit) Append(Leg leg, ThrownDart input, int points, int? scoreBefore = null)
    {
        var isNew = leg.Visits.Count == 0 || leg.Visits[^1].IsComplete;
        var visit = isNew
            ? new Visit(1, leg.Visits.Count + 1, scoreBefore, scoreBefore, 0, false, false, [])
            : leg.Visits[^1];
        visit = visit with { Darts = visit.Darts.Add(input), Points = visit.Points + points };
        visit = visit with { IsComplete = visit.Darts.Count == 3 };
        return (Replace(isNew ? leg with { Visits = leg.Visits.Add(visit) } : leg, visit), visit);
    }

    /// <summary>Throws at the remaining score. The visit ends with a checkout, a bust or the third dart.</summary>
    protected static (Leg Leg, Visit Visit) ThrowAtRest(BoardState state, ThrownDart input)
    {
        var rest = state.Rest!.Value - input.Dart.Value;
        var (leg, visit) = Append(state.Leg, input, 0, state.Rest);
        var isWon = rest == 0 && Checkout.CanFinishWith(input.Dart, state.Config.Out);
        var isBust = !isWon && (rest <= 0 || (rest == 1 && state.Config.Out != OutRule.Single));
        var before = visit.ScoreBefore!.Value;
        visit = visit with
        {
            IsBust = isBust,
            ScoreAfter = isBust ? before : rest,
            Points = isBust ? 0 : before - rest,
            IsComplete = visit.IsComplete || isWon || isBust,
        };
        return (Replace(leg, visit), visit);
    }

    protected static Leg Replace(Leg leg, Visit visit) =>
        leg with { Visits = leg.Visits.SetItem(leg.Visits.Count - 1, visit) };
}

/// <summary>Hit the targets in order.</summary>
public sealed class SequenceMode(string key, int multiplier) : BoardMode
{
    public override string Key => key;

    protected override BoardState Begin(BoardConfig config, Leg leg) =>
        new(config, leg, 0, config.IncludeBull ? 21 : 20, TargetAt(config, 0), null, false);

    protected override BoardState Throw(BoardState state, ThrownDart input)
    {
        var isHit = input.Target!.Value.IsHitBy(input.Dart);
        var (leg, visit) = Append(state.Leg, input, isHit ? 1 : 0);
        var advance = state.Config.Advance == AdvanceRule.UntilHit ? isHit : visit.IsComplete;
        var index = state.Index + (advance ? 1 : 0);
        var isFinished = index == state.Total;
        if (isFinished && !visit.IsComplete)
        {
            leg = Replace(leg, visit with { IsComplete = true });
        }

        return state with
        {
            Leg = leg,
            Index = index,
            IsFinished = isFinished,
            Target = isFinished ? null : TargetAt(state.Config, index),
        };
    }

    private BoardTarget TargetAt(BoardConfig config, int index) =>
        new(index == 20 ? 25 : index + 1, multiplier == 1 && config.AnyRing ? null : multiplier);
}

/// <summary>Fixed number of visits at one target.</summary>
public sealed class ScoringMode : BoardMode
{
    public override string Key => ModeKeys.BoardScoring;

    protected override BoardState Begin(BoardConfig config, Leg leg)
    {
        if (config.Visits is < 1 or > 1000 || config.TargetMultiplier == 0 || !Dart.IsValid(config.TargetSegment, config.TargetMultiplier))
        {
            throw new GameRuleException(GameRule.TargetInvalid);
        }

        return new(config, leg, 0, config.Visits, new BoardTarget(config.TargetSegment, config.TargetMultiplier), null, false);
    }

    protected override BoardState Throw(BoardState state, ThrownDart input)
    {
        var (leg, visit) = Append(state.Leg, input, input.Dart.Value);
        var index = state.Index + (visit.IsComplete ? 1 : 0);
        return state with { Leg = leg, Index = index, IsFinished = index == state.Total };
    }
}

/// <summary>Check out given scores, with a fixed number of visits per score.</summary>
public sealed class CheckoutMode : BoardMode
{
    public override string Key => ModeKeys.BoardCheckout;

    /// <summary>Picks random scores that can be checked out with three darts.</summary>
    public static IReadOnlyList<int> PickScores(Random random, int count, int min, int max, OutRule rule)
    {
        var pool = Enumerable.Range(min, Math.Max(0, max - min + 1)).Where(s => Checkout.IsFinishable(s, 3, rule)).ToArray();
        return pool.Length == 0
            ? throw new GameRuleException(GameRule.NoCheckoutInRange)
            : [.. Enumerable.Range(0, count).Select(_ => pool[random.Next(pool.Length)])];
    }

    protected override BoardState Begin(BoardConfig config, Leg leg)
    {
        if (config.Scores.Count == 0 || config.VisitsPerScore is < 1 or > 10 || config.Scores.Any(s => !Checkout.IsFinishable(s, 3, config.Out)))
        {
            throw new GameRuleException(GameRule.NoCheckoutInRange);
        }

        return new(config, leg, 0, config.Scores.Count, null, config.Scores[0], false);
    }

    protected override BoardState Throw(BoardState state, ThrownDart input)
    {
        var (leg, visit) = ThrowAtRest(state, input);
        state = state with { Leg = leg, Rest = visit.ScoreAfter };
        if (!visit.IsComplete || (visit.ScoreAfter != 0 && VisitsOnCurrentScore(state) < state.Config.VisitsPerScore))
        {
            return state;
        }

        var index = state.Index + 1;
        var isFinished = index == state.Total;
        return state with { Index = index, IsFinished = isFinished, Rest = isFinished ? null : state.Config.Scores[index] };
    }

    /// <summary>Counts the visits since the score last changed.</summary>
    private static int VisitsOnCurrentScore(BoardState state)
    {
        var visits = 0;
        var index = 0;
        foreach (var visit in state.Leg.Visits)
        {
            visits++;
            if (index < state.Index && (visit.ScoreAfter == 0 || visits == state.Config.VisitsPerScore))
            {
                index++;
                visits = 0;
            }
        }

        return visits;
    }
}

/// <summary>"+10/-1": one visit per score. A checkout raises the next score by 10, a miss lowers it by 1.</summary>
public sealed class LadderMode : BoardMode
{
    public override string Key => ModeKeys.BoardLadder;

    /// <summary>
    /// Score after a visit. Scores that cannot be checked out with three darts are skipped downwards,
    /// so 159 is followed by 167. At both ends the score stays as it is.
    /// </summary>
    public static int Next(int score, bool isSuccess, OutRule rule)
    {
        for (var next = score + (isSuccess ? 10 : -1); next > 0; next--)
        {
            if (Checkout.IsFinishable(next, 3, rule))
            {
                return next;
            }
        }

        return score;
    }

    protected override BoardState Begin(BoardConfig config, Leg leg)
    {
        if (config.Visits is < 1 or > 1000 || !Checkout.IsFinishable(config.StartScore, 3, config.Out))
        {
            throw new GameRuleException(GameRule.NoCheckoutInRange);
        }

        return new(config, leg, 0, config.Visits, null, config.StartScore, false, config.StartScore);
    }

    protected override BoardState Throw(BoardState state, ThrownDart input)
    {
        var (leg, visit) = ThrowAtRest(state, input);
        if (!visit.IsComplete)
        {
            return state with { Leg = leg, Rest = visit.ScoreAfter };
        }

        var level = Next(state.Level!.Value, visit.ScoreAfter == 0, state.Config.Out);
        var index = state.Index + 1;
        return state with { Leg = leg, Index = index, IsFinished = index == state.Total, Rest = level, Level = level };
    }
}
