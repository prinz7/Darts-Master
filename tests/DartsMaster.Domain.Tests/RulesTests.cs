using DartsMaster.Domain.Board;
using DartsMaster.Domain.Mental;
using DartsMaster.Domain.Play;
using DartsMaster.Domain.Statistics;

namespace DartsMaster.Domain.Tests;

public class RulesTests
{
    internal static readonly string[] Leg9 = ["T20", "T20", "T20", "T20", "T20", "T20", "T20", "T19", "D12"];

    private static readonly X01Config OneLeg = new() { Sets = new(GoalType.FirstTo, 1), Legs = new(GoalType.FirstTo, 1) };

    internal static X01State Play(X01Config config, int seats, params string[] darts) =>
        X01Mode.Instance.Replay(config, seats, darts.Select((d, i) => new ThrownDart(Dart.Parse(d), i + 1)));

    [Theory]
    [InlineData("T20", 60)]
    [InlineData("d16", 32)]
    [InlineData("5", 5)]
    [InlineData("Bull", 50)]
    [InlineData("25", 25)]
    [InlineData("0", 0)]
    public void Reads_darts(string text, int value) => Assert.Equal(value, Dart.Parse(text).Value);

    [Theory]
    [InlineData("T25")]
    [InlineData("21")]
    [InlineData("D0")]
    [InlineData("X5")]
    [InlineData("")]
    [InlineData("-5")]
    public void Rejects_invalid_darts(string text) => Assert.False(Dart.TryParse(text, out _));

    [Fact]
    public void Double_out_cannot_finish_the_bogey_numbers()
    {
        int[] impossible = [.. Enumerable.Range(2, 169).Where(s => !Checkout.IsFinishable(s, 3, OutRule.Double))];
        Assert.Equal([159, 162, 163, 165, 166, 168, 169], impossible);
        Assert.False(Checkout.IsFinishable(171, 3, OutRule.Double));
        Assert.False(Checkout.IsFinishable(1, 3, OutRule.Double));
        Assert.True(Checkout.IsFinishable(180, 3, OutRule.Master));
    }

    [Theory]
    [InlineData(170, "T20 T20 D25")]
    [InlineData(40, "D20")]
    [InlineData(100, "T20 D20")]
    [InlineData(96, "T20 D18")]
    [InlineData(60, "S20 D20")]
    [InlineData(3, "S1 D1")]
    public void Recommends_common_routes(int score, string route) =>
        Assert.Equal(route, string.Join(' ', Checkout.Recommend(score, 3, OutRule.Double)!));

    [Fact]
    public void Every_recommendation_is_valid()
    {
        foreach (var rule in Enum.GetValues<OutRule>())
        {
            for (var score = 1; score <= 180; score++)
            {
                if (Checkout.Recommend(score, 3, rule) is { } route)
                {
                    Assert.True(Checkout.IsValidRoute(score, route, 3, rule), $"{score} {rule}");
                }
            }
        }
    }

    [Theory]
    [InlineData(40, "S20 S20", false)]
    [InlineData(40, "D20 0", false)]
    [InlineData(41, "S20 S20 S1", false)]
    [InlineData(41, "S1 D20", true)]
    [InlineData(5, "S4 D2", false)]
    public void Validates_routes(int score, string route, bool valid) =>
        Assert.Equal(valid, Checkout.IsValidRoute(score, [.. route.Split(' ').Select(Dart.Parse)], 3, OutRule.Double));

    [Fact]
    public void Nine_darter_wins_the_leg()
    {
        var state = Play(OneLeg, 1, Leg9);
        Assert.Equal(1, state.Winner);
        Assert.Equal([180, 180, 141], state.CurrentLeg.Visits.Select(v => v.Points));
    }

    [Theory]
    [InlineData("S2 S2", 1)] // 5 - 4 = 1
    [InlineData("S3 S2", 0)] // 0 without a double
    [InlineData("S20", 0)]
    public void Bust_restores_the_score(string darts, int _)
    {
        var state = Play(OneLeg with { StartScore = 5 }, 2, darts.Split(' '));
        Assert.True(state.CurrentLeg.Visits[0].IsBust);
        Assert.Equal(5, state.Remaining(1));
        Assert.Equal(2, state.CurrentSeat);
    }

    [Fact]
    public void Single_out_allows_rest_one()
    {
        var state = Play(OneLeg with { StartScore = 5, Out = OutRule.Single }, 1, "S4", "S1");
        Assert.True(state.IsFinished);
    }

    [Fact]
    public void Double_in_scores_only_from_the_opening_double()
    {
        var state = Play(OneLeg with { In = InRule.Double }, 1, "T20", "D10", "T20");
        Assert.Equal(501 - 80, state.Remaining(1));
        Assert.Equal(80, state.CurrentLeg.Visits[0].Points);
    }

    [Fact]
    public void Starter_alternates_by_leg_and_by_set()
    {
        var config = new X01Config { StartScore = 2, Sets = new(GoalType.FirstTo, 2), Legs = new(GoalType.FirstTo, 2) };
        // Whoever starts a leg wins it immediately.
        var state = Play(config, 2, "D1", "D1", "D1", "D1");
        Assert.Equal([1, 2, 1, 2], state.Legs.Take(4).Select(l => l.Starter));
        Assert.Equal((2, 1), (state.Legs[3].SetNo, state.Legs[3].LegNo));
        Assert.Equal(1, state.SetsWon(1));
    }

    [Fact]
    public void Final_set_needs_two_clear_legs_until_sudden_death()
    {
        var config = X01Config.WorldChampionship(2) with { StartScore = 2, Sets = new(GoalType.FirstTo, 1) };
        var state = Play(config, 2, "D1", "D1", "D1", "D1", "D1"); // 3:2
        Assert.False(state.IsFinished);
        state = Play(config, 2, [.. Enumerable.Repeat("D1", 10)]); // 5:5
        Assert.False(state.IsFinished);
        state = Play(config, 2, [.. Enumerable.Repeat("D1", 11)]);
        Assert.Equal(1, state.Winner);
    }

    [Fact]
    public void No_margin_applies_outside_the_deciding_set()
    {
        var config = X01Config.WorldChampionship(2) with { StartScore = 2 };
        var state = Play(config, 2, "D1", "D1", "D1", "D1", "D1");
        Assert.Equal(1, state.SetsWon(1));
        Assert.Equal(2, state.CurrentLeg.SetNo);
    }

    [Fact]
    public void Finished_match_rejects_more_darts()
    {
        Assert.Throws<GameRuleException>(() => Play(OneLeg, 1, [.. Leg9, "S1"]));
        Assert.Throws<GameRuleException>(() => Play(new X01Config { Legs = new(GoalType.BestOf, 4) }, 1));
    }

    private static BoardState Train(string mode, BoardConfig config, params string[] darts) =>
        BoardMode.Get(mode).Replay(config, 1, darts.Select((d, i) => new ThrownDart(Dart.Parse(d), i + 1)));

    [Fact]
    public void Singles_stay_until_hit()
    {
        var state = Train(ModeKeys.BoardSingles, new BoardConfig { IncludeBull = false }, "S1", "T2", "S2", "S3");
        Assert.Equal(3, state.Index);
        Assert.Equal(3, state.Hits);
        Assert.Equal(new BoardTarget(4, 1), state.Target);
        var all = Train(ModeKeys.BoardSingles, new BoardConfig(), [.. Enumerable.Range(1, 20).Select(i => $"S{i}"), "25"]);
        Assert.True(all.IsFinished);
        Assert.True(Train(ModeKeys.BoardSingles, new BoardConfig { AnyRing = true }, "T1").Index == 1);
    }

    [Fact]
    public void Doubles_with_three_darts_per_field()
    {
        var config = new BoardConfig { IncludeBull = false, Advance = AdvanceRule.ThreeDarts };
        var state = Train(ModeKeys.BoardDoubles, config, "D1", "D1", "0", "D2");
        Assert.Equal((1, 3), (state.Index, state.Hits));
        Assert.True(Train(ModeKeys.BoardDoubles, config, [.. Enumerable.Repeat("0", 60)]).IsFinished);
    }

    [Fact]
    public void Scoring_ends_after_the_visits()
    {
        var state = Train(ModeKeys.BoardScoring, new BoardConfig { Visits = 2 }, "T20", "S20", "S1", "T20", "T20", "T20");
        Assert.True(state.IsFinished);
        Assert.Equal((261, 4), (state.Points, state.Hits));
    }

    [Fact]
    public void Checkout_training_moves_on_after_success_or_last_visit()
    {
        var config = new BoardConfig { Scores = [40, 60, 32], VisitsPerScore = 2 };
        var state = Train(ModeKeys.BoardCheckout, config, "S20", "D10");
        Assert.Equal((1, 60, 1), (state.Index, state.Rest, state.Successes));
        state = Train(ModeKeys.BoardCheckout, config, "S20", "D10", "S20", "S20", "S20"); // Bust back to 60
        Assert.Equal((1, 60), (state.Index, state.Rest));
        state = Train(ModeKeys.BoardCheckout, config, "S20", "D10", "S20", "S20", "S20", "0", "0", "0");
        Assert.Equal((2, 32), (state.Index, state.Rest));
        state = Train(ModeKeys.BoardCheckout, config, "S20", "D10", "S20", "S20", "S20", "0", "0", "0", "0", "0", "S16", "D8");
        Assert.True(state.IsFinished);
        Assert.Equal(2, state.Successes);
    }

    [Fact]
    public void Checkout_training_with_equal_scores_counts_visits_correctly()
    {
        var state = Train(ModeKeys.BoardCheckout, new BoardConfig { Scores = [40, 40, 40], VisitsPerScore = 1 }, "0", "0", "0", "D20");
        Assert.Equal((2, 1), (state.Index, state.Successes));
    }

    [Fact]
    public void Ladder_goes_up_by_ten_and_down_by_one()
    {
        var config = new BoardConfig { Visits = 4 };
        var state = Train(ModeKeys.BoardLadder, config, "S5");
        Assert.Equal((21, 16, 0), (state.Level, state.Rest, state.Index));
        state = Train(ModeKeys.BoardLadder, config, "S5", "D8");
        Assert.Equal((31, 31, 1, 21), (state.Level, state.Rest, state.Index, state.HighFinish));
        state = Train(ModeKeys.BoardLadder, config, "S5", "D8", "S15", "T20"); // Bust
        Assert.Equal((30, 30, 2), (state.Level, state.Rest, state.Index));
        state = Train(ModeKeys.BoardLadder, config, "S5", "D8", "S15", "T20", "S10", "0", "S10"); // 10 left
        Assert.Equal((29, 3, false), (state.Level, state.Index, state.IsFinished));
        state = Train(ModeKeys.BoardLadder, config, "S5", "D8", "S15", "T20", "S10", "0", "S10", "S9", "D10");
        Assert.Equal((39, 2, 29, true), (state.Level, state.Successes, state.HighFinish, state.IsFinished));
        Assert.Null(state.Rest);
        Assert.Equal(39, new BoardRun(ModeKeys.BoardLadder, true, false, state.Leg.Visits).LadderEnd);
        Assert.Null(new BoardRun(ModeKeys.BoardLadder, false, false, state.Leg.Visits).LadderEnd);
        Assert.Throws<GameRuleException>(() => Train(ModeKeys.BoardLadder, new BoardConfig { StartScore = 169 }));
    }

    [Theory]
    [InlineData(149, true, OutRule.Double, 158)]
    [InlineData(159, true, OutRule.Double, 167)]
    [InlineData(170, true, OutRule.Double, 170)]
    [InlineData(170, false, OutRule.Double, 167)]
    [InlineData(164, false, OutRule.Double, 161)]
    [InlineData(2, false, OutRule.Double, 2)]
    [InlineData(2, false, OutRule.Single, 1)]
    public void Ladder_skips_scores_without_a_checkout(int score, bool isSuccess, OutRule rule, int next) =>
        Assert.Equal(next, LadderMode.Next(score, isSuccess, rule));

    [Fact]
    public void Mental_tasks_are_always_solvable()
    {
        var random = new Random(1);
        for (var i = 0; i < 500; i++)
        {
            var remaining = MentalTraining.NextRemaining(random, new MentalConfig { MinScore = 40, MaxScore = 200 });
            var sum = MentalTraining.Sum(remaining);
            Assert.True(remaining.ScoreBefore - sum >= 2);
            Assert.True(MentalTraining.IsCorrect(remaining, new RemainingAnswer(sum, remaining.ScoreBefore - sum), AskFor.Both));
            Assert.False(MentalTraining.IsCorrect(remaining, new RemainingAnswer(sum, null), AskFor.Both));

            var checkout = MentalTraining.NextCheckout(random, new MentalConfig { MinScore = 2, MaxScore = 170 });
            var route = Checkout.Recommend(checkout.Score, 3, OutRule.Double)!;
            Assert.True(MentalTraining.IsCorrect(checkout, new CheckoutAnswer([.. route.Select(d => d.ToString())])));
        }

        Assert.Throws<GameRuleException>(() => new MentalConfig { MinScore = 168, MaxScore = 169 }.Validate(ModeKeys.MentalCheckout));
    }
}
