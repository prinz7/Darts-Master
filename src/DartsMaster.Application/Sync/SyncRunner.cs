namespace DartsMaster.Application.Sync;

public sealed record SyncResult(int Received, int Sent);

/// <summary>Syncs two sides. Every step is valid on its own, so an interruption does no harm.</summary>
public static class SyncRunner
{
    private const int BatchSize = 50;

    /// <param name="local">Local database.</param>
    /// <param name="remote">The other side.</param>
    /// <param name="pullOnly">Read only, for example from a file on a storage device.</param>
    /// <param name="cancellation">Cancels between two packages.</param>
    public static async Task<SyncResult> RunAsync(
        ISyncStore local, ISyncStore remote, bool pullOnly = false, CancellationToken cancellation = default)
    {
        // Deletions first, so that nothing deleted is transferred.
        var mine = await local.GetManifestAsync(cancellation);
        var theirs = await remote.GetManifestAsync(cancellation);
        var received = await TransferTombstonesAsync(theirs, mine, local, cancellation);
        var sent = pullOnly ? 0 : await TransferTombstonesAsync(mine, theirs, remote, cancellation);
        if (received > 0)
        {
            mine = await local.GetManifestAsync(cancellation);
        }

        if (sent > 0)
        {
            theirs = await remote.GetManifestAsync(cancellation);
        }

        var dead = mine.Tombstones.Concat(theirs.Tombstones).Select(t => t.Id).ToHashSet();
        received += await TransferAsync(remote, theirs, local, mine, dead, cancellation);
        if (!pullOnly)
        {
            sent += await TransferAsync(local, mine, remote, theirs, dead, cancellation);
        }

        return new SyncResult(received, sent);
    }

    private static async Task<int> TransferTombstonesAsync(
        SyncManifest source, SyncManifest target, ISyncStore store, CancellationToken cancellation)
    {
        var known = target.Tombstones.Select(t => t.Id).ToHashSet();
        var missing = source.Tombstones.Where(t => !known.Contains(t.Id)).ToList();
        return missing.Count == 0 ? 0 : await store.ImportAsync(new SyncBundle { Tombstones = missing }, cancellation);
    }

    private static async Task<int> TransferAsync(
        ISyncStore from, SyncManifest source, ISyncStore to, SyncManifest target, HashSet<string> dead, CancellationToken cancellation)
    {
        List<string> Newer(Func<SyncManifest, IReadOnlyDictionary<string, VersionStamp>> part) =>
        [
            .. part(source)
                .Where(e => !dead.Contains(e.Key) && (!part(target).TryGetValue(e.Key, out var own) || own.CompareTo(e.Value) < 0))
                .OrderBy(e => e.Key, StringComparer.Ordinal)
                .Select(e => e.Key),
        ];

        var changes = 0;
        var profiles = Newer(m => m.Profiles);
        var settings = Newer(m => m.Settings);
        if (profiles.Count + settings.Count > 0)
        {
            changes += await to.ImportAsync(await from.ExportAsync(new SyncRequest(profiles, settings, []), cancellation), cancellation);
        }

        foreach (var batch in Newer(m => m.Sessions).Chunk(BatchSize))
        {
            changes += await to.ImportAsync(await from.ExportAsync(new SyncRequest([], [], batch), cancellation), cancellation);
        }

        return changes;
    }
}
