using DartsMaster.Application.Games;
using DartsMaster.Domain;
using DartsMaster.Domain.Board;
using DartsMaster.Domain.Mental;
using DartsMaster.Domain.Play;

namespace DartsMaster.UI.Tests;

/// <summary>Clock that the demo data moves forward from the past to the present.</summary>
public sealed class DemoClock : TimeProvider
{
    public TimeSpan Offset { get; set; }

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Offset;
}

/// <summary>Several weeks of invented sessions by a player who slowly improves.</summary>
public sealed class DemoData(TestApp app, DemoClock clock)
{
    private const int Days = 56;

    private static readonly int[] Ring = [20, 1, 18, 4, 13, 6, 10, 15, 2, 17, 3, 19, 7, 16, 8, 11, 14, 9, 12, 5];

    private readonly Random _random = new(7);

    private Guid Profile => app.Main.Profile!.Id;

    public async Task FillAsync(Guid opponent)
    {
        for (var day = Days; day >= 1; day -= _random.Next(2, 5))
        {
            clock.Offset = TimeSpan.FromDays(-day);
            var progress = 1 - ((double)day / Days);
            await PlayAsync(progress, day % 3 == 0 ? new NewPlayer(null, "Gast") : new NewPlayer(opponent, null));
            await ScoreAsync(progress);
            await CalculateAsync(progress);
            if (day % 2 == 0)
            {
                await DoublesAsync(progress);
            }
        }

        clock.Offset = TimeSpan.Zero;
    }

    /// <summary>Aims at a field and returns what is hit instead, depending on the skill.</summary>
    public Dart Throw(Dart target, double skill)
    {
        var chance = target.Multiplier switch { 3 => 0.10 + (0.16 * skill), 2 => 0.16 + (0.16 * skill), _ => 0.80 };
        if (_random.NextDouble() < chance)
        {
            return target;
        }

        if (target.Segment == 25)
        {
            return _random.NextDouble() < 0.4 ? new Dart(25, 1) : new Dart(Ring[_random.Next(20)], 1);
        }

        var side = Array.IndexOf(Ring, target.Segment) + (_random.Next(2) == 0 ? 1 : 19);
        return _random.NextDouble() switch
        {
            < 0.60 => new Dart(target.Segment, 1),
            < 0.90 => new Dart(Ring[side % 20], 1),
            _ => target.Multiplier == 2 ? Dart.Miss : new Dart(Ring[side % 20], target.Multiplier),
        };
    }

    private async Task PlayAsync(double progress, NewPlayer opponent)
    {
        var config = new X01Config { Sets = new Goal(GoalType.FirstTo, 1), Legs = new Goal(GoalType.FirstTo, 2) };
        var match = await app.Services.Matches.CreateAsync(config, [new NewPlayer(Profile, null), opponent]);
        while (match.WinnerSeat is null)
        {
            var target = match.CheckoutHint.Count > 0 ? Dart.Parse(match.CheckoutHint[0]) : new Dart(20, 3);
            var dart = Throw(target, match.CurrentSeat == 1 ? progress : 0.4);
            match = await app.Services.Matches.ThrowAsync(match.SessionId, match.DartIndex, dart.ToString());
        }

        await app.Services.Matches.CompleteAsync(match.SessionId);
    }

    private async Task ScoreAsync(double progress)
    {
        var run = await app.Services.Board.StartAsync(Profile, ModeKeys.BoardScoring, new BoardConfig());
        await FinishAsync(run, progress);
    }

    private async Task DoublesAsync(double progress)
    {
        var run = await app.Services.Board.StartAsync(Profile, ModeKeys.BoardDoubles, new BoardConfig { Advance = AdvanceRule.ThreeDarts });
        await FinishAsync(run, progress);
    }

    private async Task FinishAsync(BoardView run, double progress)
    {
        while (!run.IsFinished)
        {
            var dart = Throw(Dart.Parse(run.Target == "Bull" ? "D25" : run.Target!), progress);
            run = await app.Services.Board.ThrowAsync(run.SessionId, run.DartIndex, dart.ToString());
        }

        await app.Services.Board.CompleteAsync(run.SessionId);
    }

    private async Task CalculateAsync(double progress)
    {
        var task = await app.Services.Mental.StartAsync(Profile, ModeKeys.MentalRemaining, new MentalConfig { Tasks = 10 });
        while (task is not null)
        {
            var seconds = 9 - (4 * progress) + (3 * _random.NextDouble());
            var right = task.Remaining!.ScoreBefore - MentalTraining.Sum(task.Remaining);
            if (_random.NextDouble() < 0.35 - (0.25 * progress))
            {
                await app.Services.Mental.AnswerAsync(task.SessionId, task.No, new MentalAnswer(new RemainingAnswer(null, right + 10)), TimeSpan.FromSeconds(seconds));
                seconds += 3;
            }

            task = (await app.Services.Mental.AnswerAsync(
                task.SessionId, task.No, new MentalAnswer(new RemainingAnswer(null, right)), TimeSpan.FromSeconds(seconds))).Next;
        }
    }
}
