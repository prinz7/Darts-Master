using DartsMaster.Application;
using DartsMaster.Application.Net;
using DartsMaster.Application.Sync;

namespace DartsMaster.RemoteClient;

/// <summary>Opens a second database file as a readable side of a sync.</summary>
public delegate Task<SyncResult> FileImporter(string path, CancellationToken cancellation);

/// <summary>Pairs this device with a host and syncs the data.</summary>
public sealed class SyncController(
    IClientConfigStore config, ISyncStore local, FileImporter importFile, string platform, int schemaVersion, TimeProvider clock) : ISyncControl
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public event Action? Changed;

    public RemoteHost? Host => config.Current.Remote;

    public SyncState State { get; private set; }

    public AppException? LastError { get; private set; }

    public async Task PairAsync(string address, int port, string code, CancellationToken cancellation = default)
    {
        if (!PairingCode.TryParse(code, out var pairing))
        {
            throw new AppException(AppError.PairingCodeInvalid);
        }

        // The fingerprint is checked while connecting. The secret is only sent to the real host.
        using var connection = new HostConnection(address.Trim(), port, pairing.Matches, AppError.PairingCodeInvalid);
        await connection.HandshakeAsync(OwnHandshake(), cancellation);
        var response = await connection.PairAsync(
            new PairRequest(pairing.Secret, config.Current.DeviceId, config.Current.DeviceName, platform), cancellation);
        var fingerprint = Convert.ToHexStringLower(connection.HostFingerprint!);
        config.Update(c => c with { Remote = new RemoteHost(address.Trim(), port, response.HostName, fingerprint, response.Token) });
        LastError = null;
        Changed?.Invoke();
    }

    public void Unpair()
    {
        config.Update(c => c with { Remote = null });
        LastError = null;
        State = SyncState.Idle;
        Changed?.Invoke();
    }

    public Task<SyncResult> SyncAsync(bool ignoreClockSkew = false, CancellationToken cancellation = default) => RunAsync(
        async () =>
        {
            var remote = Host ?? throw new InvalidOperationException("No host paired.");
            using var connection = HostConnection.ToPaired(remote);
            var host = await connection.HandshakeAsync(OwnHandshake(), cancellation);
            var skew = TimeSpan.FromMilliseconds(Math.Abs(clock.UnixNow() - host.Time));
            if (skew > Protocol.MaxClockSkew && !ignoreClockSkew)
            {
                throw new AppException(AppError.ClockSkew, $"{skew.TotalMinutes:0} min");
            }

            var result = await SyncRunner.RunAsync(local, connection, cancellation: cancellation);
            await connection.MarkDoneAsync(cancellation);
            config.Update(c => c.Remote is null ? c : c with { Remote = c.Remote with { LastSyncAt = clock.GetUtcNow() } });
            return result;
        },
        cancellation);

    public Task<SyncResult> ImportFileAsync(string path, CancellationToken cancellation = default) =>
        RunAsync(() => importFile(path, cancellation), cancellation);

    /// <summary>Background sync. An unreachable host is normal on the go and not an error for the user.</summary>
    public async Task TryAutoSyncAsync()
    {
        if (Host is null || State == SyncState.Running)
        {
            return;
        }

        try
        {
            await SyncAsync();
        }
        catch (AppException)
        {
            // Stored in LastError and shown in the settings.
        }
    }

    private async Task<SyncResult> RunAsync(Func<Task<SyncResult>> action, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            State = SyncState.Running;
            Changed?.Invoke();
            var result = await action();
            LastError = null;
            State = SyncState.Idle;
            return result;
        }
        catch (Exception e)
        {
            LastError = e as AppException;
            State = SyncState.Failed;
            throw;
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke();
        }
    }

    internal HandshakeInfo OwnHandshake() => new()
    {
        Product = HandshakeInfo.ProductName,
        AppVersion = Protocol.AppVersion,
        ProtocolMin = Protocol.Min,
        ProtocolMax = Protocol.Max,
        SchemaVersion = schemaVersion,
        Time = clock.UnixNow(),
    };
}
