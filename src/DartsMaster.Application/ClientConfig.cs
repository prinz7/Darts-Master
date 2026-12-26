namespace DartsMaster.Application;

/// <summary>Paired host.</summary>
public sealed record RemoteHost(string Address, int Port, string Name, string Fingerprint, string Token)
{
    public DateTimeOffset? LastSyncAt { get; init; }
}

/// <summary>Contents of client.json: everything that must be known before the database is opened.</summary>
public sealed record ClientConfig
{
    public const int DefaultPort = 47180;

    public string DeviceId { get; init; } = "";

    public string DeviceName { get; init; } = "";

    /// <summary>Language code of the user interface; the language of the system is used if null.</summary>
    public string? Language { get; init; }

    /// <summary>Custom database path; the default path is used if null.</summary>
    public string? DatabasePath { get; init; }

    public bool HostEnabled { get; init; }

    public int HostPort { get; init; } = DefaultPort;

    public RemoteHost? Remote { get; init; }

    /// <summary>Client mode: work directly with the data of the paired host.</summary>
    public bool WorkOnHost { get; init; }
}

public interface IClientConfigStore
{
    ClientConfig Current { get; }

    void Update(Func<ClientConfig, ClientConfig> change);
}
