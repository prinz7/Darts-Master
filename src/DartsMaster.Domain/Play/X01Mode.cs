using System.Collections.Immutable;

namespace DartsMaster.Domain.Play;

/// <summary>Immutable state of an X01 match.</summary>
public sealed record X01State(X01Config Config, int SeatCount, ImmutableList<Leg> Legs, int? Winner)
{
    public bool IsFinished => Winner is not null;

    /// <summary>Current leg; after the match has ended, the last one.</summary>
    public Leg CurrentLeg => Legs[^1];

    public int DartCount => Legs.Sum(l => l.Visits.Sum(v => v.Darts.Count));

    /// <summary>Who throws next.</summary>
    public int CurrentSeat
    {
        get
        {
            var leg = CurrentLeg;
            return leg.Visits.Count == 0 ? leg.Starter
                : leg.Visits[^1].IsComplete ? (leg.Visits[^1].Seat % SeatCount) + 1
                : leg.Visits[^1].Seat;
        }
    }

    /// <summary>Darts of the current visit, empty before the first dart.</summary>
    public IReadOnlyList<ThrownDart> CurrentDarts =>
        CurrentLeg.Visits is [.., { IsComplete: false } visit] ? visit.Darts : [];

    public int Remaining(int seat) =>
        CurrentLeg.Visits.LastOrDefault(v => v.Seat == seat)?.ScoreAfter ?? Config.StartScore;

    public int LegsWon(int seat, int setNo) => Legs.Count(l => l.SetNo == setNo && l.Winner == seat);

    public int SetsWon(int seat) => Legs.Select(l => l.SetNo).Distinct().Count(s => X01Mode.SetWinner(this, s) == seat);

    /// <summary>Whether the participant has already opened the current leg with a double.</summary>
    public bool IsOpen(int seat) =>
        Config.In == InRule.Straight || Remaining(seat) != Config.StartScore;
}

/// <summary>X01 with sets and legs.</summary>
public sealed class X01Mode : IGameMode<X01Config, X01State, ThrownDart>
{
    public static X01Mode Instance { get; } = new();

    public string Key => ModeKeys.X01;

    public int Version => 1;

    public X01State Start(X01Config config, int seatCount)
    {
        config.Validate();
        if (seatCount is < 1 or > 8)
        {
            throw new GameRuleException(GameRule.PlayerCount);
        }

        return new X01State(config, seatCount, [new Leg(1, 1, 1, null, 0, null, [])], null);
    }

    public X01State Apply(X01State state, ThrownDart input)
    {
        if (state.IsFinished)
        {
            throw new GameRuleException(GameRule.AlreadyFinished);
        }

        var leg = state.CurrentLeg;
        var seat = state.CurrentSeat;
        if (leg.Visits.Count == 0)
        {
            leg = leg with { StartedAt = input.At };
        }

        var isNew = leg.Visits.Count == 0 || leg.Visits[^1].IsComplete;
        var before = isNew ? state.Remaining(seat) : leg.Visits[^1].ScoreBefore!.Value;
        var visit = isNew
            ? new Visit(seat, leg.Visits.Count(v => v.Seat == seat) + 1, before, before, 0, false, false, [])
            : leg.Visits[^1];

        var isOpen = state.IsOpen(seat) || input.Dart.IsDouble;
        var rest = visit.ScoreAfter!.Value - (isOpen ? input.Dart.Value : 0);
        var isBust = IsBust(rest, input.Dart, state.Config.Out);
        var isWon = rest == 0 && !isBust;
        var darts = visit.Darts.Add(input);
        visit = visit with
        {
            Darts = darts,
            IsBust = isBust,
            ScoreAfter = isBust ? before : rest,
            Points = isBust ? 0 : before - rest,
            IsComplete = isBust || isWon || darts.Count == 3,
        };
        leg = leg with
        {
            Visits = isNew ? leg.Visits.Add(visit) : leg.Visits.SetItem(leg.Visits.Count - 1, visit),
            Winner = isWon ? seat : null,
            FinishedAt = isWon ? input.At : null,
        };

        state = state with { Legs = state.Legs.SetItem(state.Legs.Count - 1, leg) };
        return isWon ? Advance(state) : state;
    }

    /// <summary>Winner of a set, null while it is undecided.</summary>
    internal static int? SetWinner(X01State state, int setNo)
    {
        var wins = Enumerable.Range(1, state.SeatCount).Select(s => state.LegsWon(s, setNo)).ToArray();
        var top = wins.Max();
        var target = state.Config.Legs.Target;
        if (top < target)
        {
            return null;
        }

        var lead = top - wins.OrderDescending().Skip(1).FirstOrDefault();
        var rule = state.Config.FinalSet;
        var isWon = state.SeatCount == 1
            || rule.WinBy == 1
            || lead >= rule.WinBy
            || top > rule.SuddenDeathAt
            || !IsDecidingSet(state, setNo);
        return isWon ? Array.IndexOf(wins, top) + 1 : null;
    }

    internal static bool IsBust(int rest, Dart dart, OutRule rule) =>
        rest < 0
        || (rest == 1 && rule != OutRule.Single)
        || (rest == 0 && !Checkout.CanFinishWith(dart, rule));

    /// <summary>Deciding set: at least two players would win the match with this set.</summary>
    private static bool IsDecidingSet(X01State state, int setNo)
    {
        var needed = state.Config.Sets.Target - 1;
        return Enumerable.Range(1, state.SeatCount)
            .Count(seat => Enumerable.Range(1, setNo - 1).Count(s => SetWinner(state, s) == seat) == needed) >= 2;
    }

    private static X01State Advance(X01State state)
    {
        var last = state.CurrentLeg;
        if (SetWinner(state, last.SetNo) is not { } setWinner)
        {
            return AddLeg(state, last.SetNo, last.LegNo + 1);
        }

        return state.SetsWon(setWinner) >= state.Config.Sets.Target
            ? state with { Winner = setWinner }
            : AddLeg(state, last.SetNo + 1, 1);
    }

    private static X01State AddLeg(X01State state, int setNo, int legNo)
    {
        var starter = ((setNo - 1 + legNo - 1) % state.SeatCount) + 1;
        var startedAt = state.CurrentLeg.FinishedAt!.Value;
        return state with { Legs = state.Legs.Add(new Leg(setNo, legNo, starter, null, startedAt, null, [])) };
    }
}
