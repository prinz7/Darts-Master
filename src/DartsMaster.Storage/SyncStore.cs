using Dapper;
using DartsMaster.Application;
using DartsMaster.Application.Sync;
using Microsoft.Data.Sqlite;

namespace DartsMaster.Storage;

/// <summary>Record-based sync. updated_at and updated_by decide which revision wins.</summary>
public sealed class SyncStore(DartsDatabase database, SessionNotifier? notifier = null) : ISyncStore
{
    private const char KeySeparator = '\n';

    public Task<SyncManifest> GetManifestAsync(CancellationToken cancellation = default) => database.RunAsync(
        c =>
        {
            Dictionary<string, VersionStamp> Stamps(string sql) =>
                c.Query<(string Key, long At, string By)>(sql).ToDictionary(r => r.Key, r => new VersionStamp(r.At, r.By));

            return new SyncManifest(
                Stamps("SELECT id, updated_at, updated_by FROM profile"),
                Stamps("SELECT scope_id || char(10) || key, updated_at, updated_by FROM setting WHERE scope = 'profile'"),
                Stamps("SELECT id, updated_at, updated_by FROM session WHERE status <> 'active'"),
                Tombstones(c));
        },
        cancellation);

    public Task<SyncBundle> ExportAsync(SyncRequest request, CancellationToken cancellation = default) => database.RunAsync(
        c =>
        {
            var sessions = request.Sessions.Select(id => ExportSession(c, id)).OfType<SessionDoc>().ToList();

            // Records referenced by the sessions are included so that every package is complete on its own.
            var profiles = request.Profiles.Concat(sessions.SelectMany(s => s.Participants).Select(p => p.ProfileId).OfType<string>()).ToHashSet();
            var merged = c.Query<string>("SELECT merged_into_id FROM profile WHERE id IN @profiles AND merged_into_id IS NOT NULL", new { profiles });
            profiles.UnionWith(merged.ToList());
            var settings = request.Settings.Select(k => k.Split(KeySeparator, 2)).Where(k => k.Length == 2).ToList();
            return new SyncBundle
            {
                Devices = [.. c.Query<DeviceRow>(
                        "SELECT id, name, platform, created_at AS CreatedAt FROM device WHERE id IN @ids",
                        new { ids = sessions.Select(s => s.DeviceId).OfType<string>().Distinct() })
                    .Select(d => new DeviceDoc(d.Id, d.Name, d.Platform, d.CreatedAt))],
                Profiles = [.. c.Query<ProfileRow>(
                        """
                        SELECT id, name, created_at AS CreatedAt, updated_at AS UpdatedAt, updated_by AS UpdatedBy, deleted_at AS DeletedAt,
                               merged_into_id AS MergedIntoId
                        FROM profile WHERE id IN @profiles
                        """,
                        new { profiles })
                    .Select(p => new ProfileDoc(p.Id, p.Name, p.CreatedAt, p.UpdatedAt, p.UpdatedBy, p.DeletedAt, p.MergedIntoId))],
                Settings = [.. settings.SelectMany(k => c.Query<SettingRow>(
                        """
                        SELECT scope_id AS ProfileId, key, value_json AS ValueJson, updated_at AS UpdatedAt, updated_by AS UpdatedBy
                        FROM setting WHERE scope = 'profile' AND scope_id = @id AND key = @key
                        """,
                        new { id = k[0], key = k[1] }))
                    .Select(s => new SettingDoc(s.ProfileId, s.Key, s.ValueJson, s.UpdatedAt, s.UpdatedBy))],
                Sessions = sessions,
            };
        },
        cancellation);

    public async Task<int> ImportAsync(SyncBundle bundle, CancellationToken cancellation = default)
    {
        var changes = await ImportBundleAsync(bundle, cancellation);
        if (changes > 0)
        {
            notifier?.RaiseReceived();
        }

        return changes;
    }

    private Task<int> ImportBundleAsync(SyncBundle bundle, CancellationToken cancellation) => database.RunAsync(
        c =>
        {
            c.Execute("PRAGMA defer_foreign_keys = ON");
            var changes = bundle.Tombstones.Sum(t => ImportTombstone(c, t));
            var dead = Tombstones(c).Select(t => t.Id).ToHashSet();
            foreach (var device in bundle.Devices)
            {
                c.Execute(
                    "INSERT OR IGNORE INTO device (id, name, platform, created_at, last_seen_at) VALUES (@Id, @Name, @Platform, @CreatedAt, @CreatedAt)",
                    device);
            }

            changes += bundle.Profiles.Where(p => !dead.Contains(p.Id)).Sum(p => ImportProfile(c, p, dead));
            if (bundle.Profiles.Count > 0)
            {
                FlattenMerges(c);
            }

            changes += bundle.Settings.Where(s => !dead.Contains(s.ProfileId)).Sum(s => ImportSetting(c, s));
            changes += bundle.Sessions.Where(s => !dead.Contains(s.Id) && s.Status is "finished" or "aborted").Sum(s => ImportSession(c, s, dead));
            return changes;
        },
        cancellation);

    private static List<TombstoneDoc> Tombstones(SqliteConnection c) =>
    [
        .. c.Query<(string Entity, string Id, long At, string By)>("SELECT entity, entity_id, deleted_at, deleted_by FROM tombstone")
            .Select(t => new TombstoneDoc(t.Entity, t.Id, t.At, t.By)),
    ];

    private static bool IsNewer(SqliteConnection c, string table, string where, object args, long at, string by)
    {
        var own = c.Query<(long At, string By)>($"SELECT updated_at, updated_by FROM {table} WHERE {where}", args).Cast<(long At, string By)?>().FirstOrDefault();
        return own is not { } stamp || new VersionStamp(stamp.At, stamp.By).CompareTo(new VersionStamp(at, by)) < 0;
    }

    private static int ImportProfile(SqliteConnection c, ProfileDoc profile, HashSet<string> dead)
    {
        if (!IsNewer(c, "profile", "id = @Id", new { profile.Id }, profile.UpdatedAt, profile.UpdatedBy))
        {
            return 0;
        }

        var target = profile.MergedIntoId is { } id && !dead.Contains(id) ? id : null;
        return c.Execute(
            """
            INSERT INTO profile (id, name, created_at, updated_at, updated_by, deleted_at, merged_into_id)
            VALUES (@Id, @Name, @CreatedAt, @UpdatedAt, @UpdatedBy, @DeletedAt, @target)
            ON CONFLICT (id) DO UPDATE SET name = excluded.name, updated_at = excluded.updated_at, updated_by = excluded.updated_by,
                deleted_at = excluded.deleted_at, merged_into_id = excluded.merged_into_id
            """,
            new { profile.Id, profile.Name, profile.CreatedAt, profile.UpdatedAt, profile.UpdatedBy, profile.DeletedAt, target });
    }

    /// <summary>
    /// Makes references point directly to the final profile. In a cycle, the profile with the smallest ID survives.
    /// All devices arrive at the same result, so this does not count as a change.
    /// </summary>
    private static void FlattenMerges(SqliteConnection c)
    {
        var links = c.Query<(string Id, string Target)>("SELECT id, merged_into_id FROM profile WHERE merged_into_id IS NOT NULL")
            .ToDictionary(r => r.Id, r => r.Target);
        foreach (var start in links.Keys)
        {
            List<string> path = [start];
            while (links.TryGetValue(path[^1], out var next) && !path.Contains(next))
            {
                path.Add(next);
            }

            var root = links.TryGetValue(path[^1], out var loop)
                ? path.Skip(path.IndexOf(loop)).Min(StringComparer.Ordinal)!
                : path[^1];
            c.Execute(
                "UPDATE profile SET merged_into_id = @target WHERE id = @start AND merged_into_id IS NOT @target",
                new { start, target = root == start ? null : root });
        }
    }

    private static int ImportSetting(SqliteConnection c, SettingDoc setting) =>
        !IsNewer(c, "setting", "scope = 'profile' AND scope_id = @ProfileId AND key = @Key", new { setting.ProfileId, setting.Key }, setting.UpdatedAt, setting.UpdatedBy)
            ? 0
            : c.Execute(
                """
                INSERT OR REPLACE INTO setting (scope, scope_id, key, value_json, updated_at, updated_by)
                VALUES ('profile', @ProfileId, @Key, @ValueJson, @UpdatedAt, @UpdatedBy)
                """,
                setting);

    private static void InsertSession(SqliteConnection c, SessionDoc session)
    {
        c.Execute(
            """
            INSERT INTO session (id, category, mode_key, mode_version, config_json, status, device_id, started_at, finished_at, updated_at, updated_by)
            VALUES (@Id, @Category, @ModeKey, @ModeVersion, @ConfigJson, @Status, @DeviceId, @StartedAt, @FinishedAt, @UpdatedAt, @UpdatedBy)
            """,
            session);
        c.Execute(
            "INSERT INTO participant (id, session_id, seat, kind, profile_id, placement) VALUES (@Id, @session, @Seat, @Kind, @ProfileId, @Placement)",
            session.Participants.Select(p => new { p.Id, session = session.Id, p.Seat, p.Kind, p.ProfileId, p.Placement }));
        foreach (var leg in session.Legs)
        {
            c.Execute(
                """
                INSERT INTO leg (id, session_id, set_no, leg_no, starter_participant_id, winner_participant_id, started_at, finished_at)
                VALUES (@Id, @session, @SetNo, @LegNo, @StarterId, @WinnerId, @StartedAt, @FinishedAt)
                """,
                new { leg.Id, session = session.Id, leg.SetNo, leg.LegNo, leg.StarterId, leg.WinnerId, leg.StartedAt, leg.FinishedAt });
            foreach (var visit in leg.Visits)
            {
                c.Execute(
                    """
                    INSERT INTO visit (id, leg_id, participant_id, visit_no, score_before, score_after, points, is_bust, started_at, completed_at)
                    VALUES (@Id, @leg, @ParticipantId, @No, @ScoreBefore, @ScoreAfter, @Points, @bust, @StartedAt, @CompletedAt)
                    """,
                    new
                    {
                        visit.Id,
                        leg = leg.Id,
                        visit.ParticipantId,
                        visit.No,
                        visit.ScoreBefore,
                        visit.ScoreAfter,
                        visit.Points,
                        bust = visit.IsBust ? 1 : 0,
                        visit.StartedAt,
                        visit.CompletedAt,
                    });
                c.Execute(
                    """
                    INSERT INTO dart (visit_id, dart_no, segment, multiplier, target_segment, target_multiplier, checkout_attempt, thrown_at)
                    VALUES (@visit, @No, @Segment, @Multiplier, @TargetSegment, @TargetMultiplier, @CheckoutAttempt, @ThrownAt)
                    """,
                    visit.Darts.Select(d => new
                    {
                        visit = visit.Id,
                        d.No,
                        d.Segment,
                        d.Multiplier,
                        d.TargetSegment,
                        d.TargetMultiplier,
                        d.CheckoutAttempt,
                        d.ThrownAt,
                    }));
            }
        }

        foreach (var task in session.Tasks)
        {
            c.Execute(
                """
                INSERT INTO task (id, session_id, participant_id, task_no, prompt_json, outcome, shown_at, duration_ms)
                VALUES (@Id, @session, @ParticipantId, @No, @PromptJson, @Outcome, @ShownAt, @DurationMs)
                """,
                new { task.Id, session = session.Id, task.ParticipantId, task.No, task.PromptJson, task.Outcome, task.ShownAt, task.DurationMs });
            c.Execute(
                "INSERT INTO task_answer (task_id, answer_no, answer_json, is_correct, elapsed_ms) VALUES (@task, @No, @AnswerJson, @correct, @ElapsedMs)",
                task.Answers.Select(a => new { task = task.Id, a.No, a.AnswerJson, correct = a.IsCorrect ? 1 : 0, a.ElapsedMs }));
        }
    }

    private static SessionDoc? ExportSession(SqliteConnection c, string id)
    {
        var args = new { id };
        var session = c.Query<SessionRow>(
                """
                SELECT id, category, mode_key AS ModeKey, mode_version AS ModeVersion, config_json AS ConfigJson, status, device_id AS DeviceId,
                       started_at AS StartedAt, finished_at AS FinishedAt, updated_at AS UpdatedAt, updated_by AS UpdatedBy
                FROM session WHERE id = @id AND status <> 'active'
                """,
                args)
            .FirstOrDefault();
        if (session is null)
        {
            return null;
        }

        var darts = c.Query<DartRow>(
                """
                SELECT d.visit_id AS VisitId, d.dart_no AS No, d.segment, d.multiplier, d.target_segment AS TargetSegment,
                       d.target_multiplier AS TargetMultiplier, d.checkout_attempt AS CheckoutAttempt, d.thrown_at AS ThrownAt
                FROM dart d JOIN visit v ON v.id = d.visit_id JOIN leg l ON l.id = v.leg_id WHERE l.session_id = @id ORDER BY d.dart_no
                """,
                args)
            .ToLookup(d => d.VisitId);
        var visits = c.Query<VisitRow>(
                """
                SELECT v.id, v.leg_id AS LegId, v.participant_id AS ParticipantId, v.visit_no AS No, v.score_before AS ScoreBefore,
                       v.score_after AS ScoreAfter, v.points, v.is_bust AS IsBust, v.started_at AS StartedAt, v.completed_at AS CompletedAt
                FROM visit v JOIN leg l ON l.id = v.leg_id WHERE l.session_id = @id ORDER BY v.visit_no
                """,
                args)
            .ToLookup(v => v.LegId);
        var answers = c.Query<AnswerRow>(
                """
                SELECT a.task_id AS TaskId, a.answer_no AS No, a.answer_json AS AnswerJson, a.is_correct AS IsCorrect, a.elapsed_ms AS ElapsedMs
                FROM task_answer a JOIN task t ON t.id = a.task_id WHERE t.session_id = @id ORDER BY a.answer_no
                """,
                args)
            .ToLookup(a => a.TaskId);

        return new SessionDoc(
            session.Id,
            session.Category,
            session.ModeKey,
            (int)session.ModeVersion,
            session.ConfigJson,
            session.Status,
            session.DeviceId,
            session.StartedAt,
            session.FinishedAt,
            session.UpdatedAt,
            session.UpdatedBy,
            [
                .. c.Query<ParticipantRow>("SELECT id, seat, kind, profile_id AS ProfileId, placement FROM participant WHERE session_id = @id ORDER BY seat", args)
                    .Select(p => new ParticipantDoc(p.Id, (int)p.Seat, p.Kind, p.ProfileId, (int?)p.Placement)),
            ],
            [
                .. c.Query<LegRow>(
                        """
                        SELECT id, set_no AS SetNo, leg_no AS LegNo, starter_participant_id AS StarterId, winner_participant_id AS WinnerId,
                               started_at AS StartedAt, finished_at AS FinishedAt
                        FROM leg WHERE session_id = @id ORDER BY set_no, leg_no
                        """,
                        args)
                    .Select(l => new LegDoc(
                        l.Id,
                        (int)l.SetNo,
                        (int)l.LegNo,
                        l.StarterId,
                        l.WinnerId,
                        l.StartedAt,
                        l.FinishedAt,
                        [
                            .. visits[l.Id].Select(v => new VisitDoc(
                                v.Id,
                                v.ParticipantId,
                                (int)v.No,
                                (int?)v.ScoreBefore,
                                (int?)v.ScoreAfter,
                                (int)v.Points,
                                v.IsBust != 0,
                                v.StartedAt,
                                v.CompletedAt,
                                [
                                    .. darts[v.Id].Select(d => new DartDoc(
                                        (int)d.No, (int)d.Segment, (int)d.Multiplier, (int?)d.TargetSegment, (int?)d.TargetMultiplier, (int?)d.CheckoutAttempt, d.ThrownAt)),
                                ])),
                        ])),
            ],
            [
                .. c.Query<TaskRow>(
                        """
                        SELECT id, participant_id AS ParticipantId, task_no AS No, prompt_json AS PromptJson, outcome, shown_at AS ShownAt, duration_ms AS DurationMs
                        FROM task WHERE session_id = @id ORDER BY task_no
                        """,
                        args)
                    .Select(t => new TaskDoc(
                        t.Id,
                        t.ParticipantId,
                        (int)t.No,
                        t.PromptJson,
                        t.Outcome,
                        t.ShownAt,
                        t.DurationMs,
                        [.. answers[t.Id].Select(a => new AnswerDoc((int)a.No, a.AnswerJson, a.IsCorrect != 0, a.ElapsedMs))])),
            ]);
    }

    private int ImportTombstone(SqliteConnection c, TombstoneDoc tombstone)
    {
        var isNew = c.Execute(
            "INSERT OR IGNORE INTO tombstone (entity, entity_id, deleted_at, deleted_by) VALUES (@Entity, @Id, @DeletedAt, @DeletedBy)", tombstone);
        if (isNew == 0)
        {
            return 0;
        }

        if (tombstone.Entity == "profile")
        {
            ProfileStore.Purge(c, database, tombstone.Id);
        }
        else
        {
            c.Execute("DELETE FROM session WHERE id = @Id", tombstone);
        }

        return 1;
    }

    private int ImportSession(SqliteConnection c, SessionDoc session, HashSet<string> dead)
    {
        if (!IsNewer(c, "session", "id = @Id", new { session.Id }, session.UpdatedAt, session.UpdatedBy))
        {
            return 0;
        }

        c.Execute("DELETE FROM session WHERE id = @Id", new { session.Id });

        // Session with a profile that has since been permanently deleted: anonymise it just as the deletion would.
        var purged = session.Participants.Where(p => p.ProfileId is { } id && dead.Contains(id)).Select(p => p.Id).ToHashSet();
        if (purged.Count > 0)
        {
            if (session.Participants.All(p => p.ProfileId is null || purged.Contains(p.Id)))
            {
                ImportTombstone(c, new TombstoneDoc("session", session.Id, database.Now(), database.Device.Id));
                return 1;
            }

            session = session with
            {
                Participants = [.. session.Participants.Select(p => purged.Contains(p.Id) ? p with { Kind = "guest", ProfileId = null } : p)],
                Legs = [.. session.Legs.Select(l => l with { Visits = [.. l.Visits.Where(v => !purged.Contains(v.ParticipantId))] })],
                Tasks = [.. session.Tasks.Where(t => !purged.Contains(t.ParticipantId))],
            };
        }

        InsertSession(c, session);
        if (purged.Count > 0)
        {
            ProfileStore.Touch(c, database, session.Id);
        }

        return 1;
    }

    private sealed class DeviceRow
    {
        public string Id { get; init; } = "";

        public string Name { get; init; } = "";

        public string Platform { get; init; } = "";

        public long CreatedAt { get; init; }
    }

    private sealed class ProfileRow
    {
        public string Id { get; init; } = "";

        public string Name { get; init; } = "";

        public long CreatedAt { get; init; }

        public long UpdatedAt { get; init; }

        public string UpdatedBy { get; init; } = "";

        public long? DeletedAt { get; init; }

        public string? MergedIntoId { get; init; }
    }

    private sealed class SettingRow
    {
        public string ProfileId { get; init; } = "";

        public string Key { get; init; } = "";

        public string ValueJson { get; init; } = "";

        public long UpdatedAt { get; init; }

        public string UpdatedBy { get; init; } = "";
    }

    private sealed class SessionRow
    {
        public string Id { get; init; } = "";

        public string Category { get; init; } = "";

        public string ModeKey { get; init; } = "";

        public long ModeVersion { get; init; }

        public string ConfigJson { get; init; } = "";

        public string Status { get; init; } = "";

        public string? DeviceId { get; init; }

        public long StartedAt { get; init; }

        public long? FinishedAt { get; init; }

        public long UpdatedAt { get; init; }

        public string UpdatedBy { get; init; } = "";
    }

    private sealed class ParticipantRow
    {
        public string Id { get; init; } = "";

        public long Seat { get; init; }

        public string Kind { get; init; } = "";

        public string? ProfileId { get; init; }

        public long? Placement { get; init; }
    }

    private sealed class LegRow
    {
        public string Id { get; init; } = "";

        public long SetNo { get; init; }

        public long LegNo { get; init; }

        public string StarterId { get; init; } = "";

        public string? WinnerId { get; init; }

        public long StartedAt { get; init; }

        public long? FinishedAt { get; init; }
    }

    private sealed class VisitRow
    {
        public string Id { get; init; } = "";

        public string LegId { get; init; } = "";

        public string ParticipantId { get; init; } = "";

        public long No { get; init; }

        public long? ScoreBefore { get; init; }

        public long? ScoreAfter { get; init; }

        public long Points { get; init; }

        public long IsBust { get; init; }

        public long StartedAt { get; init; }

        public long? CompletedAt { get; init; }
    }

    private sealed class DartRow
    {
        public string VisitId { get; init; } = "";

        public long No { get; init; }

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

        public string ParticipantId { get; init; } = "";

        public long No { get; init; }

        public string PromptJson { get; init; } = "";

        public string? Outcome { get; init; }

        public long ShownAt { get; init; }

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
