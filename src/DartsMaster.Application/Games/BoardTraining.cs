using DartsMaster.Domain;
using DartsMaster.Domain.Board;

namespace DartsMaster.Application.Games;

public sealed record BoardView(
    Guid SessionId,
    string ModeKey,
    int Index,
    int Total,
    string? Target,
    int? Rest,
    int DartIndex,
    IReadOnlyList<string> CurrentDarts,
    IReadOnlyList<string> CheckoutHint,
    int Hits,
    int Points,
    int Successes,
    bool IsFinished,
    int? Level = null,
    int? HighFinish = null);

/// <summary>Range for the randomly picked scores in checkout practice.</summary>
public sealed record CheckoutRange(int Count, int Min, int Max);

public interface IBoardService
{
    Task<BoardView> StartAsync(Guid profileId, string modeKey, BoardConfig config, CheckoutRange? range = null);

    Task<BoardView> GetAsync(Guid sessionId);

    Task<IReadOnlyList<ActiveSession>> ListActiveAsync(Guid profileId);

    Task<BoardView> ThrowAsync(Guid sessionId, int dartIndex, string dart);

    Task<BoardView> UndoAsync(Guid sessionId, int dartIndex);

    Task CompleteAsync(Guid sessionId);

    Task AbortAsync(Guid sessionId);
}

public sealed class BoardService(IGameRepository repository, TimeProvider clock, SessionNotifier notifier, Random random) : IBoardService
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<BoardView> StartAsync(Guid profileId, string modeKey, BoardConfig config, CheckoutRange? range = null)
    {
        if (range is not null)
        {
            config = config with { Scores = CheckoutMode.PickScores(random, range.Count, range.Min, range.Max, config.Out) };
        }

        var mode = BoardMode.Get(modeKey);
        mode.Start(config, 1);
        var id = await repository.CreateAsync(
            SessionCategory.BoardTraining, modeKey, mode.Version, Json.Write(config), [new SeatInfo(1, profileId, null)]);
        return await GetAsync(id);
    }

    public async Task<BoardView> GetAsync(Guid sessionId)
    {
        var (session, state) = await LoadAsync(sessionId);
        return ToView(session, state);
    }

    public async Task<IReadOnlyList<ActiveSession>> ListActiveAsync(Guid profileId) =>
    [
        .. (await repository.ListActiveAsync(profileId, SessionCategory.BoardTraining))
            .Select(h => new ActiveSession(h.Id, h.ModeKey, h.StartedAt, [])),
    ];

    public Task<BoardView> ThrowAsync(Guid sessionId, int dartIndex, string dart)
    {
        var input = new ThrownDart(Dart.Parse(dart), clock.UnixNow());
        return ChangeAsync(sessionId, dartIndex, (session, state) => BoardMode.Get(session.Header.ModeKey).Apply(state, input));
    }

    public Task<BoardView> UndoAsync(Guid sessionId, int dartIndex) =>
        ChangeAsync(sessionId, dartIndex, (session, state) =>
            BoardMode.Get(session.Header.ModeKey).Replay(state.Config, 1, session.Darts.SkipLast(1)));

    public async Task CompleteAsync(Guid sessionId)
    {
        var (_, state) = await LoadAsync(sessionId);
        if (!state.IsFinished)
        {
            throw new AppException(AppError.Conflict);
        }

        await repository.CloseAsync(sessionId, SessionStatus.Finished, null);
        notifier.Raise();
    }

    public async Task AbortAsync(Guid sessionId)
    {
        await repository.CloseAsync(sessionId, SessionStatus.Aborted, null);
        notifier.Raise();
    }

    private async Task<BoardView> ChangeAsync(Guid sessionId, int dartIndex, Func<StoredSession, BoardState, BoardState> change)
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
            await repository.SaveProgressAsync(sessionId, session.Legs, [next.Leg]);
            return ToView(session, next);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(StoredSession Session, BoardState State)> LoadAsync(Guid sessionId)
    {
        var session = await repository.LoadAsync(sessionId);
        var config = Json.Read<BoardConfig>(session.Header.ConfigJson);
        return (session, BoardMode.Get(session.Header.ModeKey).Replay(config, 1, session.Darts));
    }

    private static BoardView ToView(StoredSession session, BoardState state) => new(
        session.Header.Id,
        session.Header.ModeKey,
        state.Index,
        state.Total,
        state.Target?.ToString(),
        state.Rest,
        state.DartCount,
        [.. state.CurrentDarts.Select(d => d.Dart.ToString())],
        [.. (state.Rest is { } rest ? Checkout.Recommend(rest, 3 - state.CurrentDarts.Count, state.Config.Out) ?? [] : []).Select(d => d.ToString())],
        state.Hits,
        state.Points,
        state.Successes,
        state.IsFinished,
        state.Level,
        state.HighFinish);
}
