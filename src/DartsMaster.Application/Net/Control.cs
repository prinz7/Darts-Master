namespace DartsMaster.Application.Net;

public sealed record PairedDevice(string Id, string Name, string Platform, DateTimeOffset? LastSyncAt);

/// <summary>Information shown for "Add device".</summary>
/// <param name="Addresses">Addresses at which the host is probably reachable.</param>
/// <param name="Port">Port of the host.</param>
/// <param name="Code">Pairing code to type in.</param>
/// <param name="QrPng">The same content as a QR code.</param>
/// <param name="ExpiresAt">The code is worthless after this time.</param>
public sealed record PairingOffer(IReadOnlyList<string> Addresses, int Port, string Code, byte[] QrPng, DateTimeOffset ExpiresAt);

/// <summary>Paired devices in the host's database.</summary>
public interface IDeviceRegistry
{
    Task<IReadOnlyList<PairedDevice>> ListPairedAsync();

    Task AddPairedAsync(string id, string name, string platform, string tokenHash);

    /// <summary>Revokes a device's access.</summary>
    Task RevokeAsync(string id);

    /// <summary>Returns the device ID for the token, or null.</summary>
    Task<string?> FindByTokenAsync(string tokenHash);

    Task MarkSyncedAsync(string id);
}

/// <summary>Controls the server of this device.</summary>
public interface IHostControl
{
    /// <summary>False on devices that cannot act as a host.</summary>
    bool IsSupported => true;

    bool IsRunning { get; }

    event Action? Changed;

    Task StartAsync(int port);

    Task StopAsync();

    PairingOffer CreateOffer();

    Task<IReadOnlyList<PairedDevice>> ListDevicesAsync();

    Task RemoveDeviceAsync(string id);
}

public enum SyncState
{
    Idle,
    Running,
    Failed,
}

/// <summary>Controls client mode, in which this device works directly with the data of the paired host.</summary>
public interface IClientControl
{
    bool IsActive { get; }

    /// <summary>False while an interrupted connection is being restored.</summary>
    bool IsConnected { get; }

    /// <summary>Raised when the connection is lost or restored, from any thread.</summary>
    event Action? Changed;

    /// <summary>Syncs the own data, connects and returns services that work on the host.</summary>
    Task<DartsServices> ConnectAsync(DartsServices local, CancellationToken cancellation = default);

    /// <summary>Returns to the data of this device.</summary>
    Task DisconnectAsync();
}

/// <summary>Controls syncing this device with a host.</summary>
public interface ISyncControl
{
    RemoteHost? Host { get; }

    SyncState State { get; }

    /// <summary>Reason for the last failure.</summary>
    AppException? LastError { get; }

    event Action? Changed;

    /// <summary>Checks the host's identity and version and registers this device.</summary>
    Task PairAsync(string address, int port, string code, CancellationToken cancellation = default);

    /// <summary>Forgets the host.</summary>
    void Unpair();

    /// <summary>
    /// Syncs with the host. If the clocks differ too much, the sync fails with
    /// <see cref="AppError.ClockSkew"/> unless this is explicitly ignored.
    /// </summary>
    Task<Sync.SyncResult> SyncAsync(bool ignoreClockSkew = false, CancellationToken cancellation = default);

    /// <summary>Reads a second database file without modifying it.</summary>
    Task<Sync.SyncResult> ImportFileAsync(string path, CancellationToken cancellation = default);
}
