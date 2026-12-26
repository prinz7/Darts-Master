using DartsMaster.Application;
using DartsMaster.Application.Sync;

namespace DartsMaster.Storage;

/// <summary>Imports the data of a second database file, reading from a copy.</summary>
public sealed class FileSync(DartsDatabase database, DeviceIdentity device, SessionNotifier? notifier = null)
{
    public async Task<SyncResult> ImportAsync(string path, CancellationToken cancellation)
    {
        var folder = Directory.CreateTempSubdirectory("darts-import-").FullName;
        try
        {
            using var copy = await Task.Run(() => DartsDatabase.OpenCopy(path, Path.Combine(folder, "kopie.db"), device), cancellation);
            return await SyncRunner.RunAsync(new SyncStore(database, notifier), new SyncStore(copy), pullOnly: true, cancellation);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
