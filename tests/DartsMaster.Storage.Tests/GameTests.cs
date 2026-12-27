using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Statistics;
using DartsMaster.Domain;
using DartsMaster.Domain.Board;
using DartsMaster.Domain.Mental;
using DartsMaster.Domain.Play;

namespace DartsMaster.Storage.Tests;

public class GameTests
{
    private static double? Value(StatisticsReport report, string key) => report.Metrics.Single(m => m.Key == key).Value;

    [Fact]
    public async Task Match_resumes_after_a_crash_and_can_be_undone_across_visits_and_legs()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var config = new X01Config { StartScore = 20, Legs = new(GoalType.FirstTo, 2), Sets = new(GoalType.FirstTo, 1) };
        var view = await db.PlayAsync(config, [new(max.Id, null), new(null, "Tom")], "S1", "S1", "S2", "S4", "D8");
        Assert.Equal((2, 1), (view.LegNo, view.Players[1].LegsWon));

        db.Reopen();
        var active = Assert.Single(await db.Matches.ListActiveAsync(max.Id));
        Assert.Equal(["Max", "Tom"], active.Names.Select(n => n.Name));
        view = await db.Matches.GetAsync(active.SessionId);
        Assert.Equal((5, 2), (view.DartIndex, view.LegNo));

        for (var i = 5; i > 1; i--)
        {
            view = await db.Matches.UndoAsync(view.SessionId, i);
        }

        Assert.Equal((1, 1, 1, 19), (view.LegNo, view.CurrentSeat, view.DartIndex, view.Players[0].Remaining));
        Assert.Equal(1, await db.CountAsync("SELECT count(*) FROM dart"));
        Assert.Equal(1, await db.CountAsync("SELECT count(*) FROM leg"));
    }

    [Fact]
    public async Task Repeated_throw_is_not_stored_twice()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var view = await db.PlayAsync(TestDatabase.OneLeg, [new(max.Id, null)], "T20");
        var error = await Assert.ThrowsAsync<AppException>(() => db.Matches.ThrowAsync(view.SessionId, 0, "T20"));
        Assert.Equal(AppError.Conflict, error.Error);
        Assert.Equal(1, await db.CountAsync("SELECT count(*) FROM dart"));
    }

    [Fact]
    public async Task Winning_dart_can_be_undone_until_the_match_is_completed()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var view = await db.PlayAsync(TestDatabase.OneLeg, [new(max.Id, null)], TestDatabase.Leg9);
        Assert.Equal(1, view.WinnerSeat);
        view = await db.Matches.UndoAsync(view.SessionId, 9);
        Assert.Null(view.WinnerSeat);
        await Assert.ThrowsAsync<AppException>(() => db.Matches.CompleteAsync(view.SessionId));
    }

    [Fact]
    public async Task Guests_leave_no_trace()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var view = await db.PlayAsync(
            TestDatabase.OneLeg,
            [new(max.Id, null), new(null, "GeheimerGast")],
            "T20", "T20", "T20", "T17", "T17", "T17", "T20", "T20", "T20", "T17", "T17", "T17", "T20", "T19", "D12");
        await db.Matches.CompleteAsync(view.SessionId);
        Assert.Equal(9, await db.CountAsync("SELECT count(*) FROM dart"));
        Assert.Equal(0, await db.CountAsync("SELECT count(*) FROM participant WHERE guest_name IS NOT NULL"));
        db.Database.Dispose();
        Assert.DoesNotContain("GeheimerGast", System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(db.File)));
        db.Reopen();

        var play = await db.Statistics.GetPlayAsync(max.Id, new StatisticsFilter());
        Assert.Equal((167.0, 1.0), (Value(play, "Average")!.Value, Value(play, "WinRate")!.Value));
        Assert.Equal(SessionResult.Won, Assert.Single(await db.Statistics.GetHistoryAsync(max.Id, new StatisticsFilter())).Result);
    }

    [Fact]
    public async Task Guest_only_and_empty_aborted_sessions_are_removed()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var guests = await db.PlayAsync(TestDatabase.OneLeg, [new(null, "A"), new(null, "B")], "T20");
        await db.Matches.AbortAsync(guests.SessionId);
        var empty = await db.PlayAsync(TestDatabase.OneLeg, [new(max.Id, null)]);
        await db.Matches.AbortAsync(empty.SessionId);
        Assert.Equal(0, await db.CountAsync("SELECT count(*) FROM session"));
    }

    [Fact]
    public async Task Both_profiles_get_their_own_statistics()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var eva = await db.Profiles.CreateAsync("Eva");
        var view = await db.PlayAsync(TestDatabase.OneLeg with { StartScore = 40 }, [new(max.Id, null), new(eva.Id, null)], "S20", "0", "0", "D20");
        await db.Matches.CompleteAsync(view.SessionId);
        var maxPlay = await db.Statistics.GetPlayAsync(max.Id, new StatisticsFilter());
        var evaPlay = await db.Statistics.GetPlayAsync(eva.Id, new StatisticsFilter());
        Assert.Equal((0.0, 0.0), (Value(maxPlay, "WinRate"), Value(maxPlay, "CheckoutRate")));
        Assert.Equal((1.0, 1.0), (Value(evaPlay, "WinRate"), Value(evaPlay, "CheckoutRate")));
        Assert.Equal(20, Value(maxPlay, "Average"));
        Assert.Null(Value(await db.Statistics.GetPlayAsync(max.Id, new StatisticsFilter(Opponents: OpponentFilter.Solo)), "Average"));
        Assert.Null(Value(await db.Statistics.GetPlayAsync(max.Id, new StatisticsFilter(StartScore: 501)), "Average"));
    }

    [Fact]
    public async Task Deleted_session_no_longer_counts_for_anyone()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var eva = await db.Profiles.CreateAsync("Eva");
        var test = await db.PlayAsync(TestDatabase.OneLeg with { StartScore = 40 }, [new(max.Id, null), new(eva.Id, null)], "S20", "0", "0", "D20");
        await Assert.ThrowsAsync<AppException>(() => db.Statistics.DeleteSessionAsync(test.SessionId));
        await db.Matches.CompleteAsync(test.SessionId);
        var kept = await db.SoloAsync(max.Id);

        await db.Statistics.DeleteSessionAsync(test.SessionId);
        await db.Statistics.DeleteSessionAsync(test.SessionId);
        Assert.Equal(kept, Assert.Single(await db.Statistics.GetHistoryAsync(max.Id, new StatisticsFilter())).SessionId);
        Assert.Empty(await db.Statistics.GetHistoryAsync(eva.Id, new StatisticsFilter()));
        Assert.Equal(167, Value(await db.Statistics.GetPlayAsync(max.Id, new StatisticsFilter()), "Average"));
        Assert.Equal((1, 9), (await db.CountAsync("SELECT count(*) FROM leg"), await db.CountAsync("SELECT count(*) FROM dart")));
    }

    [Fact]
    public async Task Period_compares_with_the_previous_one()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        await db.SoloAsync(max.Id);
        db.Clock.Advance(TimeSpan.FromDays(10));
        var view = await db.PlayAsync(TestDatabase.OneLeg, [new(max.Id, null)], "S20", "S20", "S20");
        await db.Matches.AbortAsync(view.SessionId);
        var play = await db.Statistics.GetPlayAsync(max.Id, new StatisticsFilter(Days: 7));
        var average = play.Metrics.Single(m => m.Key == "Average");
        Assert.Equal((60.0, 167.0), (average.Value, average.Previous));
        Assert.Null(Value(play, "WinRate"));
        Assert.Equal(2, (await db.Statistics.GetPlayAsync(max.Id, new StatisticsFilter())).Trends[0].Points.Count);
    }

    [Fact]
    public async Task Last_sessions_are_shown_one_by_one_and_compared_with_those_before()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        foreach (var score in new[] { 20, 5, 1 })
        {
            // All on the same day. The match against a guest does not use up one of the last matches played alone.
            await PlayAsync([new(max.Id, null)], $"S{score}");
            await PlayAsync([new(max.Id, null), new(null, "Gast")], "S7");
        }

        Assert.Single((await db.Statistics.GetPlayAsync(max.Id, new StatisticsFilter(Days: 7))).Trends[0].Points);
        var solo = new StatisticsFilter(Opponents: OpponentFilter.Solo);
        var two = await db.Statistics.GetPlayAsync(max.Id, solo with { Last = 2 });
        Assert.Equal([15.0, 3.0], two.Trends[0].Points.Select(p => p.Value));
        Assert.True(two.Trends[0].Points[0].At < two.Trends[0].Points[1].At);
        var average = two.Metrics.Single(m => m.Key == "Average");
        Assert.Equal((9.0, 60.0), (average.Value, average.Previous));
        Assert.Null(two.Metrics.Single(m => m.Key == "Darts").Previous);

        var one = await db.Statistics.GetPlayAsync(max.Id, solo with { Last = 1 });
        Assert.Equal(3, one.Metrics.Single(m => m.Key == "Darts").Previous);
        Assert.Equal(3, (await db.Statistics.GetPlayAsync(max.Id, solo with { Last = 10 })).Trends[0].Points.Count);
        Assert.Equal(2, (await db.Statistics.GetHistoryAsync(max.Id, new StatisticsFilter(Last: 2))).Count);

        async Task PlayAsync(IReadOnlyList<NewPlayer> players, string dart)
        {
            db.Clock.Advance(TimeSpan.FromMinutes(1));
            var view = await db.PlayAsync(TestDatabase.OneLeg, players, dart, dart, dart);
            await db.Matches.AbortAsync(view.SessionId);
        }
    }

    [Fact]
    public async Task Board_training_is_stored_and_evaluated()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var view = await db.Board.StartAsync(max.Id, ModeKeys.BoardSingles, new BoardConfig { IncludeBull = false });
        view = await db.Board.ThrowAsync(view.SessionId, 0, "S5");
        db.Reopen();
        view = await db.Board.GetAsync(view.SessionId);
        for (var field = 1; field <= 20; field++)
        {
            view = await db.Board.ThrowAsync(view.SessionId, view.DartIndex, $"S{field}");
        }

        Assert.True(view.IsFinished);
        await db.Board.CompleteAsync(view.SessionId);
        var report = await db.Statistics.GetBoardAsync(max.Id, new StatisticsFilter(ModeKey: ModeKeys.BoardSingles));
        Assert.Equal((21.0, 20 / 21.0), (Value(report, "BestRunDarts"), Value(report, "BoardHitRate")));
        Assert.Equal("S5", report.Tables[0].Rows[0][4].Text);

        var checkout = await db.Board.StartAsync(max.Id, ModeKeys.BoardCheckout, new BoardConfig(), new CheckoutRange(5, 40, 60));
        Assert.InRange(checkout.Rest!.Value, 40, 60);
        Assert.NotEmpty(checkout.CheckoutHint);
    }

    [Fact]
    public async Task Ladder_is_evaluated_run_by_run()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        await PlayAsync("0", "0", "0", "0", "0", "0"); // 21, 20, 19
        await PlayAsync("S5", "D8", "0", "0", "0"); // 21, 31, 30

        var filter = new StatisticsFilter(ModeKey: ModeKeys.BoardLadder, Last: 10);
        var report = await db.Statistics.GetBoardAsync(max.Id, filter);
        Assert.Equal((24.5, 21.0, 0.25), (Value(report, "LadderEnd"), Value(report, "LadderBest"), Value(report, "CheckoutSuccess")));
        Assert.Equal([19.0, 30.0], report.Trends.Single(t => t.Key == "LadderEnd").Points.Select(p => p.Value));
        var entry = (await db.Statistics.GetHistoryAsync(max.Id, filter))[0];
        Assert.Equal([30.0, 21.0, 5.0], entry.Metrics.Select(m => m.Value!.Value));
        Assert.DoesNotContain((await db.Statistics.GetBoardAsync(max.Id, new StatisticsFilter(ModeKey: ModeKeys.BoardScoring))).Metrics, m => m.Key == "LadderEnd");

        async Task PlayAsync(params string[] darts)
        {
            db.Clock.Advance(TimeSpan.FromMinutes(1));
            var view = await db.Board.StartAsync(max.Id, ModeKeys.BoardLadder, new BoardConfig { Visits = 2 });
            Assert.Equal((21, 21, 2), (view.Level, view.Rest, view.Total));
            foreach (var dart in darts)
            {
                view = await db.Board.ThrowAsync(view.SessionId, view.DartIndex, dart);
            }

            Assert.True(view.IsFinished);
            db.Reopen();
            await db.Board.CompleteAsync(view.SessionId);
        }
    }

    [Fact]
    public async Task Mental_training_records_time_and_errors()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var task = await db.Mental.StartAsync(max.Id, ModeKeys.MentalRemaining, new MentalConfig { Tasks = 2 });
        var wrong = await db.Mental.AnswerAsync(task.SessionId, 1, new MentalAnswer(new RemainingAnswer(null, -1)), TimeSpan.FromSeconds(2));
        Assert.False(wrong.IsCorrect);
        Assert.Null(wrong.Next);
        var rest = task.Remaining!.ScoreBefore - MentalTraining.Sum(task.Remaining);
        var right = await db.Mental.AnswerAsync(task.SessionId, 1, new MentalAnswer(new RemainingAnswer(null, rest)), TimeSpan.FromSeconds(5));
        Assert.Equal(2, right.Next!.No);
        await Assert.ThrowsAsync<AppException>(() => db.Mental.SkipAsync(task.SessionId, 1, TimeSpan.Zero));
        var last = await db.Mental.SkipAsync(task.SessionId, 2, TimeSpan.FromSeconds(9));
        Assert.Equal((2, 1, 0.0, 1), (last.Summary!.Tasks, last.Summary.Solved, last.Summary.FirstTryRate, last.Summary.Errors));

        var report = await db.Statistics.GetMentalAsync(max.Id, new StatisticsFilter());
        Assert.Equal((5.0, 0.5), (Value(report, "MedianTime"), Value(report, "ErrorsPerTask")));
        Assert.Equal(1, Value(await db.Statistics.GetOverviewAsync(max.Id, new StatisticsFilter()), "Sessions"));
    }

    [Fact]
    public async Task Time_limit_does_not_count_the_open_task()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var task = await db.Mental.StartAsync(max.Id, ModeKeys.MentalCheckout, new MentalConfig { Tasks = 0, TimeLimitSeconds = 60, MinScore = 2, MaxScore = 170 });
        var route = Checkout.Recommend(task.Checkout!.Score, 3, OutRule.Double)!;
        await db.Mental.AnswerAsync(task.SessionId, 1, new MentalAnswer(Checkout: new CheckoutAnswer([.. route.Select(d => d.ToString())])), TimeSpan.FromSeconds(3));
        var summary = await db.Mental.FinishAsync(task.SessionId, TimeSpan.FromSeconds(1));
        Assert.Equal((1, 1.0), (summary.Tasks, summary.FirstTryRate));
    }

    [Fact]
    public async Task Purged_profile_becomes_a_guest_in_shared_matches()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var eva = await db.Profiles.CreateAsync("Eva");
        var view = await db.PlayAsync(TestDatabase.OneLeg with { StartScore = 40 }, [new(max.Id, null), new(eva.Id, null)], "S20", "0", "0", "D20");
        await db.Matches.CompleteAsync(view.SessionId);
        await db.SoloAsync(max.Id);
        await db.Profiles.PurgeAsync(max.Id);
        Assert.Equal(1, await db.CountAsync("SELECT count(*) FROM session"));
        Assert.Equal(1, await db.CountAsync("SELECT count(*) FROM dart"));
        Assert.Equal(2, await db.CountAsync("SELECT count(*) FROM tombstone"));
        Assert.Equal(1.0, Value(await db.Statistics.GetPlayAsync(eva.Id, new StatisticsFilter()), "WinRate"));
    }

    [Fact]
    public async Task Statistics_stay_fast_with_many_sessions()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var id = await db.SoloAsync(max.Id);
        var bundle = await db.Sync.ExportAsync(new([], [], [id.ToString()]));
        var template = bundle.Sessions[0];
        var copies = Enumerable.Range(0, 1000).Select(_ =>
        {
            var participant = Guid.NewGuid().ToString();
            return template with
            {
                Id = Guid.NewGuid().ToString(),
                Participants = [template.Participants[0] with { Id = participant }],
                Legs =
                [
                    .. template.Legs.Select(l => l with
                    {
                        Id = Guid.NewGuid().ToString(),
                        StarterId = participant,
                        WinnerId = participant,
                        Visits = [.. l.Visits.Select(v => v with { Id = Guid.NewGuid().ToString(), ParticipantId = participant })],
                    }),
                ],
            };
        }).ToList();
        await db.Sync.ImportAsync(bundle with { Sessions = copies });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var report = await db.Statistics.GetPlayAsync(max.Id, new StatisticsFilter());
        Assert.Equal(1001, Value(report, "Matches"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed}");
        TestContext.Current.TestOutputHelper?.WriteLine($"1001 Spiele: {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Simulated_opponent_plays_and_stays_in_the_history()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        var config = TestDatabase.OneLeg with { StartScore = 301 };
        var view = await db.Matches.CreateAsync(config, [new(null, null, new BotLevel(100, 100)), new(max.Id, null)]);
        Assert.True(view.IsBotTurn);
        Assert.Equal(new BotLevel(100, 100), view.Players[0].Bot);
        Assert.False(view.Players[0].IsGuest);

        // Nobody can throw for the opponent, and a second request for the same dart changes nothing.
        Assert.Equal(AppError.Conflict, (await Assert.ThrowsAsync<AppException>(() => db.Matches.ThrowAsync(view.SessionId, 0, "T20"))).Error);
        view = await db.Matches.ThrowBotAsync(view.SessionId, 0);
        var again = await db.Matches.ThrowBotAsync(view.SessionId, 0);
        Assert.Equal((1, view.CurrentDarts[0]), (again.DartIndex, again.CurrentDarts[0]));
        Assert.True(again.Revision > view.Revision);

        // Before the first own dart there is nothing to take back.
        Assert.Equal(1, (await db.Matches.UndoAsync(view.SessionId, 1)).DartIndex);
        view = await BotAsync(db, view);
        Assert.Equal(3, view.DartIndex);
        foreach (var dart in new[] { "S1", "S1", "S1" })
        {
            view = await db.Matches.ThrowAsync(view.SessionId, view.DartIndex, dart);
        }

        // Taking back removes the opponent's darts as well.
        view = await BotAsync(db, view);
        view = await db.Matches.UndoAsync(view.SessionId, view.DartIndex);
        Assert.Equal((5, 2, false), (view.DartIndex, view.CurrentSeat, view.IsBotTurn));

        while (view.WinnerSeat is null)
        {
            view = view.IsBotTurn ? await BotAsync(db, view) : await db.Matches.ThrowAsync(view.SessionId, view.DartIndex, "0");
        }

        Assert.Equal(1, view.WinnerSeat);
        await db.Matches.CompleteAsync(view.SessionId);
        Assert.True(await db.CountAsync("SELECT count(*) FROM visit v JOIN participant p ON p.id = v.participant_id WHERE p.kind = 'bot'") > 0);

        var report = await db.Statistics.GetPlayAsync(max.Id, new());
        Assert.Null(Value(report, "WinRate"));
        Assert.Equal(0, Value(report, "WinRateBots"));
        Assert.Equal(1, Value(await db.Statistics.GetPlayAsync(max.Id, new(Opponents: OpponentFilter.Bots)), "Matches"));
        Assert.Equal(0, Value(await db.Statistics.GetPlayAsync(max.Id, new(Opponents: OpponentFilter.Versus)), "Matches"));
        var entry = Assert.Single(await db.Statistics.GetHistoryAsync(max.Id, new()));
        Assert.Equal(new PlayerName("", new BotLevel(100, 100)), Assert.Single(entry.Opponents));
    }

    [Fact]
    public async Task Changes_are_announced_in_order()
    {
        using var db = new TestDatabase();
        var max = await db.Profiles.CreateAsync("Max");
        Assert.Equal(
            GameRule.HumanRequired,
            (await Assert.ThrowsAsync<GameRuleException>(() => db.Matches.CreateAsync(TestDatabase.OneLeg, [new(null, null, new BotLevel())]))).Rule);
        var updates = new List<MatchUpdate>();
        db.Matches.Changed += updates.Add;
        await db.SoloAsync(max.Id);
        Assert.Equal(11, updates.Count);
        Assert.Null(updates[^1].Match);
        var revisions = updates.SkipLast(1).Select(u => u.Match!.Revision).ToList();
        Assert.Equal(revisions.Distinct().Order(), revisions);
        Assert.Equal(AppError.NotFound, (await Assert.ThrowsAsync<AppException>(() => db.Matches.GetAsync(updates[0].SessionId))).Error);
    }

    private static async Task<MatchView> BotAsync(TestDatabase db, MatchView view)
    {
        while (view.IsBotTurn)
        {
            view = await db.Matches.ThrowBotAsync(view.SessionId, view.DartIndex);
        }

        return view;
    }
}
