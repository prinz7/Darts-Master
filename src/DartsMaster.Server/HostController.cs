using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text.Json;
using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Net;
using DartsMaster.Application.Sync;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using QRCoder;

namespace DartsMaster.Server;

/// <summary>Encrypted server for syncing and client mode. Runs inside the desktop app or in the dedicated server.</summary>
public sealed class HostController(
    Func<HostIdentity> loadIdentity,
    ISyncStore store,
    SharedServices shared,
    IDeviceRegistry devices,
    Func<string> hostName,
    int schemaVersion,
    TimeProvider clock) : IHostControl, IAsyncDisposable
{
    private const long SmallRequest = 16 * 1024;
    private const long LargeRequest = 128 * 1024 * 1024;

    private readonly PairingDesk _desk = new(clock);
    private HostIdentity? _identity;
    private WebApplication? _app;
    private Action<MatchUpdate>? _announce;
    private Action? _announceSessions;

    public event Action? Changed;

    public bool IsRunning => _app is not null;

    /// <summary>Actual port, relevant when started with port 0.</summary>
    public int Port { get; private set; }

    public async Task StartAsync(int port)
    {
        if (IsRunning)
        {
            return;
        }

        _identity ??= loadIdentity();
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().UseKestrelHttpsConfiguration().ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = LargeRequest;
            options.ListenAnyIP(port, listen =>
            {
                listen.Protocols = HttpProtocols.Http1AndHttp2;
                listen.UseHttps(_identity.Certificate, https => https.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13);
            });
        });
        builder.Services.AddSingleton<IHostLifetime, ExternalLifetime>();
        builder.Services.AddRoutingCore();
        builder.Services.ConfigureHttpJsonOptions(o => Json.Configure(o.SerializerOptions));
        builder.Services.AddSingleton<LiveConnections>();
        builder.Services.AddSignalR().AddJsonProtocol(o => Json.Configure(o.PayloadSerializerOptions));
        var app = builder.Build();
        app.Use(AuthorizeAsync);
        app.UseRouting();
        MapEndpoints(app);
        app.UseEndpoints(_ => { });
        try
        {
            await app.StartAsync().ConfigureAwait(false);
        }
        catch (IOException e)
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw new AppException(AppError.PortInUse, $"{port}", e);
        }

        Port = app.Urls.Select(u => new Uri(u.Replace("[::]", "localhost", StringComparison.Ordinal)).Port).First();
        _app = app;
        var hub = app.Services.GetRequiredService<IHubContext<LiveHub>>();
        _announce = update => _ = hub.Clients.All.SendAsync(RemoteCall.MatchChanged, update);
        shared.Matches.Changed += _announce;
        _announceSessions = () => _ = hub.Clients.All.SendAsync(RemoteCall.SessionsChanged);
        shared.Statistics.Changed += _announceSessions;
        Changed?.Invoke();
    }

    public async Task StopAsync()
    {
        if (_app is not { } app)
        {
            return;
        }

        _app = null;
        shared.Matches.Changed -= _announce;
        shared.Statistics.Changed -= _announceSessions;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await app.StopAsync(timeout.Token).ConfigureAwait(false);
        await app.DisposeAsync().ConfigureAwait(false);
        Changed?.Invoke();
    }

    public PairingOffer CreateOffer()
    {
        if (!IsRunning)
        {
            throw new InvalidOperationException("The server is not running.");
        }

        var (code, expiresAt) = _desk.Open(_identity!.Fingerprint);
        var addresses = LocalAddresses();
        var link = new PairingLink(addresses, Port, code.ToString()).ToString();
        using var data = QRCodeGenerator.GenerateQrCode(link, QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(data);
        return new PairingOffer(addresses, Port, code.ToString(), qr.GetGraphic(8), expiresAt);
    }

    public Task<IReadOnlyList<PairedDevice>> ListDevicesAsync() => devices.ListPairedAsync();

    public async Task RemoveDeviceAsync(string id)
    {
        await devices.RevokeAsync(id).ConfigureAwait(false);
        _app?.Services.GetRequiredService<LiveConnections>().Abort(id);
        Changed?.Invoke();
    }

    /// <summary>
    /// The program decides when it ends. By default, the web host would intercept the signal to
    /// terminate and only stop itself, so that the app would stay open, for example when logging out.
    /// </summary>
    private sealed class ExternalLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _identity?.Dispose();
    }

    /// <summary>Addresses in the home network. Interfaces with a gateway come first, as they most likely lead to the router.</summary>
    private static IReadOnlyList<string> LocalAddresses() =>
    [
        .. NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(n => n.GetIPProperties())
            .OrderByDescending(p => p.GatewayAddresses.Count > 0)
            .SelectMany(p => p.UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal))
            .Select(a => a.ToString())
            .Distinct()
            .Take(4),
    ];

    /// <summary>Checks the device token before the body of a request is read.</summary>
    private async Task AuthorizeAsync(HttpContext context, RequestDelegate next)
    {
        if (context.Request.Path == HandshakeInfo.Path || IsPairing(context.Request.Path))
        {
            context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = SmallRequest;
            await next(context);
            return;
        }

        const string scheme = "Bearer ";
        var header = context.Request.Headers.Authorization.ToString();
        var device = header.StartsWith(scheme, StringComparison.Ordinal)
            ? await devices.FindByTokenAsync(Fingerprint.HashToken(header[scheme.Length..]))
            : null;
        if (device is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        context.Items["device"] = device;
        await next(context);
    }

    private void MapEndpoints(WebApplication app)
    {
        app.MapPost(HandshakeInfo.Path, (HandshakeInfo _) => new HandshakeInfo
        {
            Product = HandshakeInfo.ProductName,
            AppVersion = Protocol.AppVersion,
            ProtocolMin = Protocol.Min,
            ProtocolMax = Protocol.Max,
            SchemaVersion = schemaVersion,
            Time = clock.UnixNow(),
        });

        app.MapPost($"{RemoteCall.Prefix}/{{service}}/{{method}}", (HttpContext context, string service, string method, JsonElement body) =>
            RemoteCalls.RunAsync(shared, (string)context.Items["device"]!, service, method, body));
        app.MapHub<LiveHub>(RemoteCall.LivePath);

        // The format for pairing and syncing is the same in all supported versions.
        for (var version = Protocol.Min; version <= Protocol.Max; version++)
        {
            MapSync(app, $"/api/v{version}");
        }
    }

    private static bool IsPairing(PathString path) =>
        Enumerable.Range(Protocol.Min, Protocol.Max - Protocol.Min + 1).Any(v => path == $"/api/v{v}/pair");

    private void MapSync(WebApplication app, string api)
    {
        app.MapPost($"{api}/pair", async (PairRequest request) =>
        {
            if (!Guid.TryParse(request.DeviceId, out var id) || request.DeviceName.Length is 0 or > 100 || request.Platform.Length > 30)
            {
                return Results.BadRequest();
            }

            if (!_desk.TryRedeem(request.Secret))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            await devices.AddPairedAsync(id.ToString(), request.DeviceName, request.Platform, Fingerprint.HashToken(token));
            Changed?.Invoke();
            return Results.Json(new PairResponse(token, hostName()));
        });

        app.MapGet($"{api}/sync/manifest", (CancellationToken cancellation) => store.GetManifestAsync(cancellation));
        app.MapPost($"{api}/sync/export", (SyncRequest request, CancellationToken cancellation) => store.ExportAsync(request, cancellation));
        app.MapPost($"{api}/sync/import", (SyncBundle bundle, CancellationToken cancellation) => store.ImportAsync(bundle, cancellation));
        app.MapPost($"{api}/sync/done", async (HttpContext context) =>
        {
            await devices.MarkSyncedAsync((string)context.Items["device"]!);
            Changed?.Invoke();
        });
    }
}
