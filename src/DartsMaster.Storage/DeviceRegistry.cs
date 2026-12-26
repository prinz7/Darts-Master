using Dapper;
using DartsMaster.Application.Net;

namespace DartsMaster.Storage;

public sealed class DeviceRegistry(DartsDatabase database) : IDeviceRegistry
{
    public Task<IReadOnlyList<PairedDevice>> ListPairedAsync() => database.RunAsync(c => (IReadOnlyList<PairedDevice>)
    [
        .. c.Query<(string Id, string Name, string Platform, long? SyncAt)>(
                "SELECT id, name, platform, last_sync_at FROM device WHERE token_hash IS NOT NULL ORDER BY name COLLATE NOCASE")
            .Select(d => new PairedDevice(d.Id, d.Name, d.Platform, d.SyncAt is { } at ? DateTimeOffset.FromUnixTimeMilliseconds(at) : null)),
    ]);

    public Task AddPairedAsync(string id, string name, string platform, string tokenHash) => database.RunAsync(c => c.Execute(
        """
        INSERT INTO device (id, name, platform, token_hash, created_at, last_seen_at) VALUES (@id, @name, @platform, @tokenHash, @now, @now)
        ON CONFLICT (id) DO UPDATE SET name = excluded.name, platform = excluded.platform, token_hash = excluded.token_hash, last_seen_at = excluded.last_seen_at
        """,
        new { id, name, platform, tokenHash, now = database.Now() }));

    public Task RevokeAsync(string id) => database.RunAsync(c => c.Execute("UPDATE device SET token_hash = NULL WHERE id = @id", new { id }));

    public Task<string?> FindByTokenAsync(string tokenHash) => database.RunAsync(c =>
        c.ExecuteScalar<string?>("SELECT id FROM device WHERE token_hash = @tokenHash", new { tokenHash }));

    public Task MarkSyncedAsync(string id) => database.RunAsync(c => c.Execute(
        "UPDATE device SET last_sync_at = @now, last_seen_at = @now WHERE id = @id", new { id, now = database.Now() }));
}
