using DartsMaster.Domain;
using DartsMaster.Domain.Play;
using DartsMaster.Domain.Statistics;

namespace DartsMaster.Application.Games;

/// <summary>Player to add to a new match: a profile or a guest with a name.</summary>
public sealed record NewPlayer(Guid? ProfileId, string? GuestName);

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
    Ratio? CheckoutRatio);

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
    int? WinnerSeat);

public sealed record ActiveSession(Guid SessionId, string ModeKey, DateTimeOffset StartedAt, IReadOnlyList<string> Names);

public interface IMatchService
{
    Task<MatchView> CreateAsync(X01Config config, IReadOnlyList<NewPlayer> players);

    Task<MatchView> GetAsync(Guid sessionId);

    Task<IReadOnlyList<ActiveSession>> ListActiveAsync(Guid profileId);

    /// <param name="sessionId">Match in progress.</param>
    /// <param name="dartIndex">Expected sequence number. Prevents duplicate entries.</param>
    /// <param name="dart">Dart, e.g. "T20".</param>
    Task<MatchView> ThrowAsync(Guid sessionId, int dartIndex, string dart);

    Task<MatchView> UndoAsync(Guid sessionId, int dartIndex);

    /// <summary>Closes a match that has been won. Until then even the last dart can be undone.</summary>
    Task CompleteAsync(Guid sessionId);

    Task AbortAsync(Guid sessionId);
}

public sealed class MatchService(IGameRepository repository, TimeProvider clock, SessionNotifier notifier) : IMatchService
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<MatchView> CreateAsync(X01Config config, IReadOnlyList<NewPlayer> players)
    {
        X01Mode.Instance.Start(config, players.Count);
        if (players.Where(p => p.ProfileId is not null).GroupBy(p => p.ProfileId).Any(g => g.Count() > 1))
        {
            throw new GameRuleException(GameRule.DuplicatePlayer);
        }

        var seats = players.Select((p, i) => new SeatInfo(i + 1, p.ProfileId, p.ProfileId is null ? p.GuestName?.Trim() : null)).ToList();
        var id = await repository.CreateAsync(SessionCategory.Match, ModeKeys.X01, X01Mode.Instance.Version, Json.Write(config), seats);
        return await GetAsync(id);
    }

    public async Task<MatchView> GetAsync(Guid sessionId)
    {
        var (session, state) = await LoadAsync(sessionId);
        return ToView(session, state);
    }

    public async Task<IReadOnlyList<ActiveSession>> ListActiveAsync(Guid profileId) =>
    [
        .. (await repository.ListActiveAsync(profileId, SessionCategory.Match))
            .Select(h => new ActiveSession(h.Id, h.ModeKey, h.StartedAt, [.. h.Seats.Select(s => s.Name ?? "")])),
    ];

    public Task<MatchView> ThrowAsync(Guid sessionId, int dartIndex, string dart)
    {
        var input = new ThrownDart(Dart.Parse(dart), clock.UnixNow());
        return ChangeAsync(sessionId, dartIndex, (_, state) => X01Mode.Instance.Apply(state, input));
    }

    public Task<MatchView> UndoAsync(Guid sessionId, int dartIndex) =>
        ChangeAsync(sessionId, dartIndex, (session, state) =>
            X01Mode.Instance.Replay(state.Config, state.SeatCount, session.Darts.SkipLast(1)));

    public async Task CompleteAsync(Guid sessionId)
    {
        var (_, state) = await LoadAsync(sessionId);
        if (!state.IsFinished)
        {
            throw new AppException(AppError.Conflict);
        }

        await repository.CloseAsync(sessionId, SessionStatus.Finished, state.SeatCount > 1 ? state.Winner : null);
        notifier.Raise();
    }

    public async Task AbortAsync(Guid sessionId)
    {
        await repository.CloseAsync(sessionId, SessionStatus.Aborted, null);
        notifier.Raise();
    }

    private async Task<MatchView> ChangeAsync(Guid sessionId, int dartIndex, Func<StoredSession, X01State, X01State> change)
    {
        await _gate.WaitAsync();
        try
        {
            var (session, state) = await LoadAsync(sessionId);
            if (session.Header.Status != SessionStatus.Active || state.DartCount != dartIndex)
            {
                throw new AppException(AppError.Conflict);
            }

            var next = change(session, state);
            await repository.SaveProgressAsync(sessionId, session.Legs, next.Legs);
            return ToView(session, next);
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

    private static MatchView ToView(StoredSession session, X01State state)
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
            state.Winner);
    }

    private static PlayerView ToPlayer(SeatInfo info, X01State state)
    {
        var leg = state.CurrentLeg;
        var stats = X01Statistics.Calculate(PlayerLegs(state.Legs, info.Seat, state.Config));
        var own = leg.Visits.Where(v => v.Seat == info.Seat).ToList();
        return new PlayerView(
            info.Seat,
            info.Name ?? "",
            info.ProfileId is null,
            leg.Starter == info.Seat,
            state.Remaining(info.Seat),
            state.LegsWon(info.Seat, leg.SetNo),
            state.SetsWon(info.Seat),
            own.Sum(v => v.Darts.Count),
            own.LastOrDefault(v => v.IsComplete)?.Points,
            stats.Average,
            stats.CheckoutRate,
            stats.CheckoutRatio);
    }

    internal static IReadOnlyList<PlayerLeg> PlayerLegs(IEnumerable<Leg> legs, int seat, X01Config config) =>
    [
        .. legs.Select(l => new PlayerLeg(config.StartScore, config.Out, l.Winner == seat, l.StartedAt, [.. l.Visits.Where(v => v.Seat == seat)], config.In))
            .Where(l => l.Visits.Count > 0),
    ];
}
