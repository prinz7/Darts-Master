using System.Collections.Concurrent;
using DartsMaster.Domain;
using DartsMaster.Domain.Play;
using DartsMaster.Domain.Statistics;

namespace DartsMaster.Application.Games;

/// <summary>Player to add to a new match: a profile, a guest with a name or a simulated opponent.</summary>
public sealed record NewPlayer(Guid? ProfileId, string? GuestName, BotLevel? Bot = null);

/// <summary>Name of a participant. Simulated opponents have none, the user interface describes them by their level.</summary>
public sealed record PlayerName(string Name, BotLevel? Bot = null);

public sealed record PlayerView(
    int Seat,
    string Name,
    bool IsGuest,
    bool IsStarter,
    int Remaining,
    int LegsWon,
    int SetsWon,
    int DartsInLeg,
    int? LastVisit,
    double? Average,
    double? CheckoutRate,
    Ratio? CheckoutRatio,
    BotLevel? Bot);

public sealed record VisitView(int Seat, int Points, int Remaining, bool IsBust, IReadOnlyList<string> Darts);

public sealed record MatchView(
    Guid SessionId,
    X01Config Config,
    IReadOnlyList<PlayerView> Players,
    int CurrentSeat,
    int SetNo,
    int LegNo,
    int DartIndex,
    IReadOnlyList<string> CurrentDarts,
    IReadOnlyList<string> CheckoutHint,
    IReadOnlyList<VisitView> LegVisits,
    int? WinnerSeat,
    bool IsBotTurn,
    long Revision);

/// <summary>Change to a match in progress, made on any device.</summary>
/// <param name="SessionId">Match concerned.</param>
/// <param name="Match">New state, null once the match has been closed.</param>
public sealed record MatchUpdate(Guid SessionId, MatchView? Match);

public sealed record ActiveSession(Guid SessionId, string ModeKey, DateTimeOffset StartedAt, IReadOnlyList<PlayerName> Names);

public interface IMatchService
{
    /// <summary>Raised after every change, from any thread. The state with the highest revision is the current one.</summary>
    event Action<MatchUpdate>? Changed;

    Task<MatchView> CreateAsync(X01Config config, IReadOnlyList<NewPlayer> players);

    /// <summary>Match in progress. Fails with <see cref="AppError.NotFound"/> once it has been closed.</summary>
    Task<MatchView> GetAsync(Guid sessionId);

    Task<IReadOnlyList<ActiveSession>> ListActiveAsync(Guid profileId);

    /// <param name="sessionId">Match in progress.</param>
    /// <param name="dartIndex">Expected sequence number. Prevents duplicate entries.</param>
    /// <param name="dart">Dart, e.g. "T20".</param>
    Task<MatchView> ThrowAsync(Guid sessionId, int dartIndex, string dart);

    /// <summary>
    /// Lets the simulated opponent throw its next dart. If several devices ask for the same dart,
    /// only the first request counts and the others receive the current state.
    /// </summary>
    Task<MatchView> ThrowBotAsync(Guid sessionId, int dartIndex);

    /// <summary>Takes back the last dart thrown by a person, along with everything simulated opponents threw after it.</summary>
    Task<MatchView> UndoAsync(Guid sessionId, int dartIndex);

    /// <summary>Closes a match that has been won. Until then even the last dart can be undone.</summary>
    Task CompleteAsync(Guid sessionId);

    Task AbortAsync(Guid sessionId);
}

public sealed class MatchService(IGameRepository repository, TimeProvider clock, SessionNotifier notifier, Random random) : IMatchService
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<(int, InRule, OutRule, BotLevel), BotPlayer> _bots = new();
    private long _revision;

    public event Action<MatchUpdate>? Changed;

    public Task<MatchView> CreateAsync(X01Config config, IReadOnlyList<NewPlayer> players) => ExclusiveAsync(async () =>
    {
        config = config with
        {
            Bots = players.Select((p, i) => (Seat: i + 1, p.Bot)).Where(p => p.Bot is not null).ToDictionary(p => p.Seat, p => p.Bot!),
        };
        X01Mode.Instance.Start(config, players.Count);
        if (players.All(p => p.Bot is not null))
        {
            throw new GameRuleException(GameRule.HumanRequired);
        }

        if (players.Where(p => p.ProfileId is not null).GroupBy(p => p.ProfileId).Any(g => g.Count() > 1))
        {
            throw new GameRuleException(GameRule.DuplicatePlayer);
        }

        var seats = players
            .Select((p, i) => p.Bot is not null
                ? new SeatInfo(i + 1, null, null, IsBot: true)
                : new SeatInfo(i + 1, p.ProfileId, p.ProfileId is null ? p.GuestName?.Trim() : null))
            .ToList();
        var id = await repository.CreateAsync(SessionCategory.Match, ModeKeys.X01, X01Mode.Instance.Version, Json.Write(config), seats);
        var (session, state) = await LoadAsync(id);
        return Publish(session, state);
    });

    public Task<MatchView> GetAsync(Guid sessionId) => ExclusiveAsync(async () =>
    {
        var (session, state) = await LoadAsync(sessionId);
        return session.Header.Status == SessionStatus.Active
            ? ToView(session, state, NextRevision())
            : throw new AppException(AppError.NotFound);
    });

    public async Task<IReadOnlyList<ActiveSession>> ListActiveAsync(Guid profileId) =>
    [
        .. (await repository.ListActiveAsync(profileId, SessionCategory.Match))
            .Select(h => new ActiveSession(h.Id, h.ModeKey, h.StartedAt, Names(h, h.Seats))),
    ];

    public Task<MatchView> ThrowAsync(Guid sessionId, int dartIndex, string dart)
    {
        var input = new ThrownDart(Dart.Parse(dart), clock.UnixNow());
        return ChangeAsync(sessionId, dartIndex, (_, state) => IsBotTurn(state)
            ? throw new AppException(AppError.Conflict)
            : X01Mode.Instance.Apply(state, input));
    }

    public Task<MatchView> ThrowBotAsync(Guid sessionId, int dartIndex) => ExclusiveAsync(async () =>
    {
        var (session, state) = await LoadAsync(sessionId);
        if (session.Header.Status != SessionStatus.Active)
        {
            throw new AppException(AppError.NotFound);
        }

        if (state.DartCount != dartIndex || !IsBotTurn(state))
        {
            return ToView(session, state, NextRevision());
        }

        var config = state.Config;
        var level = config.Bots[state.CurrentSeat];
        var bot = await Task.Run(() => _bots.GetOrAdd((config.StartScore, config.In, config.Out, level), _ => BotPlayer.Create(config, level)));
        return await SaveAsync(session, X01Mode.Instance.Apply(state, new ThrownDart(bot.Throw(state, random), clock.UnixNow())));
    });

    public Task<MatchView> UndoAsync(Guid sessionId, int dartIndex) => ChangeAsync(sessionId, dartIndex, (session, state) =>
    {
        var seats = session.Legs.SelectMany(l => l.Visits).SelectMany(v => v.Darts.Select(_ => v.Seat)).ToList();
        var last = seats.FindLastIndex(s => !state.Config.Bots.ContainsKey(s));
        return last < 0 ? state : X01Mode.Instance.Replay(state.Config, state.SeatCount, session.Darts.Take(last));
    });

    public Task CompleteAsync(Guid sessionId) => CloseAsync(sessionId, async () =>
    {
        var (_, state) = await LoadAsync(sessionId);
        if (!state.IsFinished)
        {
            throw new AppException(AppError.Conflict);
        }

        await repository.CloseAsync(sessionId, SessionStatus.Finished, state.SeatCount > 1 ? state.Winner : null);
    });

    public Task AbortAsync(Guid sessionId) =>
        CloseAsync(sessionId, () => repository.CloseAsync(sessionId, SessionStatus.Aborted, null));

    /// <summary>Describes participants by name or, for simulated opponents, by level.</summary>
    internal static IReadOnlyList<PlayerName> Names(SessionHeader header, IEnumerable<SeatInfo> seats)
    {
        var bots = header.ModeKey == ModeKeys.X01 ? Json.Read<X01Config>(header.ConfigJson).Bots : new Dictionary<int, BotLevel>();
        return [.. seats.Select(s => new PlayerName(s.Name ?? "", s.IsBot ? bots.GetValueOrDefault(s.Seat) : null))];
    }

    private static bool IsBotTurn(X01State state) => !state.IsFinished && state.Config.Bots.ContainsKey(state.CurrentSeat);

    private async Task CloseAsync(Guid sessionId, Func<Task> close)
    {
        await ExclusiveAsync(async () =>
        {
            await close();
            Changed?.Invoke(new MatchUpdate(sessionId, null));
            return true;
        });
        notifier.Raise();
    }

    private Task<MatchView> ChangeAsync(Guid sessionId, int dartIndex, Func<StoredSession, X01State, X01State> change) => ExclusiveAsync(async () =>
    {
        var (session, state) = await LoadAsync(sessionId);
        return session.Header.Status == SessionStatus.Active && state.DartCount == dartIndex
            ? await SaveAsync(session, change(session, state))
            : throw new AppException(AppError.Conflict);
    });

    private async Task<MatchView> SaveAsync(StoredSession session, X01State state)
    {
        await repository.SaveProgressAsync(session.Header.Id, session.Legs, state.Legs);
        return Publish(session, state);
    }

    private MatchView Publish(StoredSession session, X01State state)
    {
        var view = ToView(session, state, NextRevision());
        Changed?.Invoke(new MatchUpdate(view.SessionId, view));
        return view;
    }

    /// <summary>Based on the time, so that it keeps increasing after a restart of the host.</summary>
    private long NextRevision() => _revision = Math.Max(_revision + 1, clock.UnixNow());

    /// <summary>One change at a time, so that revisions follow the order of the changes.</summary>
    private async Task<T> ExclusiveAsync<T>(Func<Task<T>> action)
    {
        await _gate.WaitAsync();
        try
        {
            return await action();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(StoredSession Session, X01State State)> LoadAsync(Guid sessionId)
    {
        var session = await repository.LoadAsync(sessionId);
        var config = Json.Read<X01Config>(session.Header.ConfigJson);
        return (session, X01Mode.Instance.Replay(config, session.Header.Seats.Count, session.Darts));
    }

    private static MatchView ToView(StoredSession session, X01State state, long revision)
    {
        var leg = state.CurrentLeg;
        var seat = state.CurrentSeat;
        var hint = !state.IsFinished && state.IsOpen(seat)
            ? Checkout.Recommend(state.Remaining(seat), 3 - state.CurrentDarts.Count, state.Config.Out)
            : null;

        return new MatchView(
            session.Header.Id,
            state.Config,
            [.. session.Header.Seats.Select(s => ToPlayer(s, state))],
            seat,
            leg.SetNo,
            leg.LegNo,
            state.DartCount,
            [.. state.CurrentDarts.Select(d => d.Dart.ToString())],
            [.. (hint ?? []).Select(d => d.ToString())],
            [.. leg.Visits.Select(v => new VisitView(v.Seat, v.Points, v.ScoreAfter!.Value, v.IsBust, [.. v.Darts.Select(d => d.Dart.ToString())]))],
            state.Winner,
            IsBotTurn(state),
            revision);
    }

    private static PlayerView ToPlayer(SeatInfo info, X01State state)
    {
        var leg = state.CurrentLeg;
        var stats = X01Statistics.Calculate(PlayerLegs(state.Legs, info.Seat, state.Config));
        var own = leg.Visits.Where(v => v.Seat == info.Seat).ToList();
        return new PlayerView(
            info.Seat,
            info.Name ?? "",
            info.ProfileId is null && !info.IsBot,
            leg.Starter == info.Seat,
            state.Remaining(info.Seat),
            state.LegsWon(info.Seat, leg.SetNo),
            state.SetsWon(info.Seat),
            own.Sum(v => v.Darts.Count),
            own.LastOrDefault(v => v.IsComplete)?.Points,
            stats.Average,
            stats.CheckoutRate,
            stats.CheckoutRatio,
            state.Config.Bots.GetValueOrDefault(info.Seat));
    }

    internal static IReadOnlyList<PlayerLeg> PlayerLegs(IEnumerable<Leg> legs, int seat, X01Config config) =>
    [
        .. legs.Select(l => new PlayerLeg(config.StartScore, config.Out, l.Winner == seat, l.StartedAt, [.. l.Visits.Where(v => v.Seat == seat)], config.In))
            .Where(l => l.Visits.Count > 0),
    ];
}
