using System.Collections.Immutable;

namespace DartsMaster.Domain;

/// <summary>Target in training. Without a multiplier every ring counts.</summary>
public readonly record struct BoardTarget(int Segment, int? Multiplier)
{
    public bool IsHitBy(Dart dart) =>
        !dart.IsMiss && dart.Segment == Segment && (Multiplier is null || Multiplier == dart.Multiplier);

    public override string ToString() => Multiplier is { } multiplier
        ? Segment == 25 && multiplier == 2 ? "Bull" : new Dart(Segment, multiplier).ToString()
        : Segment == 25 ? "Bull/25" : Segment.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>A dart with its time (Unix milliseconds).</summary>
public sealed record ThrownDart(Dart Dart, long At, BoardTarget? Target = null, bool? CheckoutAttempt = null);

/// <summary>A visit of up to three darts.</summary>
public sealed record Visit(
    int Seat,
    int VisitNo,
    int? ScoreBefore,
    int? ScoreAfter,
    int Points,
    bool IsBust,
    bool IsComplete,
    ImmutableList<ThrownDart> Darts)
{
    public bool SameAs(Visit other) =>
        this with { Darts = other.Darts } == other && Darts.SequenceEqual(other.Darts);
}

/// <summary>A leg. Training sessions consist of exactly one leg.</summary>
public sealed record Leg(
    int SetNo,
    int LegNo,
    int Starter,
    int? Winner,
    long StartedAt,
    long? FinishedAt,
    ImmutableList<Visit> Visits);
