using DartsMaster.Application;
using DartsMaster.RemoteClient;
using DartsMaster.Server;
using DartsMaster.Storage;

namespace DartsMaster.Desktop;

/// <summary>Connects user interface, database and network.</summary>
public sealed class Composition : IAsyncDisposable
{
    private readonly DartsDatabase _database;
    private readonly HostController _host;
    private readonly SyncController _sync;
    private readonly ClientController _client;

    public Composition(AppPaths paths, TimeProvider? timeProvider = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        var config = new ClientConfigStore(paths.ConfigFile);
        _database = DartsDatabase.Open(config.Current.DatabasePath ?? paths.DefaultDatabase, config.Device, clock);
        var notifier = new SessionNotifier();
        var shared = new LocalServices(_database, clock, notifier).Shared;
        var syncStore = new SyncStore(_database);
        _host = new HostController(
            () => HostIdentity.LoadOrCreate(paths.HostKeyFile, PrivateFile.Write),
            syncStore,
            shared,
            new DeviceRegistry(_database),
            () => config.Current.DeviceName,
            DartsDatabase.LatestVersion,
            clock);
        _sync = new SyncController(
            config, syncStore, new FileSync(_database, config.Device).ImportAsync, DeviceIdentity.CurrentPlatform, DartsDatabase.LatestVersion, clock);
        _client = new ClientController(config, _sync);
        notifier.SessionsChanged += SyncInBackground;
        Services = new DartsServices(
            shared.Profiles(config.Device.Id),
            shared.Settings,
            new MaintenanceStore(_database),
            shared.Matches,
            shared.Board,
            shared.Mental,
            shared.Statistics,
            _host,
            _sync,
            _client,
            config);
    }

    public DartsServices Services { get; }

    /// <summary>Starts the host if enabled and syncs once.</summary>
    public async Task StartNetworkAsync()
    {
        if (Services.Config.Current is { HostEnabled: true, HostPort: var port })
        {
            try
            {
                await _host.StartAsync(port);
            }
            catch (AppException)
            {
                // Port in use: the app remains usable and the settings show the host as switched off.
            }
        }

        await _sync.TryAutoSyncAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _client.DisposeAsync();
        await _host.DisposeAsync();
        _database.Dispose();
    }

    private void SyncInBackground() => _ = Task.Run(_sync.TryAutoSyncAsync);
}
