using DartsMaster.Domain;

namespace DartsMaster.Application.Games;

public enum SessionCategory
{
    Mental,
    BoardTraining,
    Match,
}

public enum SessionStatus
{
    Active,
    Finished,
    Aborted,
}

/// <summary>Participant of a session. A participant without a profile is a guest.</summary>
public sealed record SeatInfo(int Seat, Guid? ProfileId, string? Name, int? Placement = null, bool IsBot = false);

public sealed record SessionHeader(
    Guid Id,
    SessionCategory Category,
    string ModeKey,
    int ModeVersion,
    string ConfigJson,
    SessionStatus Status,
    DateTimeOffset StartedAt,
    IReadOnlyList<SeatInfo> Seats);

/// <summary>Session with all stored darts in throwing order.</summary>
public sealed record StoredSession(SessionHeader Header, IReadOnlyList<Leg> Legs)
{
    public IEnumerable<ThrownDart> Darts => Legs.SelectMany(l => l.Visits).SelectMany(v => v.Darts);
}

public enum TaskOutcome
{
    Solved,
    Skipped,
    Timeout,
}

public sealed record StoredAnswer(int No, string AnswerJson, bool IsCorrect, long ElapsedMs);

public sealed record StoredTask(int No, string PromptJson, TaskOutcome? Outcome, long? DurationMs, IReadOnlyList<StoredAnswer> Answers);

/// <summary>Storage access for the game services.</summary>
public interface IGameRepository
{
    Task<Guid> CreateAsync(SessionCategory category, string modeKey, int modeVersion, string configJson, IReadOnlyList<SeatInfo> seats);

    Task<StoredSession> LoadAsync(Guid sessionId);

    Task<IReadOnlyList<SessionHeader>> ListActiveAsync(Guid profileId, SessionCategory category);

    /// <summary>Stores the difference between two game states in one transaction.</summary>
    Task SaveProgressAsync(Guid sessionId, IReadOnlyList<Leg> before, IReadOnlyList<Leg> after);

    /// <summary>
    /// Closes the session and removes everything that belongs to guests.
    /// A session without any profile is deleted, and so is an aborted one without content.
    /// </summary>
    Task CloseAsync(Guid sessionId, SessionStatus status, int? winnerSeat);

    /// <summary>
    /// Permanently deletes a closed session for all participants. The deletion is recorded,
    /// so that a sync removes the session from other devices instead of bringing it back.
    /// </summary>
    Task DeleteAsync(Guid sessionId);

    Task AddTaskAsync(Guid sessionId, int taskNo, string promptJson);

    Task AddAnswerAsync(Guid sessionId, int taskNo, StoredAnswer answer, TaskOutcome? outcome);

    Task CloseTaskAsync(Guid sessionId, int taskNo, TaskOutcome outcome, long durationMs);

    Task<IReadOnlyList<StoredTask>> LoadTasksAsync(Guid sessionId);

    /// <summary>Closed sessions of a profile (including merged ones), oldest first, with the profile's own darts only.</summary>
    Task<IReadOnlyList<PlayedSession>> LoadPlayedAsync(Guid profileId, SessionCategory? category, DateTimeOffset? since);
}

/// <summary>A session from the point of view of one profile.</summary>
public sealed record PlayedSession(SessionHeader Header, int OwnSeat, IReadOnlyList<Leg> Legs, IReadOnlyList<StoredTask> Tasks);
