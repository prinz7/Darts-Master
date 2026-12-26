using System.Net;
using System.Net.Http.Json;
using DartsMaster.Application;
using DartsMaster.Application.Net;
using DartsMaster.Application.Sync;
using DartsMaster.RemoteClient;
using DartsMaster.Server;
using DartsMaster.Storage;

namespace DartsMaster.Network.Tests;

public sealed class ConnectionTests : IAsyncLifetime
{
    private readonly Side _host = new("Host-PC");
    private readonly Side _phone = new("Handy");

    public async ValueTask InitializeAsync() => await _host.Host.StartAsync(0);

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await _phone.DisposeAsync();
    }

    private static async Task<AppError> ErrorAsync(Func<Task> action) => (await Assert.ThrowsAsync<AppException>(action)).Error;

    private Task PairAsync(string? code = null) =>
        _phone.Sync.PairAsync("127.0.0.1", _host.Host.Port, code ?? _host.Host.CreateOffer().Code);

    [Fact]
    public async Task Pairs_and_syncs_over_tls()
    {
        var max = await _host.Profiles.CreateAsync("Max");
        await _phone.Profiles.CreateAsync("Eva");
        await PairAsync();
        Assert.Equal("Host-PC", _phone.Sync.Host!.Name);
        Assert.Equal(new SyncResult(1, 1), await _phone.Sync.SyncAsync());
        Assert.Contains(await _phone.Profiles.ListAsync(), p => p.Id == max.Id);
        Assert.Equal(2, (await _host.Profiles.ListAsync()).Count);

        var device = Assert.Single(await _host.Host.ListDevicesAsync());
        Assert.Equal("Handy", device.Name);
        Assert.NotNull(device.LastSyncAt);
        Assert.NotNull(_phone.Sync.Host.LastSyncAt);

        // The same key applies after a restart of the host.
        var port = _host.Host.Port;
        await _host.Host.DisposeAsync();
        _host.Host = _host.CreateHost();
        await _host.Host.StartAsync(port);
        Assert.Equal(new SyncResult(0, 0), await _phone.Sync.SyncAsync());
    }

    [Fact]
    public async Task Code_works_only_once_and_expires()
    {
        var code = _host.Host.CreateOffer().Code;
        await PairAsync(code.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal));
        Assert.Equal(AppError.PairingRejected, await ErrorAsync(() => PairAsync(code)));

        code = _host.Host.CreateOffer().Code;
        _host.Clock.Offset += PairingDesk.Lifetime;
        Assert.Equal(AppError.PairingRejected, await ErrorAsync(() => PairAsync(code)));
    }

    [Fact]
    public async Task Five_wrong_secrets_invalidate_the_code()
    {
        var code = _host.Host.CreateOffer().Code;
        var wrong = code[..^4] + (code.EndsWith("0000", StringComparison.Ordinal) ? "1111" : "0000");
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(AppError.PairingRejected, await ErrorAsync(() => PairAsync(wrong)));
        }

        Assert.Equal(AppError.PairingRejected, await ErrorAsync(() => PairAsync(code)));
    }

    [Fact]
    public async Task Foreign_host_is_detected_before_the_secret_is_sent()
    {
        await using var other = new Side("Fremd");
        await other.Host.StartAsync(0);
        var code = _host.Host.CreateOffer().Code;
        Assert.Equal(AppError.PairingCodeInvalid, await ErrorAsync(() => _phone.Sync.PairAsync("127.0.0.1", other.Host.Port, code)));
        Assert.Null(_phone.Sync.Host);

        // The code was not revealed and is still valid at the real host.
        await PairAsync(code);

        // Later the foreign computer pretends to be the host.
        _phone.Config.Update(c => c with { Remote = c.Remote! with { Port = other.Host.Port } });
        Assert.Equal(AppError.HostIdentityChanged, await ErrorAsync(() => _phone.Sync.SyncAsync()));
    }

    [Fact]
    public async Task Removed_device_loses_access()
    {
        await PairAsync();
        await _host.Host.RemoveDeviceAsync(_phone.Config.Current.DeviceId);
        Assert.Equal(AppError.DeviceUnknown, await ErrorAsync(() => _phone.Sync.SyncAsync()));
        Assert.Equal(SyncState.Failed, _phone.Sync.State);
        await PairAsync();
        await _phone.Sync.SyncAsync();
        Assert.Null(_phone.Sync.LastError);
    }

    [Fact]
    public async Task Unknown_callers_get_nothing()
    {
        await _host.Profiles.CreateAsync("Geheim");
        using var http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator })
        {
            BaseAddress = new Uri($"https://127.0.0.1:{_host.Host.Port}"),
        };
        foreach (var path in new[] { "/", "/api/v1/sync/manifest", "/api/v1/sync/export" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(path)).StatusCode);
        }

        using var handshake = await http.PostAsJsonAsync(HandshakeInfo.Path, new HandshakeInfo());
        var text = await handshake.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Geheim", text);
        Assert.DoesNotContain("Host-PC", text);
        using var huge = await http.PostAsync($"{"/api/v1/pair"}", new StringContent(new string(' ', 100_000), null, "application/json"));
        Assert.False(huge.IsSuccessStatusCode);

        // A connection without TLS is not established.
        using var plain = new HttpClient();
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => plain.GetAsync($"http://127.0.0.1:{_host.Host.Port}/api/handshake"));
    }

    [Fact]
    public async Task Clock_skew_needs_confirmation()
    {
        await PairAsync();
        _phone.Clock.Offset = TimeSpan.FromMinutes(20);
        Assert.Equal(AppError.ClockSkew, await ErrorAsync(() => _phone.Sync.SyncAsync()));
        await _phone.Sync.SyncAsync(ignoreClockSkew: true);
    }

    [Fact]
    public async Task Unreachable_host_and_occupied_port_are_reported()
    {
        await PairAsync();
        var port = _host.Host.Port;
        Assert.Equal(AppError.PortInUse, await ErrorAsync(() => _phone.Host.StartAsync(port)));
        await _host.Host.StopAsync();
        Assert.Equal(AppError.HostUnreachable, await ErrorAsync(() => _phone.Sync.SyncAsync()));
        await _phone.Sync.TryAutoSyncAsync();
    }

    [Fact]
    public async Task Second_file_is_merged()
    {
        await _phone.Profiles.CreateAsync("Eva");
        _phone.Database.Dispose();
        Assert.Equal(1, (await _host.Sync.ImportFileAsync(_phone.Database.Path)).Received);
        Assert.Equal(AppError.NotADatabase, await ErrorAsync(() => _host.Sync.ImportFileAsync(_phone.Paths.ConfigFile)));
    }

    [Theory]
    [InlineData(1, 1, 1, 1, 1)]
    [InlineData(1, 3, 2, 5, 3)]
    [InlineData(2, 5, 1, 3, 3)]
    public void Negotiates_the_highest_common_version(int deviceMin, int deviceMax, int hostMin, int hostMax, int expected) =>
        Assert.Equal(expected, Protocol.Negotiate(Info(deviceMin, deviceMax), Info(hostMin, hostMax)));

    [Fact]
    public void Incompatible_versions_name_the_outdated_side()
    {
        Assert.Equal(AppError.ClientOutdated, Assert.Throws<AppException>(() => Protocol.Negotiate(Info(1, 2), Info(3, 4))).Error);
        Assert.Equal(AppError.HostOutdated, Assert.Throws<AppException>(() => Protocol.Negotiate(Info(3, 4), Info(1, 2))).Error);
        Assert.Equal(AppError.NotADartsMasterHost, Assert.Throws<AppException>(() => Protocol.Negotiate(Info(1, 1), new HandshakeInfo())).Error);
    }

    [Fact]
    public void Pairing_code_tolerates_typing_variants()
    {
        var fingerprint = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var code = PairingCode.Create(fingerprint);
        Assert.Equal(24, code.ToString().Length);
        Assert.True(PairingCode.TryParse(code.ToString().Replace('0', 'O').Replace('1', 'l'), out var parsed));
        Assert.Equal(code, parsed);
        Assert.True(parsed.Matches(fingerprint));
        fingerprint[9] ^= 1;
        Assert.False(parsed.Matches(fingerprint));
        Assert.False(PairingCode.TryParse("ABC", out _));
        Assert.False(PairingCode.TryParse(new string('U', 20), out _));
    }

    private static HandshakeInfo Info(int min, int max) =>
        new() { Product = HandshakeInfo.ProductName, ProtocolMin = min, ProtocolMax = max, AppVersion = "1.0.0" };

    private sealed class Side : IAsyncDisposable
    {
        public Side(string name)
        {
            Paths = AppPaths.Create(Directory.CreateTempSubdirectory("darts-net-").FullName);
            Config = new ClientConfigStore(Paths.ConfigFile);
            Config.Update(c => c with { DeviceName = name });
            Database = DartsDatabase.Open(Paths.DefaultDatabase, Config.Device);
            Profiles = new ProfileStore(Database);
            Host = CreateHost();
            Sync = new SyncController(
                Config, new SyncStore(Database), new FileSync(Database, Config.Device).ImportAsync, "test", DartsDatabase.LatestVersion, Clock);
        }

        public AppPaths Paths { get; }

        public ClientConfigStore Config { get; }

        public DartsDatabase Database { get; }

        public ProfileStore Profiles { get; }

        public SyncController Sync { get; }

        public HostController Host { get; set; }

        public ShiftedClock Clock { get; } = new();

        public HostController CreateHost() => new(
            () => HostIdentity.LoadOrCreate(Paths.HostKeyFile, PrivateFile.Write),
            new SyncStore(Database),
            new DeviceRegistry(Database),
            () => Config.Current.DeviceName,
            DartsDatabase.LatestVersion,
            Clock);

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Database.Dispose();
            Directory.Delete(Paths.DataFolder, true);
        }
    }

    private sealed class ShiftedClock : TimeProvider
    {
        public TimeSpan Offset { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Offset;
    }
}
