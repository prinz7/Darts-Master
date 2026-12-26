using DartsMaster.Domain.Play;
using DartsMaster.Domain.Statistics;

namespace DartsMaster.Domain.Tests;

public sealed class BotTests
{
    [Theory]
    [InlineData(25, 10)]
    [InlineData(40, 15)]
    [InlineData(60, 30)]
    [InlineData(80, 35)]
    [InlineData(100, 45)]
    public void Reaches_average_and_checkout_rate(int average, int checkout)
    {
        var stats = Play(new X01Config(), new BotLevel(average, checkout));
        Assert.InRange(stats.Average!.Value, average - 2.5, average + 2.5);
        Assert.InRange(stats.CheckoutRate!.Value * 100, checkout - 4, checkout + 4);
    }

    [Theory]
    [InlineData(InRule.Double, OutRule.Double)]
    [InlineData(InRule.Straight, OutRule.Single)]
    [InlineData(InRule.Straight, OutRule.Master)]
    public void Reaches_the_average_with_other_rules(InRule start, OutRule finish) =>
        Assert.InRange(Play(new X01Config { StartScore = 301, In = start, Out = finish }, new BotLevel(45, 30)).Average!.Value, 42, 48);

    [Theory]
    [InlineData(2)]
    [InlineData(10001)]
    public void Copes_with_extreme_settings(int startScore) =>
        Assert.NotNull(BotPlayer.Create(new X01Config { StartScore = startScore }, new BotLevel(120, 5)));

    [Fact]
    public void Knows_the_board()
    {
        Assert.Equal(["Bull", "S25", "T20", "D6", "S3", "S11", "0"], new[]
        {
            BotPlayer.At(0, 0), BotPlayer.At(0, 10), BotPlayer.At(0, 103), BotPlayer.At(166, 0), BotPlayer.At(0, -130), BotPlayer.At(-130, 0), BotPlayer.At(0, 171),
        }.Select(d => d == Dart.Bull ? "Bull" : d.ToString()));
    }

    [Theory]
    [InlineData(19, 25)]
    [InlineData(121, 25)]
    [InlineData(50, 4)]
    [InlineData(50, 101)]
    public void Rejects_impossible_levels(int average, int checkout)
    {
        var config = new X01Config { Bots = new Dictionary<int, BotLevel> { [1] = new(average, checkout) } };
        Assert.Equal(GameRule.BotRange, Assert.Throws<GameRuleException>(config.Validate).Rule);
    }

    private static X01Statistics Play(X01Config config, BotLevel level)
    {
        config = config with { Sets = new Goal(GoalType.FirstTo, 1), Legs = new Goal(GoalType.FirstTo, 1) };
        var bot = BotPlayer.Create(config, level);
        var random = new Random(42);
        var legs = new List<PlayerLeg>();
        for (var i = 0; i < 400; i++)
        {
            var state = X01Mode.Instance.Start(config, 1);
            while (!state.IsFinished)
            {
                state = X01Mode.Instance.Apply(state, new ThrownDart(bot.Throw(state, random), 0));
            }

            legs.Add(new PlayerLeg(config.StartScore, config.Out, true, 0, state.Legs[0].Visits, config.In));
        }

        return X01Statistics.Calculate(legs);
    }
}
