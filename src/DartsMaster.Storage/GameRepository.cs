using System.Collections.Immutable;
using Dapper;
using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Domain;
using Microsoft.Data.Sqlite;

namespace DartsMaster.Storage;

public sealed class GameRepository(DartsDatabase database) : IGameRepository
{
    private const string SessionColumns =
        "s.id, s.category, s.mode_key AS ModeKey, s.mode_version AS ModeVersion, s.config_json AS ConfigJson, s.status, s.started_at AS StartedAt";

    public Task<Guid> CreateAsync(
        SessionCategory category, string modeKey, int modeVersion, string configJson, IReadOnlyList<SeatInfo> seats) => database.RunAsync(c =>
    {
        var id = Guid.CreateVersion7();
        c.Execute(
            """
            INSERT INTO session (id, category, mode_key, mode_version, config_json, status, device_id, started_at, updated_at, updated_by)
            VALUES (@id, @category, @modeKey, @modeVersion, @configJson, 'active', @by, @now, @now, @by)
            """,
            new { id = id.ToString(), category = Name(category), modeKey, modeVersion, configJson, now = database.Now(), by = database.Device.Id });
        foreach (var seat in seats)
        {
            c.Execute(
                "INSERT INTO participant (id, session_id, seat, kind, profile_id, guest_name) VALUES (@id, @session, @Seat, @kind, @profile, @guest)",
                new
                {
                    id = NewId(),
                    session = id.ToString(),
                    seat.Seat,
                    kind = seat.IsBot ? "bot" : seat.ProfileId is null ? "guest" : "profile",
                    profile = seat.ProfileId?.ToString(),
                    guest = seat.ProfileId is null && !seat.IsBot ? seat.Name : null,
                });
        }

        return id;
    });

    public Task<StoredSession> LoadAsync(Guid sessionId) => database.RunAsync(c =>
    {
        var header = Headers(c, "s.id = @id", new { id = sessionId.ToString() }).FirstOrDefault()
            ?? throw new AppException(AppError.NotFound);
        return new StoredSession(header, Legs(c, sessionId.ToString(), header.Seats.Count));
    });

    public Task<IReadOnlyList<SessionHeader>> ListActiveAsync(Guid profileId, SessionCategory category) => database.RunAsync(c =>
        (IReadOnlyList<SessionHeader>)Headers(
            c,
            """
            s.status = 'active' AND s.category = @category
            AND EXISTS (SELECT 1 FROM v_participant p WHERE p.session_id = s.id AND p.effective_profile_id = @profile)
            """,
            new { category = Name(category), profile = profileId.ToString() }));

    public Task SaveProgressAsync(Guid sessionId, IReadOnlyList<Leg> before, IReadOnlyList<Leg> after) => database.RunAsync(c =>
    {
        var session = sessionId.ToString();
        var seats = SeatIds(c, session);
        var old = before.ToDictionary(l => (l.SetNo, l.LegNo));
        foreach (var gone in old.Keys.Except(after.Select(l => (l.SetNo, l.LegNo))))
        {
            c.Execute(
                "DELETE FROM leg WHERE session_id = @session AND set_no = @SetNo AND leg_no = @LegNo", new { session, gone.SetNo, gone.LegNo });
        }

        foreach (var leg in after)
        {
            old.TryGetValue((leg.SetNo, leg.LegNo), out var previous);
            SaveLeg(c, session, seats, previous, leg);
        }

        ProfileStore.Touch(c, database, session);
    });

    public Task CloseAsync(Guid sessionId, SessionStatus status, int? winnerSeat) => database.RunAsync(c =>
    {
        var args = new
        {
            session = sessionId.ToString(),
            status = Name(status),
            winnerSeat,
            now = database.Now(),
            by = database.Device.Id,
        };
        var rows = c.Execute(
            """
            UPDATE session SET status = @status, finished_at = @now, updated_at = max(@now, updated_at + 1), updated_by = @by
            WHERE id = @session AND status = 'active'
            """,
            args);
        if (rows == 0)
        {
            throw new AppException(AppError.Conflict);
        }

        c.Execute(
            """
            UPDATE participant SET placement = iif(seat = @winnerSeat, 1, 2) WHERE session_id = @session AND @winnerSeat IS NOT NULL;
            DELETE FROM visit WHERE participant_id IN (SELECT id FROM participant WHERE session_id = @session AND kind = 'guest');
            UPDATE participant SET guest_name = NULL WHERE session_id = @session;
            DELETE FROM task WHERE session_id = @session AND outcome IS NULL;
            DELETE FROM session WHERE id = @session
                AND (NOT EXISTS (SELECT 1 FROM participant WHERE session_id = @session AND kind = 'profile')
                    OR (@status = 'aborted'
                        AND NOT EXISTS (SELECT 1 FROM task WHERE session_id = @session)
                        AND NOT EXISTS (SELECT 1 FROM visit v JOIN leg l ON l.id = v.leg_id WHERE l.session_id = @session)));
            """,
            args);
    });

    public Task DeleteAsync(Guid sessionId) => database.RunAsync(c =>
    {
        var args = new { session = sessionId.ToString(), now = database.Now(), by = database.Device.Id };
        if (c.ExecuteScalar<long>("SELECT count(*) FROM session WHERE id = @session AND status = 'active'", args) > 0)
        {
            throw new AppException(AppError.Conflict);
        }

        ProfileStore.DeleteSession(c, args);
    });

    public Task AddTaskAsync(Guid sessionId, int taskNo, string promptJson) => database.RunAsync(c => c.Execute(
        """
        INSERT INTO task (id, session_id, participant_id, task_no, prompt_json, shown_at)
        SELECT @id, @session, id, @taskNo, @promptJson, @now FROM participant WHERE session_id = @session AND seat = 1
        """,
        new { id = NewId(), session = sessionId.ToString(), taskNo, promptJson, now = database.Now() }));

    public Task AddAnswerAsync(Guid sessionId, int taskNo, StoredAnswer answer, TaskOutcome? outcome) => database.RunAsync(c =>
    {
        c.Execute(
            """
            INSERT INTO task_answer (task_id, answer_no, answer_json, is_correct, elapsed_ms)
            SELECT id, @No, @AnswerJson, @IsCorrect, @ElapsedMs FROM task WHERE session_id = @session AND task_no = @taskNo
            """,
            new { answer.No, answer.AnswerJson, IsCorrect = answer.IsCorrect ? 1 : 0, answer.ElapsedMs, session = sessionId.ToString(), taskNo });
        if (outcome is { } value)
        {
            CloseTask(c, sessionId, taskNo, value, answer.ElapsedMs);
        }
    });

    public Task CloseTaskAsync(Guid sessionId, int taskNo, TaskOutcome outcome, long durationMs) =>
        database.RunAsync(c => CloseTask(c, sessionId, taskNo, outcome, durationMs));

    public Task<IReadOnlyList<StoredTask>> LoadTasksAsync(Guid sessionId) =>
        database.RunAsync(c => Tasks(c, sessionId.ToString()));

    public Task<IReadOnlyList<PlayedSession>> LoadPlayedAsync(Guid profileId, SessionCategory? category, DateTimeOffset? since) => database.RunAsync(c =>
    {
        var profile = profileId.ToString();
        var args = new { profile, category = category is { } value ? Name(value) : null, since = since?.ToUnixTimeMilliseconds() ?? 0 };
        const string filter =
            """
            s.status <> 'active' AND s.started_at >= @since AND (@category IS NULL OR s.category = @category)
            AND s.id IN (SELECT session_id FROM v_participant WHERE effective_profile_id = @profile)
            """;
        var headers = Headers(c, filter, args);
        var seats = c.Query<(string Session, long Seat)>(
                $"""
                SELECT p.session_id, min(p.seat) FROM v_participant p JOIN session s ON s.id = p.session_id
                WHERE p.effective_profile_id = @profile AND {filter} GROUP BY p.session_id
                """,
                args)
            .ToDictionary(r => r.Session, r => (int)r.Seat);
        return (IReadOnlyList<PlayedSession>)
        [
            .. headers.Select(h =>
            {
                var id = h.Id.ToString();
                var isMental = h.Category == SessionCategory.Mental;
                return new PlayedSession(
                    h, seats[id], isMental ? [] : Legs(c, id, h.Seats.Count, seats[id]), isMental ? Tasks(c, id) : []);
            }),
        ];
    });

    private static string NewId() => Guid.CreateVersion7().ToString();

    private static string Name(SessionCategory category) => category switch
    {
        SessionCategory.Mental => "mental",
        SessionCategory.BoardTraining => "board_training",
        _ => "match",
    };

    private static string Name(SessionStatus status) => status.ToString().ToLowerInvariant();

    private static Dictionary<int, string> SeatIds(SqliteConnection c, string session) =>
        c.Query<(long Seat, string Id)>("SELECT seat, id FROM participant WHERE session_id = @session", new { session })
            .ToDictionary(r => (int)r.Seat, r => r.Id);

    private static List<SessionHeader> Headers(SqliteConnection c, string where, object args)
    {
        var rows = c.Query<SessionRow>($"SELECT {SessionColumns} FROM session s WHERE {where} ORDER BY s.started_at, s.id", args).ToList();
        var seats = c.Query<SeatRow>(
                $"""
                SELECT pa.session_id AS SessionId, pa.seat, pa.kind, pa.profile_id AS ProfileId, coalesce(pr.name, pa.guest_name) AS Name, pa.placement
                FROM participant pa LEFT JOIN profile pr ON pr.id = pa.profile_id
                WHERE pa.session_id IN (SELECT s.id FROM session s WHERE {where}) ORDER BY pa.seat
                """,
                args)
            .ToLookup(s => s.SessionId);
        return
        [
            .. rows.Select(r => new SessionHeader(
                Guid.Parse(r.Id),
                r.Category switch
                {
                    "mental" => SessionCategory.Mental,
                    "board_training" => SessionCategory.BoardTraining,
                    _ => SessionCategory.Match,
                },
                r.ModeKey,
                (int)r.ModeVersion,
                r.ConfigJson,
                Enum.Parse<SessionStatus>(r.Status, true),
                DateTimeOffset.FromUnixTimeMilliseconds(r.StartedAt),
                [
                    .. seats[r.Id].Select(s => new SeatInfo(
                        (int)s.Seat, s.ProfileId is null ? null : Guid.Parse(s.ProfileId), s.Name, (int?)s.Placement, s.Kind == "bot")),
                ])),
        ];
    }

    private static IReadOnlyList<Leg> Legs(SqliteConnection c, string session, int seatCount, int? onlySeat = null)
    {
        var seats = SeatIds(c, session).ToDictionary(e => e.Value, e => e.Key);
        var darts = c.Query<DartRow>(
                """
                SELECT d.visit_id AS VisitId, d.segment, d.multiplier, d.target_segment AS TargetSegment, d.target_multiplier AS TargetMultiplier,
                       d.checkout_attempt AS CheckoutAttempt, d.thrown_at AS ThrownAt
                FROM dart d JOIN visit v ON v.id = d.visit_id JOIN leg l ON l.id = v.leg_id
                WHERE l.session_id = @session ORDER BY d.dart_no
                """,
                new { session })
            .ToLookup(d => d.VisitId);
        var visits = c.Query<VisitRow>(
                """
                SELECT v.id, v.leg_id AS LegId, v.participant_id AS ParticipantId, v.visit_no AS VisitNo, v.score_before AS ScoreBefore,
                       v.score_after AS ScoreAfter, v.points, v.is_bust AS IsBust, v.completed_at AS CompletedAt
                FROM visit v JOIN leg l ON l.id = v.leg_id WHERE l.session_id = @session
                """,
                new { session })
            .ToLookup(v => v.LegId);
        return
        [
            .. c.Query<LegRow>(
                    """
                    SELECT id, set_no AS SetNo, leg_no AS LegNo, starter_participant_id AS Starter, winner_participant_id AS Winner,
                           started_at AS StartedAt, finished_at AS FinishedAt
                    FROM leg WHERE session_id = @session ORDER BY set_no, leg_no
                    """,
                    new { session })
                .Select(l => new Leg(
                    (int)l.SetNo,
                    (int)l.LegNo,
                    seats[l.Starter],
                    l.Winner is null ? null : seats[l.Winner],
                    l.StartedAt,
                    l.FinishedAt,
                    [
                        .. visits[l.Id]
                            .Select(v => (Row: v, Seat: seats[v.ParticipantId]))
                            .Where(v => onlySeat is null || v.Seat == onlySeat)
                            .OrderBy(v => v.Row.VisitNo).ThenBy(v => (v.Seat - seats[l.Starter] + seatCount) % seatCount)
                            .Select(v => ToVisit(v.Row, v.Seat, darts[v.Row.Id])),
                    ])),
        ];
    }

    private static Visit ToVisit(VisitRow row, int seat, IEnumerable<DartRow> darts) => new(
        seat,
        (int)row.VisitNo,
        (int?)row.ScoreBefore,
        (int?)row.ScoreAfter,
        (int)row.Points,
        row.IsBust != 0,
        row.CompletedAt is not null,
        [
            .. darts.Select(d => new ThrownDart(
                new Dart((int)d.Segment, (int)d.Multiplier),
                d.ThrownAt,
                d.TargetSegment is { } target ? new BoardTarget((int)target, (int?)d.TargetMultiplier) : null,
                d.CheckoutAttempt is { } attempt ? attempt != 0 : null)),
        ]);

    private static IReadOnlyList<StoredTask> Tasks(SqliteConnection c, string session)
    {
        var answers = c.Query<AnswerRow>(
                """
                SELECT a.task_id AS TaskId, a.answer_no AS No, a.answer_json AS AnswerJson, a.is_correct AS IsCorrect, a.elapsed_ms AS ElapsedMs
                FROM task_answer a JOIN task t ON t.id = a.task_id WHERE t.session_id = @session ORDER BY a.answer_no
                """,
                new { session })
            .ToLookup(a => a.TaskId);
        return
        [
            .. c.Query<TaskRow>(
                    "SELECT id, task_no AS No, prompt_json AS PromptJson, outcome, duration_ms AS DurationMs FROM task WHERE session_id = @session ORDER BY task_no",
                    new { session })
                .Select(t => new StoredTask(
                    (int)t.No,
                    t.PromptJson,
                    t.Outcome is null ? null : Enum.Parse<TaskOutcome>(t.Outcome, true),
                    t.DurationMs,
                    [.. answers[t.Id].Select(a => new StoredAnswer((int)a.No, a.AnswerJson, a.IsCorrect != 0, a.ElapsedMs))])),
        ];
    }

    private static void CloseTask(SqliteConnection c, Guid sessionId, int taskNo, TaskOutcome outcome, long durationMs) => c.Execute(
        "UPDATE task SET outcome = @outcome, duration_ms = @durationMs WHERE session_id = @session AND task_no = @taskNo",
        new { outcome = outcome.ToString().ToLowerInvariant(), durationMs, session = sessionId.ToString(), taskNo });

    private static void SaveLeg(SqliteConnection c, string session, Dictionary<int, string> seats, Leg? old, Leg leg)
    {
        var args = new
        {
            id = NewId(),
            session,
            leg.SetNo,
            leg.LegNo,
            starter = seats[leg.Starter],
            winner = leg.Winner is { } winner ? seats[winner] : null,
            leg.StartedAt,
            leg.FinishedAt,
        };
        if (old is null)
        {
            c.Execute(
                """
                INSERT INTO leg (id, session_id, set_no, leg_no, starter_participant_id, winner_participant_id, started_at, finished_at)
                VALUES (@id, @session, @SetNo, @LegNo, @starter, @winner, @StartedAt, @FinishedAt)
                """,
                args);
        }
        else if ((old.Winner, old.StartedAt, old.FinishedAt) != (leg.Winner, leg.StartedAt, leg.FinishedAt))
        {
            c.Execute(
                """
                UPDATE leg SET winner_participant_id = @winner, started_at = @StartedAt, finished_at = @FinishedAt
                WHERE session_id = @session AND set_no = @SetNo AND leg_no = @LegNo
                """,
                args);
        }

        var oldVisits = (old?.Visits ?? []).ToDictionary(v => (v.Seat, v.VisitNo));
        var newVisits = leg.Visits.ToDictionary(v => (v.Seat, v.VisitNo));
        var changed = newVisits.Where(e => !oldVisits.TryGetValue(e.Key, out var previous) || !previous.SameAs(e.Value)).Select(e => e.Value).ToList();
        var stale = oldVisits.Keys.Except(newVisits.Keys).Concat(changed.Select(v => (v.Seat, v.VisitNo))).ToList();
        if (stale.Count == 0)
        {
            return;
        }

        var legId = c.ExecuteScalar<string>("SELECT id FROM leg WHERE session_id = @session AND set_no = @SetNo AND leg_no = @LegNo", args)!;
        foreach (var (seat, visitNo) in stale)
        {
            c.Execute(
                "DELETE FROM visit WHERE leg_id = @legId AND participant_id = @participant AND visit_no = @visitNo",
                new { legId, participant = seats[seat], visitNo });
        }

        foreach (var visit in changed)
        {
            InsertVisit(c, legId, seats[visit.Seat], visit);
        }
    }

    private static void InsertVisit(SqliteConnection c, string legId, string participant, Visit visit)
    {
        var id = NewId();
        c.Execute(
            """
            INSERT INTO visit (id, leg_id, participant_id, visit_no, score_before, score_after, points, is_bust, started_at, completed_at)
            VALUES (@id, @legId, @participant, @VisitNo, @ScoreBefore, @ScoreAfter, @Points, @bust, @started, @completed)
            """,
            new
            {
                id,
                legId,
                participant,
                visit.VisitNo,
                visit.ScoreBefore,
                visit.ScoreAfter,
                visit.Points,
                bust = visit.IsBust ? 1 : 0,
                started = visit.Darts[0].At,
                completed = visit.IsComplete ? visit.Darts[^1].At : (long?)null,
            });
        c.Execute(
            """
            INSERT INTO dart (visit_id, dart_no, segment, multiplier, target_segment, target_multiplier, checkout_attempt, thrown_at)
            VALUES (@id, @no, @Segment, @Multiplier, @target, @ring, @attempt, @At)
            """,
            visit.Darts.Select((d, i) => new
            {
                id,
                no = i + 1,
                d.Dart.Segment,
                d.Dart.Multiplier,
                target = d.Target?.Segment,
                ring = d.Target?.Multiplier,
                attempt = d.CheckoutAttempt is { } a ? a ? 1 : 0 : (int?)null,
                d.At,
            }));
    }

    private sealed class SessionRow
    {
        public string Id { get; init; } = "";

        public string Category { get; init; } = "";

        public string ModeKey { get; init; } = "";

        public long ModeVersion { get; init; }

        public string ConfigJson { get; init; } = "";

        public string Status { get; init; } = "";

        public long StartedAt { get; init; }
    }

    private sealed class SeatRow
    {
        public string SessionId { get; init; } = "";

        public long Seat { get; init; }

        public string Kind { get; init; } = "";

        public string? ProfileId { get; init; }

        public string? Name { get; init; }

        public long? Placement { get; init; }
    }

    private sealed class LegRow
    {
        public string Id { get; init; } = "";

        public long SetNo { get; init; }

        public long LegNo { get; init; }

        public string Starter { get; init; } = "";

        public string? Winner { get; init; }

        public long StartedAt { get; init; }

        public long? FinishedAt { get; init; }
    }

    private sealed class VisitRow
    {
        public string Id { get; init; } = "";

        public string LegId { get; init; } = "";

        public string ParticipantId { get; init; } = "";

        public long VisitNo { get; init; }

        public long? ScoreBefore { get; init; }

        public long? ScoreAfter { get; init; }

        public long Points { get; init; }

        public long IsBust { get; init; }

        public long? CompletedAt { get; init; }
    }

    private sealed class DartRow
    {
        public string VisitId { get; init; } = "";

        public long Segment { get; init; }

        public long Multiplier { get; init; }

        public long? TargetSegment { get; init; }

        public long? TargetMultiplier { get; init; }

        public long? CheckoutAttempt { get; init; }

        public long ThrownAt { get; init; }
    }

    private sealed class TaskRow
    {
        public string Id { get; init; } = "";

        public long No { get; init; }

        public string PromptJson { get; init; } = "";

        public string? Outcome { get; init; }

        public long? DurationMs { get; init; }
    }

    private sealed class AnswerRow
    {
        public string TaskId { get; init; } = "";

        public long No { get; init; }

        public string AnswerJson { get; init; } = "";

        public long IsCorrect { get; init; }

        public long ElapsedMs { get; init; }
    }
}
