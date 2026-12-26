using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Net;
using DartsMaster.Application.Statistics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace DartsMaster.RemoteClient;

/// <summary>Client mode: the application interfaces work on the host, and changes made on other devices arrive live.</summary>
public sealed class ClientController(IClientConfigStore config, SyncController sync) : IClientControl, IAsyncDisposable
{
    private HostConnection? _connection;
    private HubConnection? _live;

    public event Action? Changed;

    public bool IsActive => _connection is not null;

    public bool IsConnected => _live?.State == HubConnectionState.Connected;

    public async Task<DartsServices> ConnectAsync(DartsServices local, CancellationToken cancellation = default)
    {
        var remote = config.Current.Remote ?? throw new InvalidOperationException("No host paired.");
        await CloseAsync();

        var connection = HostConnection.ToPaired(remote);
        HubConnection? live = null;
        try
        {
            var own = sync.OwnHandshake();
            var host = await connection.HandshakeAsync(own, cancellation);
            if (connection.ProtocolVersion < RemoteCall.MinProtocol)
            {
                throw new AppException(AppError.HostOutdated, $"{own.AppVersion} / {host.AppVersion}");
            }

            var events = new HostEvents();
            live = Build(connection, remote);
            live.On<MatchUpdate>(RemoteCall.MatchChanged, events.RaiseMatch);
            live.On(RemoteCall.SessionsChanged, events.RaiseSessions);
            live.Reconnecting += Notify;
            live.Closed += Notify;
            live.Reconnected += _ =>
            {
                // Messages sent during the interruption are lost.
                events.RaiseSessions();
                return Notify(null);
            };

            // The first call checks the device token and reports the reason if it is no longer valid.
            var profiles = RemoteService.Create<IProfileService>(connection, events);
            await profiles.GetLastAsync();

            // The profiles and matches of this device should be available on the host as well.
            await sync.TryAutoSyncAsync();
            try
            {
                await live.StartAsync(cancellation);
            }
            catch (Exception e) when (e is HttpRequestException or IOException or System.Net.WebSockets.WebSocketException or TimeoutException)
            {
                throw new AppException(AppError.HostUnreachable, null, e);
            }

            _connection = connection;
            _live = live;
            config.Update(c => c with { WorkOnHost = true });
            Changed?.Invoke();
            return local with
            {
                Profiles = profiles,
                Settings = new SharedSettings(local.Settings, RemoteService.Create<ISettingsService>(connection, events)),
                Matches = RemoteService.Create<IMatchService>(connection, events),
                Board = RemoteService.Create<IBoardService>(connection, events),
                Mental = RemoteService.Create<IMentalService>(connection, events),
                Statistics = RemoteService.Create<IStatisticsService>(connection, events),
            };
        }
        catch
        {
            if (live is not null)
            {
                await live.DisposeAsync();
            }

            connection.Dispose();
            throw;
        }
    }

    public async Task DisconnectAsync()
    {
        config.Update(c => c with { WorkOnHost = false });
        await CloseAsync();
        Changed?.Invoke();

        // Brings along what was played on the host in the meantime.
        await sync.TryAutoSyncAsync();
    }

    public async ValueTask DisposeAsync() => await CloseAsync();

    private static HubConnection Build(HostConnection connection, RemoteHost remote)
    {
        var builder = new HubConnectionBuilder()
            .WithUrl(new Uri(connection.BaseAddress, RemoteCall.LivePath), options =>
            {
                options.Headers["Authorization"] = $"Bearer {remote.Token}";
                options.HttpMessageHandlerFactory = _ => connection.CreateHandler();
                options.WebSocketConfiguration = socket =>
                {
                    socket.Proxy = null;
                    socket.RemoteCertificateValidationCallback = connection.Validate;
                };
            })
            .WithAutomaticReconnect(new RetryForever());
        builder.Services.Configure<JsonHubProtocolOptions>(o => Json.Configure(o.PayloadSerializerOptions));
        return builder.Build();
    }

    private Task Notify(Exception? error)
    {
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    private async Task CloseAsync()
    {
        var (live, connection) = (_live, _connection);
        (_live, _connection) = (null, null);
        if (live is not null)
        {
            await live.DisposeAsync();
        }

        connection?.Dispose();
    }

    /// <summary>Settings such as the theme belong to this device, no matter where the data is.</summary>
    private sealed class SharedSettings(ISettingsService own, ISettingsService host) : ISettingsService
    {
        public Task<string?> GetJsonAsync(SettingScope scope, string key, Guid? profileId) => For(scope).GetJsonAsync(scope, key, profileId);

        public Task SetJsonAsync(SettingScope scope, string key, string json, Guid? profileId) => For(scope).SetJsonAsync(scope, key, json, profileId);

        private ISettingsService For(SettingScope scope) => scope == SettingScope.Device ? own : host;
    }

    /// <summary>A phone may be out of reach for a while, so there is no limit.</summary>
    private sealed class RetryForever : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext retryContext) =>
            TimeSpan.FromSeconds(retryContext.PreviousRetryCount switch { 0 => 0.2, < 5 => 1, _ => 5 });
    }
}
