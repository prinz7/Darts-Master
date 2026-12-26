using DartsMaster.Application;

namespace DartsMaster.Storage;

/// <summary>Folders of the app. Can be redirected to a single folder for tests and portable use.</summary>
public sealed record AppPaths(string DataFolder, string ConfigFolder)
{
    public string DefaultDatabase => Path.Combine(DataFolder, "darts.db");

    public string ConfigFile => Path.Combine(ConfigFolder, "client.json");

    public string HostKeyFile => Path.Combine(ConfigFolder, "host.key");

    public static AppPaths Create(string? folder) => folder is not null
        ? new AppPaths(Path.GetFullPath(folder), Path.GetFullPath(folder))
        : new AppPaths(Folder(Environment.SpecialFolder.LocalApplicationData), Folder(Environment.SpecialFolder.ApplicationData));

    private static string Folder(Environment.SpecialFolder folder) =>
        Path.Combine(Environment.GetFolderPath(folder, Environment.SpecialFolderOption.Create), "DartsMaster");
}

/// <summary>Reads and writes client.json. The file contains an access token and is readable only by the user.</summary>
public sealed class ClientConfigStore : IClientConfigStore
{
    private readonly string _path;
    private readonly Lock _lock = new();

    /// <param name="path">Path of client.json.</param>
    /// <param name="deviceName">Name for a new device, the computer name by default.</param>
    public ClientConfigStore(string path, string? deviceName = null)
    {
        _path = path;
        var config = File.Exists(path) ? Json.Read<ClientConfig>(File.ReadAllText(path)) : new ClientConfig();
        Current = config with
        {
            DeviceId = config.DeviceId.Length > 0 ? config.DeviceId : Guid.CreateVersion7().ToString(),
            DeviceName = config.DeviceName.Length > 0 ? config.DeviceName : deviceName ?? Environment.MachineName,
        };
        if (Current != config)
        {
            Save();
        }
    }

    public ClientConfig Current { get; private set; }

    public DeviceIdentity Device => new(Current.DeviceId, Current.DeviceName, DeviceIdentity.CurrentPlatform);

    public void Update(Func<ClientConfig, ClientConfig> change)
    {
        lock (_lock)
        {
            Current = change(Current);
            Save();
        }
    }

    private void Save() => PrivateFile.Write(_path, Json.Write(Current));
}

public static class PrivateFile
{
    /// <summary>Replaces the file in one step. On Unix only the user may read it.</summary>
    public static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.Delete(temporary);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var writer = new StreamWriter(temporary, options))
        {
            writer.Write(content);
        }

        File.Move(temporary, path, true);
    }
}
