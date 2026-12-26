using DartsMaster.Application;
using DartsMaster.Application.Net;
using DartsMaster.Application.Sync;
using DartsMaster.RemoteClient;
using DartsMaster.Storage;

namespace DartsMaster.Startup;

/// <summary>Creates the server of this device. Android has none.</summary>
internal delegate IHostControl HostFactory(AppPaths paths, DartsDatabase database, ISyncStore syncStore, SharedServices shared, IClientConfigStore config, TimeProvider clock);

/// <summary>Connects user interface, database and network. Compiled into every app with a user interface.</summary>
internal sealed class Composition : IAsyncDisposable
{
    private readonly DartsDatabase _database;
    private readonly IHostControl _host;
    private readonly SyncController _sync;
    private readonly ClientController _client;

    public Composition(AppPaths paths, HostFactory createHost, TimeProvider? timeProvider = null, string? deviceName = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        var config = new ClientConfigStore(paths.ConfigFile, deviceName);
        _database = DartsDatabase.Open(config.Current.DatabasePath ?? paths.DefaultDatabase, config.Device, clock);
        var notifier = new SessionNotifier();
        var shared = new LocalServices(_database, clock, notifier).Shared;
        var syncStore = new SyncStore(_database, notifier);
        _host = createHost(paths, _database, syncStore, shared, config, clock);
        _sync = new SyncController(
            config, syncStore, new FileSync(_database, config.Device, notifier).ImportAsync, DeviceIdentity.CurrentPlatform, DartsDatabase.LatestVersion, clock);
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
        if (_host is IAsyncDisposable host)
        {
            await host.DisposeAsync();
        }

        _database.Dispose();
    }

    /// <summary>Syncs in the background if a host is paired and reachable.</summary>
    public void SyncInBackground() => _ = Task.Run(_sync.TryAutoSyncAsync);
}
