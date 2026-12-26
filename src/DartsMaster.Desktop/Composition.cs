using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Statistics;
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

    public Composition(AppPaths paths, TimeProvider? timeProvider = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        var config = new ClientConfigStore(paths.ConfigFile);
        _database = DartsDatabase.Open(config.Current.DatabasePath ?? paths.DefaultDatabase, config.Device, clock);
        var notifier = new SessionNotifier();
        var games = new GameRepository(_database);
        var syncStore = new SyncStore(_database);
        _host = new HostController(
            () => HostIdentity.LoadOrCreate(paths.HostKeyFile, PrivateFile.Write),
            syncStore,
            new DeviceRegistry(_database),
            () => config.Current.DeviceName,
            DartsDatabase.LatestVersion,
            clock);
        _sync = new SyncController(
            config, syncStore, new FileSync(_database, config.Device).ImportAsync, DeviceIdentity.CurrentPlatform, DartsDatabase.LatestVersion, clock);
        notifier.SessionsChanged += SyncInBackground;
        Services = new DartsServices(
            new ProfileStore(_database),
            new SettingsStore(_database),
            new MaintenanceStore(_database),
            new MatchService(games, clock, notifier),
            new BoardService(games, clock, notifier, Random.Shared),
            new MentalService(games, notifier, Random.Shared),
            new StatisticsService(games, clock, notifier),
            _host,
            _sync,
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
        await _host.DisposeAsync();
        _database.Dispose();
    }

    private void SyncInBackground() => _ = Task.Run(_sync.TryAutoSyncAsync);
}
