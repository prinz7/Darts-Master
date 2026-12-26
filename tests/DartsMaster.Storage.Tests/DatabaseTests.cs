using DartsMaster.Application;
using DartsMaster.Domain;
using Microsoft.Data.Sqlite;

namespace DartsMaster.Storage.Tests;

public class DatabaseTests
{
    [Fact]
    public async Task New_file_is_marked_and_versioned()
    {
        using var db = new TestDatabase();
        Assert.Equal(DartsDatabase.ApplicationId, await db.CountAsync("PRAGMA application_id"));
        Assert.Equal(DartsDatabase.LatestVersion, await db.CountAsync("PRAGMA user_version"));
        Assert.Equal(DartsDatabase.LatestVersion, await db.CountAsync("SELECT count(*) FROM schema_migration"));
        Assert.False(File.Exists(db.File + "-wal"));
    }

    [Fact]
    public void Second_instance_is_refused()
    {
        using var db = new TestDatabase();
        var error = Assert.Throws<AppException>(() => DartsDatabase.Open(db.File, db.Device));
        Assert.Equal(AppError.DatabaseInUse, error.Error);
    }

    [Fact]
    public void Newer_and_foreign_files_are_refused_and_unchanged()
    {
        using var db = new TestDatabase();
        db.Database.Dispose();
        Execute(db.File, "PRAGMA user_version = 999");
        Assert.Equal(AppError.DatabaseTooNew, Assert.Throws<AppException>(() => DartsDatabase.Open(db.File, db.Device)).Error);

        var foreign = Path.Combine(db.Folder, "fremd.db");
        Execute(foreign, "CREATE TABLE x (y)");
        Assert.Equal(AppError.NotADatabase, Assert.Throws<AppException>(() => DartsDatabase.Open(foreign, db.Device)).Error);

        var text = Path.Combine(db.Folder, "text.db");
        File.WriteAllText(text, new string('x', 5000));
        Assert.Equal(AppError.NotADatabase, Assert.Throws<AppException>(() => DartsDatabase.Open(text, db.Device)).Error);
        Assert.Equal(5000, new FileInfo(text).Length);
        if (OperatingSystem.IsLinux())
        {
            // An open handle would lock the refused file on Windows.
            Assert.DoesNotContain(new DirectoryInfo("/proc/self/fd").GetFiles(), f => f.LinkTarget == text);
        }

        Execute(db.File, "PRAGMA user_version = 1");
        db.Reopen();
    }

    [Fact]
    public async Task Profiles_survive_restart_and_may_share_a_name()
    {
        using var db = new TestDatabase();
        var first = await db.Profiles.CreateAsync(" Max ");
        var second = await db.Profiles.CreateAsync("Max");
        Assert.NotEqual(first.Id, second.Id);
        await db.Profiles.SetLastAsync(second.Id);
        await db.Profiles.RenameAsync(first.Id, "Moritz");
        db.Reopen();
        Assert.Equal(["Max", "Moritz"], (await db.Profiles.ListAsync()).Select(p => p.Name));
        Assert.Equal(second.Id, (await db.Profiles.GetLastAsync())!.Id);

        await db.Profiles.DeleteAsync(second.Id);
        Assert.Null(await db.Profiles.GetLastAsync());
        Assert.Single(await db.Profiles.ListInactiveAsync());
        await db.Profiles.RestoreAsync(second.Id);
        Assert.Equal(2, (await db.Profiles.ListAsync()).Count);
        await Assert.ThrowsAsync<GameRuleException>(() => db.Profiles.CreateAsync("  "));
    }

    [Fact]
    public async Task Settings_are_separated_by_scope()
    {
        using var db = new TestDatabase();
        var profile = await db.Profiles.CreateAsync("Max");
        var settings = new SettingsStore(db.Database);
        await settings.SetAsync(SettingScope.Device, "x", 1);
        await settings.SetAsync(SettingScope.Profile, "x", 2, profile.Id);
        await settings.SetAsync(SettingScope.Profile, "x", 3, profile.Id);
        Assert.Equal(1, await settings.GetAsync<int>(SettingScope.Device, "x"));
        Assert.Equal(3, await settings.GetAsync<int>(SettingScope.Profile, "x", profile.Id));
        Assert.Equal(0, await settings.GetAsync<int>(SettingScope.Global, "x"));
    }

    [Fact]
    public async Task Backup_is_a_complete_database()
    {
        using var db = new TestDatabase();
        await db.Profiles.CreateAsync("Max");
        var path = await db.Database.BackupAsync();
        using var copy = DartsDatabase.Open(path, db.Device);
        Assert.Single(await new ProfileStore(copy).ListAsync());
    }

    [Fact]
    public void Config_file_keeps_the_device_id_and_is_private()
    {
        var folder = Directory.CreateTempSubdirectory("darts-test-").FullName;
        try
        {
            var paths = AppPaths.Create(folder);
            var id = new ClientConfigStore(paths.ConfigFile).Current.DeviceId;
            Assert.Equal(id, new ClientConfigStore(paths.ConfigFile).Current.DeviceId);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(paths.ConfigFile));
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static void Execute(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
