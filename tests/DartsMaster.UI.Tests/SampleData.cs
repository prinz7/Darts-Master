using DartsMaster.Application.Games;
using DartsMaster.Domain;
using DartsMaster.Domain.Board;
using DartsMaster.Domain.Mental;
using DartsMaster.Domain.Play;

namespace DartsMaster.UI.Tests;

public static class SampleData
{
    /// <summary>One solo match, one board exercise and one mental training run.</summary>
    public static async Task FillAsync(TestApp app)
    {
        var profile = app.Main.Profile!.Id;
        var match = await app.Services.Matches.CreateAsync(
            new X01Config { Sets = new Goal(GoalType.FirstTo, 1), Legs = new Goal(GoalType.FirstTo, 1) }, [new NewPlayer(profile, null)]);
        foreach (var dart in "T20 T20 T20 T20 S5 S1 T20 S20 S20 S20 D20 S0 S20 D18".Split(' '))
        {
            match = await app.Services.Matches.ThrowAsync(match.SessionId, match.DartIndex, dart == "S0" ? Dart.Miss.ToString() : dart);
            if (match.WinnerSeat is not null)
            {
                break;
            }
        }

        await (match.WinnerSeat is null ? app.Services.Matches.AbortAsync(match.SessionId) : app.Services.Matches.CompleteAsync(match.SessionId));

        var board = await app.Services.Board.StartAsync(profile, ModeKeys.BoardScoring, new BoardConfig { Visits = 2 });
        foreach (var dart in "T20 S20 S1 S5 T20 S20".Split(' '))
        {
            board = await app.Services.Board.ThrowAsync(board.SessionId, board.DartIndex, dart);
        }

        await app.Services.Board.CompleteAsync(board.SessionId);

        var task = await app.Services.Mental.StartAsync(profile, ModeKeys.MentalRemaining, new MentalConfig { Tasks = 3 });
        while (task is not null)
        {
            var right = task.Remaining!.ScoreBefore - MentalTraining.Sum(task.Remaining);
            if (task.No == 2)
            {
                await app.Services.Mental.AnswerAsync(task.SessionId, task.No, new MentalAnswer(new RemainingAnswer(null, right + 1)), TimeSpan.FromSeconds(3));
            }

            task = (await app.Services.Mental.AnswerAsync(task.SessionId, task.No, new MentalAnswer(new RemainingAnswer(null, right)), TimeSpan.FromSeconds(6))).Next;
        }
    }
}
