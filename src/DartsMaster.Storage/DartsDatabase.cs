using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using DartsMaster.Application;
using Microsoft.Data.Sqlite;

namespace DartsMaster.Storage;

/// <summary>Identity of the device opening this file.</summary>
public sealed record DeviceIdentity(string Id, string Name, string Platform)
{
    public static string CurrentPlatform =>
        OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsAndroid() ? "android" : OperatingSystem.IsLinux() ? "linux" : "other";
}

/// <summary>
/// Open database file. Holds one connection and runs all access sequentially
/// and off the calling thread.
/// </summary>
public sealed class DartsDatabase : IDisposable
{
    public const long ApplicationId = 1146246227; // "DRTS"

    private readonly SqliteConnection _connection;
    private readonly FileStream? _lock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _isDisposed;

    private DartsDatabase(string path, SqliteConnection connection, FileStream? fileLock, DeviceIdentity device, TimeProvider clock)
    {
        Path = path;
        _connection = connection;
        _lock = fileLock;
        Device = device;
        Clock = clock;
    }

    public string Path { get; }

    public DeviceIdentity Device { get; }

    public TimeProvider Clock { get; }

    /// <summary>Latest schema version known to this app.</summary>
    public static int LatestVersion => Migrations[^1].Version;

    private static IReadOnlyList<(int Version, string Name, string Sql, string Checksum)> Migrations { get; } = LoadMigrations();

    /// <summary>Opens or creates the file and brings it up to date.</summary>
    public static DartsDatabase Open(string path, DeviceIdentity device, TimeProvider? clock = null)
    {
        path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        FileStream? fileLock = null;
        SqliteConnection? connection = null;
        try
        {
            fileLock = Lock(path);
            connection = Connect(path, SqliteOpenMode.ReadWriteCreate);
            var database = new DartsDatabase(path, connection, fileLock, device, clock ?? TimeProvider.System);
            database.Migrate();
            database.RegisterDevice();
            return database;
        }
        catch (SqliteException e) when (e.SqliteErrorCode == 26)
        {
            connection?.Dispose();
            fileLock?.Dispose();
            throw new AppException(AppError.NotADatabase, path, e);
        }
        catch
        {
            connection?.Dispose();
            fileLock?.Dispose();
            throw;
        }
    }

    /// <summary>Opens a migrated copy of a foreign file. The original remains unchanged.</summary>
    public static DartsDatabase OpenCopy(string sourcePath, string copyPath, DeviceIdentity device, TimeProvider? clock = null)
    {
        try
        {
            using var source = Connect(sourcePath, SqliteOpenMode.ReadOnly);
            if (source.ExecuteScalar<long>("PRAGMA application_id") != ApplicationId)
            {
                throw new AppException(AppError.NotADatabase, sourcePath);
            }

            using var copy = Connect(copyPath, SqliteOpenMode.ReadWriteCreate);
            source.BackupDatabase(copy);
        }
        catch (SqliteException e)
        {
            throw new AppException(AppError.NotADatabase, sourcePath, e);
        }

        return Open(copyPath, device, clock);
    }

    public long Now() => Clock.UnixNow();

    /// <summary>Runs a query or change in a transaction.</summary>
    public async Task<T> RunAsync<T>(Func<SqliteConnection, T> action, CancellationToken cancellation = default)
    {
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return await Task.Run(
                () =>
                {
                    using var transaction = _connection.BeginTransaction();
                    var result = action(_connection);
                    transaction.Commit();
                    return result;
                },
                CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task RunAsync(Action<SqliteConnection> action, CancellationToken cancellation = default) =>
        RunAsync(
            c =>
            {
                action(c);
                return true;
            },
            cancellation);

    /// <summary>Writes a complete copy to the "backups" folder next to the file.</summary>
    public async Task<string> BackupAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => WriteBackup("manual")).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _gate.Wait();
        _isDisposed = true;
        _connection.Dispose();
        _lock?.Dispose();
        _gate.Dispose();
    }

    private static FileStream Lock(string path)
    {
        try
        {
            return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException e)
        {
            throw new AppException(AppError.DatabaseInUse, path, e);
        }
    }

    private static SqliteConnection Connect(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            ForeignKeys = true,
        }.ToString());
        try
        {
            connection.Open();
            if (mode != SqliteOpenMode.ReadOnly)
            {
                connection.Execute("PRAGMA journal_mode = DELETE; PRAGMA synchronous = FULL; PRAGMA secure_delete = ON;");
            }

            return connection;
        }
        catch
        {
            // Otherwise the refused file stays open and Windows keeps it locked.
            connection.Dispose();
            throw;
        }
    }

    private static List<(int, string, string, string)> LoadMigrations()
    {
        var assembly = Assembly.GetExecutingAssembly();
        const string prefix = "Migrations/";
        return
        [
            .. assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(n =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(n)!, Encoding.UTF8);
                var sql = reader.ReadToEnd().ReplaceLineEndings("\n");
                var name = System.IO.Path.GetFileNameWithoutExtension(n[prefix.Length..]);
                return (int.Parse(name[..4], System.Globalization.CultureInfo.InvariantCulture), name, sql,
                    Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sql))));
            }),
        ];
    }

    private void Migrate()
    {
        var version = _connection.ExecuteScalar<long>("PRAGMA user_version");
        var isEmpty = _connection.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master") == 0;
        if (!isEmpty && _connection.ExecuteScalar<long>("PRAGMA application_id") != ApplicationId)
        {
            throw new AppException(AppError.NotADatabase, Path);
        }

        if (version > LatestVersion)
        {
            throw new AppException(AppError.DatabaseTooNew, Path);
        }

        var pending = Migrations.Where(m => m.Version > version).ToList();
        if (pending.Count > 0 && !isEmpty)
        {
            WriteBackup($"before-v{pending[^1].Version}");
        }

        foreach (var migration in pending)
        {
            using var transaction = _connection.BeginTransaction();
            _connection.Execute(migration.Sql);
            _connection.Execute(
                "INSERT INTO schema_migration (version, name, checksum, app_version, applied_at) VALUES (@Version, @Name, @Checksum, @App, @Now)",
                new { migration.Version, migration.Name, migration.Checksum, App = Application.Net.Protocol.AppVersion, Now = Now() });
            _connection.Execute($"PRAGMA user_version = {migration.Version}");
            transaction.Commit();
        }
    }

    private void RegisterDevice() => _connection.Execute(
        """
        INSERT INTO device (id, name, platform, created_at, last_seen_at) VALUES (@Id, @Name, @Platform, @Now, @Now)
        ON CONFLICT (id) DO UPDATE SET name = excluded.name, platform = excluded.platform, last_seen_at = excluded.last_seen_at
        """,
        new { Device.Id, Device.Name, Device.Platform, Now = Now() });

    private string WriteBackup(string label)
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, "backups");
        Directory.CreateDirectory(folder);
        var target = System.IO.Path.Combine(folder, $"darts-{Clock.GetLocalNow():yyyyMMdd-HHmmss-fff}-{label}.db");
        _connection.Execute("VACUUM INTO @target", new { target });
        return target;
    }
}
