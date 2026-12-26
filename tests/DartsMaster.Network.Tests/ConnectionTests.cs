using System.Net;
using System.Net.Http.Json;
using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Net;
using DartsMaster.Application.Statistics;
using DartsMaster.Application.Sync;
using DartsMaster.Domain;
using DartsMaster.Domain.Board;
using DartsMaster.Domain.Mental;
using DartsMaster.Domain.Play;
using DartsMaster.Domain.Statistics;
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
        using var http = Trusting();
        foreach (var path in new[] { "/", "/api/v1/sync/manifest", "/api/v1/sync/export", "/api/v2/sync/manifest", RemoteCall.LivePath, $"{RemoteCall.Prefix}/IProfileService/ListAsync" })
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

    /// <summary>The same steps give the same results on the device itself and through the network (D-08).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Services_behave_the_same_locally_and_remotely(bool remote)
    {
        var services = _host.CreateServices();
        if (remote)
        {
            await PairAsync();
            services = await _phone.Client.ConnectAsync(_phone.CreateServices());
        }

        var max = await services.Profiles.CreateAsync("Max");
        await services.Profiles.SetLastAsync(max.Id);
        Assert.Equal(max, await services.Profiles.GetLastAsync());
        Assert.Equal(GameRule.NameLength, (await Assert.ThrowsAsync<GameRuleException>(() => services.Profiles.CreateAsync(" "))).Rule);
        Assert.Equal(AppError.NotFound, await ErrorAsync(() => services.Profiles.RenameAsync(Guid.NewGuid(), "x")));

        await services.Settings.SetAsync(SettingScope.Profile, "x", new BotLevel(70, 40), max.Id);
        Assert.Equal(new BotLevel(70, 40), await services.Settings.GetAsync<BotLevel>(SettingScope.Profile, "x", max.Id));
        Assert.Null(await services.Settings.GetAsync<BotLevel>(SettingScope.Profile, "y", max.Id));

        var config = new X01Config { StartScore = 40, Sets = new(GoalType.FirstTo, 1), Legs = new(GoalType.FirstTo, 1) };
        var match = await services.Matches.CreateAsync(config, [new(max.Id, null), new(null, null, new BotLevel(60, 50)), new(null, "Tom")]);
        Assert.Equal(["Max", "", "Tom"], Assert.Single(await services.Matches.ListActiveAsync(max.Id)).Names.Select(n => n.Name));
        Assert.Equal(AppError.Conflict, await ErrorAsync(() => services.Matches.ThrowAsync(match.SessionId, 5, "D20")));
        foreach (var dart in new[] { "0", "0", "0" })
        {
            match = await services.Matches.ThrowAsync(match.SessionId, match.DartIndex, dart);
        }

        Assert.True(match.IsBotTurn);
        match = await services.Matches.ThrowBotAsync(match.SessionId, match.DartIndex);
        match = await services.Matches.UndoAsync(match.SessionId, match.DartIndex);
        Assert.Equal((2, new BotLevel(60, 50)), (match.DartIndex, match.Players[1].Bot));
        match = await services.Matches.ThrowAsync(match.SessionId, 2, "D20");
        Assert.Equal(1, match.WinnerSeat);
        await services.Matches.CompleteAsync(match.SessionId);
        Assert.Equal(AppError.NotFound, await ErrorAsync(() => services.Matches.GetAsync(match.SessionId)));

        var board = await services.Board.StartAsync(max.Id, ModeKeys.BoardCheckout, new BoardConfig(), new CheckoutRange(2, 40, 60));
        board = await services.Board.ThrowAsync(board.SessionId, 0, "S1");
        Assert.Equal(1, (await services.Board.GetAsync(board.SessionId)).DartIndex);
        Assert.Single(await services.Board.ListActiveAsync(max.Id));
        await services.Board.AbortAsync(board.SessionId);

        var task = await services.Mental.StartAsync(max.Id, ModeKeys.MentalCheckout, new MentalConfig { Tasks = 2 });
        var route = Checkout.Recommend(task.Checkout!.Score, task.Checkout.MaxDarts, task.Checkout.Out)!;
        var step = await services.Mental.AnswerAsync(
            task.SessionId, 1, new MentalAnswer(Checkout: new CheckoutAnswer([.. route.Select(d => d.ToString())])), TimeSpan.FromSeconds(3));
        Assert.True(step.IsCorrect);
        Assert.Equal(1, (await services.Mental.SkipAsync(task.SessionId, 2, TimeSpan.FromSeconds(1))).Summary!.Solved);

        var report = await services.Statistics.GetPlayAsync(max.Id, new StatisticsFilter(30));
        Assert.Equal(new Ratio(1, 3), report.Metrics.Single(m => m.Key == "CheckoutRate").Ratio);
        Assert.Single(report.Trends[0].Points);
        Assert.Equal("40", report.Tables[0].Rows[0][0].Text);
        var history = await services.Statistics.GetHistoryAsync(max.Id, new StatisticsFilter());
        Assert.Equal([ModeKeys.MentalCheckout, ModeKeys.BoardCheckout, ModeKeys.X01], history.Select(h => h.ModeKey));
        await services.Statistics.DeleteSessionAsync(history[0].SessionId);
        Assert.Equal(2, (await services.Statistics.GetHistoryAsync(max.Id, new StatisticsFilter())).Count);
    }

    [Fact]
    public async Task Changes_arrive_live_until_the_device_is_removed()
    {
        await PairAsync();
        var eva = await _phone.Profiles.CreateAsync("Eva");
        var remote = await _phone.Client.ConnectAsync(_phone.CreateServices());
        Assert.True(_phone.Client.IsConnected);
        Assert.True(_phone.Config.Current.WorkOnHost);

        // The own profile was synced beforehand. The last profile and the theme remain separate for each device.
        await _host.Profiles.CreateAsync("Max");
        await remote.Profiles.SetLastAsync(eva.Id);
        Assert.Null(await _host.Profiles.GetLastAsync());
        await remote.Settings.SetAsync(SettingScope.Device, "x", 1);
        Assert.Equal(0, await _host.Services.Shared.Settings.GetAsync<int>(SettingScope.Device, "x"));

        var received = new System.Collections.Concurrent.ConcurrentQueue<MatchUpdate>();
        remote.Matches.Changed += received.Enqueue;
        var match = await _host.Services.Shared.Matches.CreateAsync(new X01Config(), [new(eva.Id, null)]);
        match = await _host.Services.Shared.Matches.ThrowAsync(match.SessionId, 0, "T20");
        await UntilAsync(() => received.Count == 2);
        Assert.Equal((match.Revision, "T20"), (received.Last().Match!.Revision, received.Last().Match!.CurrentDarts[0]));

        // Restarting the host interrupts the connection only for a moment.
        var port = _host.Host.Port;
        await _host.Host.StopAsync();
        await UntilAsync(() => !_phone.Client.IsConnected);
        Assert.Equal(AppError.HostUnreachable, await ErrorAsync(() => remote.Matches.GetAsync(match.SessionId)));
        await _host.Host.StartAsync(port);
        await UntilAsync(() => _phone.Client.IsConnected);
        Assert.Equal(1, (await remote.Matches.GetAsync(match.SessionId)).DartIndex);

        await _host.Host.RemoveDeviceAsync(_phone.Config.Current.DeviceId);
        await UntilAsync(() => !_phone.Client.IsConnected);
        Assert.Equal(AppError.DeviceUnknown, await ErrorAsync(() => remote.Matches.GetAsync(match.SessionId)));
        await _phone.Client.DisconnectAsync();
        Assert.False(_phone.Config.Current.WorkOnHost);
        Assert.Equal(AppError.DeviceUnknown, await ErrorAsync(() => _phone.Client.ConnectAsync(_phone.CreateServices())));
        Assert.False(_phone.Client.IsActive);
    }

    [Fact]
    public async Task Changed_history_is_announced_to_the_host_and_its_clients()
    {
        await PairAsync();
        var eva = await _phone.Profiles.CreateAsync("Eva");
        var remote = await _phone.Client.ConnectAsync(_phone.CreateServices());
        var shared = _host.Services.Shared;
        var (host, client) = (0, 0);
        shared.Statistics.Changed += () => Interlocked.Increment(ref host);
        Action onClient = () => Interlocked.Increment(ref client);
        remote.Statistics.Changed += onClient;

        // Ended on the host, deleted on the client.
        var match = await shared.Matches.CreateAsync(new X01Config(), [new(eva.Id, null)]);
        await shared.Matches.ThrowAsync(match.SessionId, 0, "T20");
        await shared.Matches.AbortAsync(match.SessionId);
        await UntilAsync(() => host == 1 && client == 1);
        await remote.Statistics.DeleteSessionAsync(match.SessionId);
        await UntilAsync(() => host == 2 && client == 2);

        // Received by a sync. A sync without news is not announced.
        var own = _phone.Services.Shared.Matches;
        match = await own.CreateAsync(new X01Config(), [new(eva.Id, null)]);
        await own.ThrowAsync(match.SessionId, 0, "T20");
        await own.AbortAsync(match.SessionId);
        await _phone.Sync.SyncAsync();
        await UntilAsync(() => host == 3 && client == 3);
        await _phone.Sync.SyncAsync();

        // After an interruption, something may have been missed.
        var port = _host.Host.Port;
        await _host.Host.StopAsync();
        await UntilAsync(() => !_phone.Client.IsConnected);
        await _host.Host.StartAsync(port);
        await UntilAsync(() => client == 4);
        Assert.Equal(3, host);

        remote.Statistics.Changed -= onClient;
        await remote.Statistics.DeleteSessionAsync(match.SessionId);
        await UntilAsync(() => host == 4);
        await Task.Delay(200);
        Assert.Equal(4, client);
    }

    [Fact]
    public async Task Only_shared_methods_can_be_called()
    {
        await PairAsync();
        using var http = Trusting();
        http.DefaultRequestHeaders.Authorization = new("Bearer", _phone.Config.Current.Remote!.Token);
        foreach (var (call, body) in new[]
        {
            ("IMaintenanceService/BackupAsync", "[]"), ("IHostControl/StopAsync", "[]"), ("IMatchService/add_Changed", "[null]"),
            ("IMatchService/GetType", "[]"), ("IProfileService/ListAsync", "[1]"), ("IProfileService/ListAsync", "{}"),
        })
        {
            using var response = await http.PostAsync($"{RemoteCall.Prefix}/{call}", new StringContent(body, null, "application/json"));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var invalid = await http.PostAsync($"{RemoteCall.Prefix}/IProfileService/DeleteAsync", new StringContent("[\"x\"]", null, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 1000 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "Timed out");
    }

    private HttpClient Trusting() =>
        new(new HttpClientHandler { ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator })
        {
            BaseAddress = new Uri($"https://127.0.0.1:{_host.Host.Port}"),
        };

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
        private readonly SessionNotifier _notifier = new();

        public Side(string name)
        {
            Paths = AppPaths.Create(Directory.CreateTempSubdirectory("darts-net-").FullName);
            Config = new ClientConfigStore(Paths.ConfigFile);
            Config.Update(c => c with { DeviceName = name });
            Database = DartsDatabase.Open(Paths.DefaultDatabase, Config.Device);
            Profiles = new ProfileStore(Database);
            Services = new LocalServices(Database, Clock, _notifier);
            Host = CreateHost();
            Sync = new SyncController(
                Config, new SyncStore(Database, _notifier), new FileSync(Database, Config.Device, _notifier).ImportAsync, "test", DartsDatabase.LatestVersion, Clock);
            Client = new ClientController(Config, Sync);
        }

        public AppPaths Paths { get; }

        public ClientConfigStore Config { get; }

        public DartsDatabase Database { get; }

        public ProfileStore Profiles { get; }

        public LocalServices Services { get; }

        public SyncController Sync { get; }

        public ClientController Client { get; }

        public HostController Host { get; set; }

        public ShiftedClock Clock { get; } = new();

        public DartsServices CreateServices() => new(
            Services.Shared.Profiles(Config.Device.Id),
            Services.Shared.Settings,
            new MaintenanceStore(Database),
            Services.Shared.Matches,
            Services.Shared.Board,
            Services.Shared.Mental,
            Services.Shared.Statistics,
            Host,
            Sync,
            Client,
            Config);

        public HostController CreateHost() => new(
            () => HostIdentity.LoadOrCreate(Paths.HostKeyFile, PrivateFile.Write),
            new SyncStore(Database, _notifier),
            Services.Shared,
            new DeviceRegistry(Database),
            () => Config.Current.DeviceName,
            DartsDatabase.LatestVersion,
            Clock);

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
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
