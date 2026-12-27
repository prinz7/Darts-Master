using DartsMaster.Application.Games;
using DartsMaster.Domain;
using DartsMaster.Domain.Board;
using DartsMaster.Domain.Play;
using DartsMaster.Domain.Statistics;

namespace DartsMaster.Application.Statistics;

public enum MetricFormat
{
    Integer,
    Decimal,
    Percent,
    Seconds,
}

/// <summary>A metric with the value from the preceding period of the same length for comparison.</summary>
/// <param name="Ratio">Absolute numbers shown next to a rate.</param>
public sealed record Metric(string Key, double? Value, double? Previous, MetricFormat Format, bool? HigherIsBetter, Ratio? Ratio = null);

/// <param name="At">Start of the session if the point stands for a single one, null if it summarizes a day.</param>
public sealed record TrendPoint(DateOnly Day, double Value, DateTimeOffset? At = null);

public sealed record Trend(string Key, MetricFormat Format, IReadOnlyList<TrendPoint> Points);

/// <summary>Table with translatable column keys and finished cells.</summary>
public sealed record StatisticsTable(string Key, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<TableCell>> Rows);

public sealed record TableCell(string? Text, double? Value = null, MetricFormat Format = MetricFormat.Integer);

public sealed record StatisticsReport(IReadOnlyList<Metric> Metrics, IReadOnlyList<Trend> Trends, IReadOnlyList<StatisticsTable> Tables);

public enum OpponentFilter
{
    All,
    Solo,
    Versus,
    Bots,
}

/// <param name="Days">Period in days, null = everything.</param>
/// <param name="StartScore">X01 only.</param>
/// <param name="Opponents">X01 only.</param>
/// <param name="ModeKey">Only this exercise.</param>
/// <param name="Last">Only this many of the most recent sessions, which the trends then show one by one.</param>
public sealed record StatisticsFilter(
    int? Days = null, int? StartScore = null, OpponentFilter Opponents = OpponentFilter.All, string? ModeKey = null, int? Last = null);

public enum SessionResult
{
    None,
    Won,
    Lost,
    Aborted,
}

public sealed record HistoryEntry(
    Guid SessionId, DateTimeOffset StartedAt, string ModeKey, SessionResult Result, IReadOnlyList<PlayerName> Opponents, IReadOnlyList<Metric> Metrics, IReadOnlyList<string> Details);

public interface IStatisticsService
{
    /// <summary>Sessions have been closed, deleted or received, on any device that works with this data.</summary>
    event Action? Changed;

    Task<StatisticsReport> GetOverviewAsync(Guid profileId, StatisticsFilter filter);

    Task<StatisticsReport> GetPlayAsync(Guid profileId, StatisticsFilter filter);

    Task<StatisticsReport> GetBoardAsync(Guid profileId, StatisticsFilter filter);

    Task<StatisticsReport> GetMentalAsync(Guid profileId, StatisticsFilter filter);

    /// <summary>Most recent sessions first.</summary>
    Task<IReadOnlyList<HistoryEntry>> GetHistoryAsync(Guid profileId, StatisticsFilter filter, int limit = 200);

    /// <summary>Permanently deletes one entry of the history, for everyone who took part.</summary>
    Task DeleteSessionAsync(Guid sessionId);
}

public sealed class StatisticsService(IGameRepository repository, TimeProvider clock, SessionNotifier notifier) : IStatisticsService
{
    public event Action? Changed
    {
        add => notifier.DataChanged += value;
        remove => notifier.DataChanged -= value;
    }

    private sealed record Match(PlayedSession Session, X01Config Config, IReadOnlyList<PlayerLeg> Legs)
    {
        public bool IsVersus => Session.Header.Seats.Count > 1;

        public bool HasBots => Session.Header.Seats.Any(s => s.IsBot);

        /// <summary>Matches against people and against simulated opponents have separate win rates.</summary>
        public bool CountsForWins => IsVersus && Session.Header.Status == SessionStatus.Finished;

        public bool IsWon => Session.Header.Seats.Any(s => s.Seat == Session.OwnSeat && s.Placement == 1);
    }

    public async Task<StatisticsReport> GetOverviewAsync(Guid profileId, StatisticsFilter filter)
    {
        var (current, previous, hasPrevious) = await LoadAsync(profileId, null, filter);
        var x01 = (Now: X01Statistics.Calculate(Legs(Matches(current))), Before: X01Statistics.Calculate(Legs(Matches(previous))));
        var board = (Now: BoardStatistics.Calculate(Runs(current)), Before: BoardStatistics.Calculate(Runs(previous)));
        var remaining = (Now: Mental(current, ModeKeys.MentalRemaining), Before: Mental(previous, ModeKeys.MentalRemaining));
        var checkout = (Now: Mental(current, ModeKeys.MentalCheckout), Before: Mental(previous, ModeKeys.MentalCheckout));
        return new StatisticsReport(
            [
                Count("Sessions", current.Count, hasPrevious ? previous.Count : null),
                Count("Darts", x01.Now.Darts + board.Now.Darts, hasPrevious ? x01.Before.Darts + board.Before.Darts : null),
                new("Average", x01.Now.Average, x01.Before.Average, MetricFormat.Decimal, true),
                new("CheckoutRate", x01.Now.CheckoutRate, x01.Before.CheckoutRate, MetricFormat.Percent, true, x01.Now.CheckoutRatio),
                new("BoardHitRate", board.Now.HitRate, board.Before.HitRate, MetricFormat.Percent, true),
                new("RemainingFirstTry", remaining.Now.FirstTryRate, remaining.Before.FirstTryRate, MetricFormat.Percent, true),
                new("RemainingMedian", remaining.Now.MedianSeconds, remaining.Before.MedianSeconds, MetricFormat.Seconds, false),
                new("CheckoutFirstTry", checkout.Now.FirstTryRate, checkout.Before.FirstTryRate, MetricFormat.Percent, true),
                new("CheckoutMedian", checkout.Now.MedianSeconds, checkout.Before.MedianSeconds, MetricFormat.Seconds, false),
            ],
            [TrendOf("SessionsPerDay", MetricFormat.Integer, current, false, s => s, g => g.Count)],
            []);
    }

    public async Task<StatisticsReport> GetPlayAsync(Guid profileId, StatisticsFilter filter)
    {
        var (current, previous, hasPrevious) = await LoadAsync(profileId, SessionCategory.Match, filter);
        var matches = Matches(current);
        var before = Matches(previous);
        var now = X01Statistics.Calculate(Legs(matches));
        var old = X01Statistics.Calculate(Legs(before));
        var single = filter.Last is not null;
        double? WinRate(IReadOnlyList<Match> list, bool bots = false) =>
            list.Where(m => m.CountsForWins && m.HasBots == bots).Select(m => m.IsWon ? 1.0 : 0).Cast<double?>().Average();

        double? Old(int value) => hasPrevious ? value : null;
        IReadOnlyList<Metric> againstBots = matches.Any(m => m.HasBots)
            ? [new("WinRateBots", WinRate(matches, true), WinRate(before, true), MetricFormat.Percent, true)]
            : [];
        return new StatisticsReport(
            [
                new("Average", now.Average, old.Average, MetricFormat.Decimal, true),
                new("FirstNine", now.FirstNineAverage, old.FirstNineAverage, MetricFormat.Decimal, true),
                new("CheckoutRate", now.CheckoutRate, old.CheckoutRate, MetricFormat.Percent, true, now.CheckoutRatio),
                Count("CheckoutAttempts", now.CheckoutAttempts, Old(old.CheckoutAttempts)),
                new("Tripleless", now.TriplelessRate, old.TriplelessRate, MetricFormat.Percent, false),
                new("HighFinish", now.HighFinish, old.HighFinish, MetricFormat.Integer, true),
                new("HighestVisit", now.HighestVisit, old.HighestVisit, MetricFormat.Integer, true),
                Count("Count180", now.Count180, Old(old.Count180)),
                Count("Count140", now.Count140, Old(old.Count140)),
                Count("Count100", now.Count100, Old(old.Count100)),
                Count("Count60", now.Count60, Old(old.Count60)),
                new("WinRate", WinRate(matches), WinRate(before), MetricFormat.Percent, true),
                .. againstBots,
                Count("Matches", matches.Count, Old(before.Count)),
                Count("Legs", now.Legs, Old(old.Legs)),
                Count("LegsWon", now.LegsWon, Old(old.LegsWon)),
                Count("Darts", now.Darts, Old(old.Darts)),
            ],
            [
                TrendOf("Average", MetricFormat.Decimal, matches, single, m => m.Session, g => X01Statistics.Calculate(Legs(g)).Average),
                TrendOf("CheckoutRate", MetricFormat.Percent, matches, single, m => m.Session, g => X01Statistics.Calculate(Legs(g)).CheckoutRate),
            ],
            [
                new("BestLegs", ["StartScore", "Darts"],
                    [.. now.BestLegs.OrderBy(b => b.Key).Select(b => (IReadOnlyList<TableCell>)[new($"{b.Key}"), new(null, b.Value)])]),
            ]);
    }

    public async Task<StatisticsReport> GetBoardAsync(Guid profileId, StatisticsFilter filter)
    {
        var (current, previous, hasPrevious) = await LoadAsync(profileId, SessionCategory.BoardTraining, filter);
        var now = BoardStatistics.Calculate(Runs(current));
        var old = BoardStatistics.Calculate(Runs(previous));
        double? Old(int value) => hasPrevious ? value : null;
        IReadOnlyList<Metric> ladder = current.Any(s => s.Header.ModeKey == ModeKeys.BoardLadder)
            ? [new("LadderEnd", now.LadderEnd, old.LadderEnd, MetricFormat.Decimal, true), new("LadderBest", now.LadderBest, old.LadderBest, MetricFormat.Integer, true)]
            : [];
        return new StatisticsReport(
            [
                new("BoardHitRate", now.HitRate, old.HitRate, MetricFormat.Percent, true),
                new("BestRunDarts", now.BestRunDarts, old.BestRunDarts, MetricFormat.Integer, false),
                new("AverageRunDarts", now.AverageRunDarts, old.AverageRunDarts, MetricFormat.Decimal, false),
                new("ScoringAverage", now.ScoringAverage, old.ScoringAverage, MetricFormat.Decimal, true),
                new("BestScoringVisit", now.BestScoringVisit, old.BestScoringVisit, MetricFormat.Integer, true),
                new("CheckoutSuccess", now.CheckoutRate, old.CheckoutRate, MetricFormat.Percent, true),
                .. ladder,
                Count("Runs", now.Runs, Old(old.Runs)),
                Count("Darts", now.Darts, Old(old.Darts)),
            ],
            [
                TrendOf("BoardHitRate", MetricFormat.Percent, current, filter.Last is not null, s => s, g => BoardStatistics.Calculate(Runs(g)).HitRate),
                TrendOf("ScoringAverage", MetricFormat.Decimal, current, filter.Last is not null, s => s, g => BoardStatistics.Calculate(Runs(g)).ScoringAverage),
                TrendOf("CheckoutSuccess", MetricFormat.Percent, current, filter.Last is not null, s => s, g => BoardStatistics.Calculate(Runs(g)).CheckoutRate),
                TrendOf("LadderEnd", MetricFormat.Decimal, current, filter.Last is not null, s => s, g => BoardStatistics.Calculate(Runs(g)).LadderEnd),
            ],
            [
                new("Targets", ["Target", "Darts", "Hits", "HitRate", "FrequentMiss"],
                [
                    .. now.Targets.Select(t => (IReadOnlyList<TableCell>)
                    [
                        new(t.Target.ToString()), new(null, t.Darts), new(null, t.Hits), new(null, t.HitRate, MetricFormat.Percent), new(t.MostFrequentMiss ?? "–"),
                    ]),
                ]),
            ]);
    }

    public async Task<StatisticsReport> GetMentalAsync(Guid profileId, StatisticsFilter filter)
    {
        var mode = filter.ModeKey ?? ModeKeys.MentalRemaining;
        var (current, previous, hasPrevious) = await LoadAsync(profileId, SessionCategory.Mental, filter with { ModeKey = mode });
        var now = Mental(current, mode);
        var old = Mental(previous, mode);
        return new StatisticsReport(
            [
                new("FirstTry", now.FirstTryRate, old.FirstTryRate, MetricFormat.Percent, true),
                new("ErrorsPerTask", now.ErrorsPerTask, old.ErrorsPerTask, MetricFormat.Decimal, false),
                new("MedianTime", now.MedianSeconds, old.MedianSeconds, MetricFormat.Seconds, false),
                new("MeanTime", now.MeanSeconds, old.MeanSeconds, MetricFormat.Seconds, false),
                Count("Tasks", now.Tasks, hasPrevious ? old.Tasks : null),
                Count("Solved", now.Solved, hasPrevious ? old.Solved : null),
            ],
            [
                TrendOf("MedianTime", MetricFormat.Seconds, current, filter.Last is not null, s => s, g => Mental(g, mode).MedianSeconds),
                TrendOf("FirstTry", MetricFormat.Percent, current, filter.Last is not null, s => s, g => Mental(g, mode).FirstTryRate),
            ],
            [
                new("Ranges", ["Range", "Tasks", "FirstTry", "MedianTime"],
                [
                    .. now.Ranges.Select(r => (IReadOnlyList<TableCell>)
                    [
                        new($"{r.From}–{r.To}"), new(null, r.Tasks), new(null, r.FirstTryRate, MetricFormat.Percent), new(null, r.MedianSeconds, MetricFormat.Seconds),
                    ]),
                ]),
                new("Hardest", ["Task", "Errors"],
                    [.. now.Hardest.Select(h => (IReadOnlyList<TableCell>)[new(h.Label), new(null, h.Errors)])]),
            ]);
    }

    public async Task<IReadOnlyList<HistoryEntry>> GetHistoryAsync(Guid profileId, StatisticsFilter filter, int limit = 200)
    {
        var (sessions, _, _) = await LoadAsync(profileId, null, filter);
        return [.. sessions.Reverse().Take(limit).Select(ToHistory)];
    }

    public async Task DeleteSessionAsync(Guid sessionId)
    {
        await repository.DeleteAsync(sessionId);
        notifier.Raise();
    }

    private static HistoryEntry ToHistory(PlayedSession session)
    {
        var header = session.Header;
        IReadOnlyList<Metric> metrics = [];
        IReadOnlyList<string> details = [];
        var result = header.Status == SessionStatus.Aborted ? SessionResult.Aborted : SessionResult.None;
        switch (header.Category)
        {
            case SessionCategory.Match when header.ModeKey == ModeKeys.X01:
                var match = ToMatch(session);
                var stats = X01Statistics.Calculate(match.Legs);
                metrics =
                [
                    new("Average", stats.Average, null, MetricFormat.Decimal, true),
                    new("CheckoutRate", stats.CheckoutRate, null, MetricFormat.Percent, true, stats.CheckoutRatio),
                    new("HighFinish", stats.HighFinish, null, MetricFormat.Integer, true),
                ];
                details = [.. session.Legs.Where(l => l.Visits.Count > 0).Select(l => $"{l.SetNo}.{l.LegNo}{(l.Winner == session.OwnSeat ? " ✓" : "")}  {string.Join("  ", l.Visits.Select(Describe))}")];
                if (match.IsVersus && result == SessionResult.None)
                {
                    result = match.IsWon ? SessionResult.Won : SessionResult.Lost;
                }

                break;
            case SessionCategory.BoardTraining:
                var board = BoardStatistics.Calculate(Runs([session]));
                metrics = header.ModeKey switch
                {
                    ModeKeys.BoardScoring => [new("ScoringAverage", board.ScoringAverage, null, MetricFormat.Decimal, true)],
                    ModeKeys.BoardCheckout => [new("CheckoutSuccess", board.CheckoutRate, null, MetricFormat.Percent, true)],
                    ModeKeys.BoardLadder =>
                    [
                        new("LadderEnd", board.LadderEnd, null, MetricFormat.Integer, true),
                        new("LadderBest", board.LadderBest, null, MetricFormat.Integer, true),
                    ],
                    _ => [new("BoardHitRate", board.HitRate, null, MetricFormat.Percent, true)],
                };
                metrics = [.. metrics, Count("Darts", board.Darts, null)];
                details = [string.Join("  ", session.Legs.SelectMany(l => l.Visits).Select(Describe))];
                break;
            case SessionCategory.Mental:
                var mental = Mental([session], header.ModeKey);
                metrics =
                [
                    Count("Tasks", mental.Tasks, null),
                    new("FirstTry", mental.FirstTryRate, null, MetricFormat.Percent, true),
                    new("MedianTime", mental.MedianSeconds, null, MetricFormat.Seconds, false),
                ];
                break;
        }

        return new HistoryEntry(
            header.Id, header.StartedAt, header.ModeKey, result, MatchService.Names(header, header.Seats.Where(s => s.Seat != session.OwnSeat)), metrics, details);
    }

    private static string Describe(Visit visit) =>
        $"[{string.Join(" ", visit.Darts.Select(d => d.Dart))}{(visit.IsBust ? " ✗" : "")}]";

    private static Metric Count(string key, int value, double? previous) => new(key, value, previous, MetricFormat.Integer, null);

    /// <summary>
    /// Loads the selected sessions and the preceding ones for comparison: the period before of the same length,
    /// or the same number of sessions. Absolute numbers are only comparable if there are enough of them.
    /// </summary>
    private async Task<(IReadOnlyList<PlayedSession> Current, IReadOnlyList<PlayedSession> Previous, bool HasPrevious)> LoadAsync(
        Guid profileId, SessionCategory? category, StatisticsFilter filter)
    {
        var now = clock.GetUtcNow();
        var all = (await repository.LoadPlayedAsync(profileId, category, filter.Days is { } d ? now.AddDays(-2 * d) : null))
            .Where(s => filter.ModeKey is null || s.Header.ModeKey == filter.ModeKey)
            .Where(s => s.Header.ModeKey != ModeKeys.X01 || IsSelected(s, filter))
            .ToList();
        IReadOnlyList<PlayedSession> current = all;
        IReadOnlyList<PlayedSession> previous = [];
        if (filter.Days is { } days)
        {
            var start = now.AddDays(-days);
            current = [.. all.Where(s => s.Header.StartedAt >= start)];
            previous = [.. all.Where(s => s.Header.StartedAt < start)];
        }

        if (filter.Last is not { } last)
        {
            return (current, previous, filter.Days is not null);
        }

        previous = [.. current.SkipLast(last).TakeLast(last)];
        return ([.. current.TakeLast(last)], previous, previous.Count == last);
    }

    private static bool IsSelected(PlayedSession session, StatisticsFilter filter)
    {
        var isVersus = session.Header.Seats.Count > 1;
        var hasBots = session.Header.Seats.Any(s => s.IsBot);
        return (filter.StartScore is null || Json.Read<X01Config>(session.Header.ConfigJson).StartScore == filter.StartScore)
            && filter.Opponents switch
            {
                OpponentFilter.Solo => !isVersus,
                OpponentFilter.Versus => isVersus && !hasBots,
                OpponentFilter.Bots => hasBots,
                _ => true,
            };
    }

    private static Match ToMatch(PlayedSession session)
    {
        var config = Json.Read<X01Config>(session.Header.ConfigJson);
        return new Match(session, config, MatchService.PlayerLegs(session.Legs, session.OwnSeat, config));
    }

    private static List<Match> Matches(IEnumerable<PlayedSession> sessions) =>
        [.. sessions.Where(s => s.Header.ModeKey == ModeKeys.X01).Select(ToMatch)];

    private static List<PlayerLeg> Legs(IEnumerable<Match> matches) => [.. matches.SelectMany(m => m.Legs)];

    private static List<BoardRun> Runs(IEnumerable<PlayedSession> sessions) =>
    [
        .. sessions.Where(s => s.Header.Category == SessionCategory.BoardTraining && BoardMode.All.Any(m => m.Key == s.Header.ModeKey))
            .Select(ToRun),
    ];

    private static BoardRun ToRun(PlayedSession session)
    {
        // Only read the settings of the exercises whose evaluation depends on them.
        var key = session.Header.ModeKey;
        var config = key is ModeKeys.BoardSingles or ModeKeys.BoardDoubles or ModeKeys.BoardLadder
            ? Json.Read<BoardConfig>(session.Header.ConfigJson)
            : new BoardConfig();
        return new BoardRun(
            key,
            session.Header.Status == SessionStatus.Finished,
            key is ModeKeys.BoardSingles or ModeKeys.BoardDoubles && config.Advance == AdvanceRule.UntilHit,
            [.. session.Legs.SelectMany(l => l.Visits)],
            config.Out);
    }

    private static MentalStatistics Mental(IEnumerable<PlayedSession> sessions, string modeKey) => MentalStatistics.Calculate(
        [.. sessions.Where(s => s.Header.ModeKey == modeKey).SelectMany(s => MentalService.ToResults(modeKey, s.Tasks))],
        modeKey == ModeKeys.MentalCheckout ? 20 : 100);

    /// <summary>One point per session or per day, without those that have no value.</summary>
    private static Trend TrendOf<T>(
        string key, MetricFormat format, IReadOnlyList<T> items, bool single, Func<T, PlayedSession> session, Func<IReadOnlyList<T>, double?> value)
    {
        DateTimeOffset At(T item) => session(item).Header.StartedAt.ToLocalTime();
        static DateOnly Day(DateTimeOffset time) => DateOnly.FromDateTime(time.DateTime);
        var points = single
            ? items.Select(i => (Day: Day(At(i)), Value: value([i]), At: (DateTimeOffset?)At(i)))
            : items.GroupBy(i => Day(At(i))).OrderBy(g => g.Key).Select(g => (Day: g.Key, Value: value([.. g]), At: (DateTimeOffset?)null));
        return new Trend(key, format, [.. points.Where(p => p.Value is not null).Select(p => new TrendPoint(p.Day, p.Value!.Value, p.At))]);
    }
}
