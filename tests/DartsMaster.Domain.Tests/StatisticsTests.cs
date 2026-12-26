using DartsMaster.Domain.Play;
using DartsMaster.Domain.Statistics;

namespace DartsMaster.Domain.Tests;

public class StatisticsTests
{
    private static X01Statistics Stats(X01Config config, params string[] darts)
    {
        var state = RulesTests.Play(config with { Sets = new(GoalType.FirstTo, 9), Legs = new(GoalType.FirstTo, 9) }, 1, darts);
        return X01Statistics.Calculate(
            [.. state.Legs.Where(l => l.Visits.Count > 0).Select(l => new PlayerLeg(config.StartScore, config.Out, l.Winner == 1, 0, l.Visits, config.In))]);
    }

    [Fact]
    public void Nine_darter()
    {
        var stats = Stats(new X01Config(), RulesTests.Leg9);
        Assert.Equal(167, stats.Average!.Value, 6);
        Assert.Equal(167, stats.FirstNineAverage!.Value, 6);
        Assert.Equal((2, 1, 141, 9), (stats.Count180, stats.Count140, stats.HighFinish, stats.BestLegs[501]));
        Assert.Equal((1, 1), (stats.CheckoutAttempts, stats.CheckoutHits));
        Assert.Equal(0, stats.TriplelessVisits);
    }

    [Fact]
    public void Bust_counts_three_darts_and_no_points()
    {
        // 60: S20, S20, then bust from 20; afterwards S20 D20.
        var stats = Stats(new X01Config { StartScore = 60 }, "S20", "T20", "S20", "D20");
        Assert.Equal(5, stats.Darts);
        Assert.Equal(36, stats.Average!.Value, 6);
        // Both second darts were thrown at 40, where a double was possible.
        Assert.Equal((2, 0.5), (stats.CheckoutAttempts, stats.CheckoutRate));
        Assert.Equal("1/2", $"{stats.CheckoutRatio}");
    }

    [Fact]
    public void Fifty_counts_as_attempt_only_on_bull_or_last_dart()
    {
        Assert.Equal(0, Stats(new X01Config { StartScore = 50 }, "S10").CheckoutAttempts);
        Assert.Equal(1, Stats(new X01Config { StartScore = 50 }, "S25").CheckoutAttempts);
        Assert.Equal(1, Stats(new X01Config { StartScore = 50 }, "0", "0", "S10").CheckoutAttempts);
    }

    [Fact]
    public void Tripleless_only_counts_above_170()
    {
        var stats = Stats(new X01Config { StartScore = 301 }, "S20", "S20", "S20", "T20", "S1", "S1", "S20", "S20", "S20");
        // Score before: 301, 241, 179
        Assert.Equal((3, 2), (stats.ScoringVisits, stats.TriplelessVisits));
        stats = Stats(new X01Config { StartScore = 170 }, "S20", "S20", "S20");
        Assert.Null(stats.TriplelessRate);
    }

    [Fact]
    public void Double_in_darts_before_opening_count_without_points()
    {
        var stats = Stats(new X01Config { StartScore = 101, In = InRule.Double }, "S20", "0", "D10");
        Assert.Equal((3, 20), (stats.Darts, stats.Points));
    }

    [Fact]
    public void Empty_input_gives_no_rates()
    {
        var stats = X01Statistics.Calculate([]);
        Assert.Null(stats.Average);
        Assert.Null(stats.CheckoutRate);
        Assert.Null(stats.CheckoutRatio);
        Assert.Null(BoardStatistics.Calculate([]).HitRate);
        Assert.Null(MentalStatistics.Calculate([], 50).MedianSeconds);
    }

    [Fact]
    public void Board_statistics_show_misses()
    {
        var target = new BoardTarget(20, 3);
        Visit visit = new(1, 1, null, null, 85, false, true,
            [new(new Dart(20, 3), 1, target), new(new Dart(20, 1), 2, target), new(new Dart(5, 1), 3, target)]);
        var stats = BoardStatistics.Calculate([new BoardRun(ModeKeys.BoardScoring, true, false, [visit, visit])]);
        Assert.Equal((85.0, 85), (stats.ScoringAverage, stats.BestScoringVisit));
        Assert.Equal(1 / 3.0, stats.HitRate!.Value, 6);
        Assert.Equal("S20", Assert.Single(stats.Targets).MostFrequentMiss);
    }

    [Fact]
    public void Mental_statistics()
    {
        var stats = MentalStatistics.Calculate(
            [
                new("96", 96, true, 0, true, 2000),
                new("96", 96, true, 2, false, 6000),
                new("130", 130, false, 1, false, 9000),
            ],
            50);
        Assert.Equal((3, 2, 1 / 3.0, 1.0, 4.0), (stats.Tasks, stats.Solved, stats.FirstTryRate, stats.ErrorsPerTask, stats.MedianSeconds));
        Assert.Equal([("130", 2), ("96", 2)], stats.Hardest);
        Assert.Equal([50, 100], stats.Ranges.Select(r => r.From));
    }
}
