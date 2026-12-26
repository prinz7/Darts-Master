namespace DartsMaster.Application.Sync;

/// <summary>Revision of a record. The later time wins; on a tie, the larger device ID wins.</summary>
public readonly record struct VersionStamp(long At, string By) : IComparable<VersionStamp>
{
    public int CompareTo(VersionStamp other) =>
        At != other.At ? At.CompareTo(other.At) : string.CompareOrdinal(By, other.By);
}

public sealed record TombstoneDoc(string Entity, string Id, long DeletedAt, string DeletedBy);

public sealed record DeviceDoc(string Id, string Name, string Platform, long CreatedAt);

public sealed record ProfileDoc(string Id, string Name, long CreatedAt, long UpdatedAt, string UpdatedBy, long? DeletedAt, string? MergedIntoId);

public sealed record SettingDoc(string ProfileId, string Key, string ValueJson, long UpdatedAt, string UpdatedBy);

public sealed record DartDoc(int No, int Segment, int Multiplier, int? TargetSegment, int? TargetMultiplier, int? CheckoutAttempt, long ThrownAt);

public sealed record VisitDoc(
    string Id, string ParticipantId, int No, int? ScoreBefore, int? ScoreAfter, int Points, bool IsBust, long StartedAt, long? CompletedAt, IReadOnlyList<DartDoc> Darts);

public sealed record LegDoc(
    string Id, int SetNo, int LegNo, string StarterId, string? WinnerId, long StartedAt, long? FinishedAt, IReadOnlyList<VisitDoc> Visits);

public sealed record AnswerDoc(int No, string AnswerJson, bool IsCorrect, long ElapsedMs);

public sealed record TaskDoc(
    string Id, string ParticipantId, int No, string PromptJson, string? Outcome, long ShownAt, long? DurationMs, IReadOnlyList<AnswerDoc> Answers);

public sealed record ParticipantDoc(string Id, int Seat, string Kind, string? ProfileId, int? Placement);

/// <summary>A closed session with its entire content.</summary>
public sealed record SessionDoc(
    string Id,
    string Category,
    string ModeKey,
    int ModeVersion,
    string ConfigJson,
    string Status,
    string? DeviceId,
    long StartedAt,
    long? FinishedAt,
    long UpdatedAt,
    string UpdatedBy,
    IReadOnlyList<ParticipantDoc> Participants,
    IReadOnlyList<LegDoc> Legs,
    IReadOnlyList<TaskDoc> Tasks);

/// <summary>Overview of all syncable records of one side.</summary>
public sealed record SyncManifest(
    IReadOnlyDictionary<string, VersionStamp> Profiles,
    IReadOnlyDictionary<string, VersionStamp> Settings,
    IReadOnlyDictionary<string, VersionStamp> Sessions,
    IReadOnlyList<TombstoneDoc> Tombstones);

public sealed record SyncRequest(IReadOnlyList<string> Profiles, IReadOnlyList<string> Settings, IReadOnlyList<string> Sessions);

public sealed record SyncBundle
{
    public IReadOnlyList<TombstoneDoc> Tombstones { get; init; } = [];

    public IReadOnlyList<DeviceDoc> Devices { get; init; } = [];

    public IReadOnlyList<ProfileDoc> Profiles { get; init; } = [];

    public IReadOnlyList<SettingDoc> Settings { get; init; } = [];

    public IReadOnlyList<SessionDoc> Sessions { get; init; } = [];
}

/// <summary>One side of a sync: the local database, a host or a second file.</summary>
public interface ISyncStore
{
    Task<SyncManifest> GetManifestAsync(CancellationToken cancellation = default);

    Task<SyncBundle> ExportAsync(SyncRequest request, CancellationToken cancellation = default);

    /// <summary>Applies missing and newer records in one transaction and returns their number.</summary>
    Task<int> ImportAsync(SyncBundle bundle, CancellationToken cancellation = default);
}
