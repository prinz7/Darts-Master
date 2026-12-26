using System.Reflection;

namespace DartsMaster.Application.Net;

/// <summary>
/// First message of every connection. Fields are only ever added, never changed or removed,
/// so that even very different versions still understand each other at this point.
/// </summary>
public sealed record HandshakeInfo
{
    public const string Path = "/api/handshake";

    public const string ProductName = "darts-master";

    public string Product { get; init; } = "";

    public string AppVersion { get; init; } = "";

    public int ProtocolMin { get; init; }

    public int ProtocolMax { get; init; }

    public int SchemaVersion { get; init; }

    /// <summary>Current time of this side in Unix milliseconds.</summary>
    public long Time { get; init; }

    public string DeviceName { get; init; } = "";
}

/// <summary>Protocol versions supported by this app. Max increases with every incompatible change to the transfer format.</summary>
public static class Protocol
{
    public const int Min = 1;

    public const int Max = 1;

    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

    public static string AppVersion { get; } =
        (Assembly.GetEntryAssembly() ?? typeof(Protocol).Assembly).GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Highest common protocol version. Throws from the device's point of view if there is none.</summary>
    public static int Negotiate(HandshakeInfo device, HandshakeInfo host)
    {
        if (host.Product != HandshakeInfo.ProductName)
        {
            throw new AppException(AppError.NotADartsMasterHost);
        }

        var version = Math.Min(device.ProtocolMax, host.ProtocolMax);
        if (version >= Math.Max(device.ProtocolMin, host.ProtocolMin))
        {
            return version;
        }

        var versions = $"{device.AppVersion} / {host.AppVersion}";
        throw new AppException(device.ProtocolMax < host.ProtocolMin ? AppError.ClientOutdated : AppError.HostOutdated, versions);
    }
}
