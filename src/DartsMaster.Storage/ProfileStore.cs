using Dapper;
using DartsMaster.Application;
using DartsMaster.Domain;
using Microsoft.Data.Sqlite;

namespace DartsMaster.Storage;

/// <param name="database">Database with the profiles.</param>
/// <param name="deviceId">Device whose last profile is remembered; this device if null.</param>
public sealed class ProfileStore(DartsDatabase database, string? deviceId = null) : IProfileService
{
    private const string Columns = "id, name, created_at AS CreatedAt, deleted_at AS DeletedAt, merged_into_id AS MergedInto";

    public Task<IReadOnlyList<ProfileDto>> ListAsync() =>
        QueryAsync("WHERE deleted_at IS NULL AND merged_into_id IS NULL");

    public Task<IReadOnlyList<ProfileDto>> ListInactiveAsync() =>
        QueryAsync("WHERE deleted_at IS NOT NULL OR merged_into_id IS NOT NULL");

    public Task<ProfileDto> CreateAsync(string name)
    {
        name = Clean(name);
        return database.RunAsync(c =>
        {
            var id = Guid.CreateVersion7();
            var now = database.Now();
            c.Execute(
                "INSERT INTO profile (id, name, created_at, updated_at, updated_by) VALUES (@id, @name, @now, @now, @by)",
                new { id = id.ToString(), name, now, by = database.Device.Id });
            return new ProfileDto(id, name, DateTimeOffset.FromUnixTimeMilliseconds(now), false, null);
        });
    }

    public Task RenameAsync(Guid id, string name)
    {
        name = Clean(name);
        return UpdateAsync(id, "name = @value", name);
    }

    public Task DeleteAsync(Guid id) => UpdateAsync(id, "deleted_at = @value", database.Now());

    public Task RestoreAsync(Guid id) => UpdateAsync(id, "deleted_at = NULL, merged_into_id = NULL");

    public Task PurgeAsync(Guid id) => database.RunAsync(c =>
    {
        var ids = c.Query<string>("SELECT id FROM profile WHERE id = @id OR merged_into_id = @id", new { id = id.ToString() }).ToList();
        foreach (var profile in ids)
        {
            c.Execute(
                "INSERT OR IGNORE INTO tombstone (entity, entity_id, deleted_at, deleted_by) VALUES ('profile', @profile, @now, @by)",
                new { profile, now = database.Now(), by = database.Device.Id });
            Purge(c, database, profile);
        }
    });

    public Task MergeAsync(Guid source, Guid target)
    {
        if (source == target)
        {
            throw new GameRuleException(GameRule.MergeWithSelf);
        }

        return database.RunAsync(c =>
        {
            var root = c.ExecuteScalar<string?>(
                "SELECT coalesce(merged_into_id, id) FROM profile WHERE id = @target", new { target = target.ToString() });
            if (root is null || root == source.ToString())
            {
                throw new AppException(AppError.Conflict);
            }

            // References always point directly to the final profile.
            c.Execute(
                """
                UPDATE profile SET merged_into_id = @root, updated_at = max(@now, updated_at + 1), updated_by = @by
                WHERE id = @source OR merged_into_id = @source
                """,
                new { root, source = source.ToString(), now = database.Now(), by = database.Device.Id });
        });
    }

    public Task<ProfileDto?> GetLastAsync() => database.RunAsync(c => c
        .Query<Row>(
            $"SELECT {Columns} FROM profile WHERE id = (SELECT last_profile_id FROM device WHERE id = @id) AND deleted_at IS NULL AND merged_into_id IS NULL",
            new { id = deviceId ?? database.Device.Id })
        .Select(ToDto)
        .FirstOrDefault());

    public Task SetLastAsync(Guid id) => database.RunAsync(c => c.Execute(
        "UPDATE device SET last_profile_id = @id WHERE id = @device", new { id = id.ToString(), device = deviceId ?? database.Device.Id }));

    /// <summary>Removes a profile and its data. An unnamed guest remains in shared matches.</summary>
    internal static void Purge(SqliteConnection c, DartsDatabase database, string profile)
    {
        var sessions = c.Query<string>("SELECT DISTINCT session_id FROM participant WHERE profile_id = @profile", new { profile }).ToList();
        c.Execute(
            """
            DELETE FROM visit WHERE participant_id IN (SELECT id FROM participant WHERE profile_id = @profile);
            DELETE FROM task WHERE participant_id IN (SELECT id FROM participant WHERE profile_id = @profile);
            UPDATE participant SET kind = 'guest', profile_id = NULL WHERE profile_id = @profile;
            DELETE FROM setting WHERE scope = 'profile' AND scope_id = @profile;
            DELETE FROM profile WHERE id = @profile;
            """,
            new { profile });
        foreach (var session in sessions)
        {
            var args = new { session, now = database.Now(), by = database.Device.Id };
            if (c.ExecuteScalar<long>("SELECT count(*) FROM participant WHERE session_id = @session AND kind = 'profile'", args) > 0)
            {
                Touch(c, database, session);
                continue;
            }

            DeleteSession(c, args);
        }
    }

    /// <summary>Deletes a session and records that. Expects the values session, now and by.</summary>
    internal static void DeleteSession(SqliteConnection c, object args) => c.Execute(
        """
        INSERT OR IGNORE INTO tombstone (entity, entity_id, deleted_at, deleted_by) VALUES ('session', @session, @now, @by);
        DELETE FROM session WHERE id = @session;
        """,
        args);

    /// <summary>Records a change to the session so that the sync notices it.</summary>
    internal static void Touch(SqliteConnection c, DartsDatabase database, string session) => c.Execute(
        "UPDATE session SET updated_at = max(@now, updated_at + 1), updated_by = @by WHERE id = @session",
        new { session, now = database.Now(), by = database.Device.Id });

    private static string Clean(string name)
    {
        name = name.Trim();
        return name.Length is 0 or > 50 ? throw new GameRuleException(GameRule.NameLength) : name;
    }

    private static ProfileDto ToDto(Row row) => new(
        Guid.Parse(row.Id),
        row.Name,
        DateTimeOffset.FromUnixTimeMilliseconds(row.CreatedAt),
        row.DeletedAt is not null,
        row.MergedInto is null ? null : Guid.Parse(row.MergedInto));

    private Task<IReadOnlyList<ProfileDto>> QueryAsync(string where) => database.RunAsync(c =>
        (IReadOnlyList<ProfileDto>)[.. c.Query<Row>($"SELECT {Columns} FROM profile {where} ORDER BY name COLLATE NOCASE, created_at").Select(ToDto)]);

    private Task UpdateAsync(Guid id, string assignment, object? value = null) => database.RunAsync(c =>
    {
        var rows = c.Execute(
            $"UPDATE profile SET {assignment}, updated_at = max(@now, updated_at + 1), updated_by = @by WHERE id = @id",
            new { id = id.ToString(), value, now = database.Now(), by = database.Device.Id });
        if (rows == 0)
        {
            throw new AppException(AppError.NotFound);
        }
    });

    private sealed class Row
    {
        public string Id { get; init; } = "";

        public string Name { get; init; } = "";

        public long CreatedAt { get; init; }

        public long? DeletedAt { get; init; }

        public string? MergedInto { get; init; }
    }
}

public sealed class SettingsStore(DartsDatabase database) : ISettingsService
{
    public Task<string?> GetJsonAsync(SettingScope scope, string key, Guid? profileId) => database.RunAsync(c => c.ExecuteScalar<string?>(
        "SELECT value_json FROM setting WHERE scope = @scope AND scope_id = @id AND key = @key",
        new { scope = Name(scope), id = ScopeId(scope, profileId), key }));

    public Task SetJsonAsync(SettingScope scope, string key, string json, Guid? profileId) => database.RunAsync(c => c.Execute(
        """
        INSERT INTO setting (scope, scope_id, key, value_json, updated_at, updated_by) VALUES (@scope, @id, @key, @json, @now, @by)
        ON CONFLICT (scope, scope_id, key) DO UPDATE
        SET value_json = excluded.value_json, updated_at = max(excluded.updated_at, updated_at + 1), updated_by = excluded.updated_by
        """,
        new { scope = Name(scope), id = ScopeId(scope, profileId), key, json, now = database.Now(), by = database.Device.Id }));

    private static string Name(SettingScope scope) => scope.ToString().ToLowerInvariant();

    private string ScopeId(SettingScope scope, Guid? profileId) => scope switch
    {
        SettingScope.Global => "",
        SettingScope.Device => database.Device.Id,
        _ => profileId?.ToString() ?? throw new ArgumentNullException(nameof(profileId)),
    };
}

public sealed class MaintenanceStore(DartsDatabase database) : IMaintenanceService
{
    public string DatabasePath => database.Path;

    public Task<string> BackupAsync() => database.BackupAsync();
}
