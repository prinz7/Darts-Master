using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Statistics;
using DartsMaster.Application.Sync;

namespace DartsMaster.Storage.Tests;

public class SyncTests
{
    private static async Task<double?> SessionsAsync(TestDatabase db, Guid profile) =>
        (await db.Statistics.GetOverviewAsync(profile, new StatisticsFilter())).Metrics.Single(m => m.Key == "Sessions").Value;

    [Fact]
    public async Task Both_sides_end_up_with_the_same_sessions()
    {
        using var pc = new TestDatabase("pc");
        using var phone = new TestDatabase("phone");
        var max = await pc.Profiles.CreateAsync("Max");
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        await pc.SoloAsync(max.Id);
        await phone.SoloAsync(max.Id);
        var open = await phone.PlayAsync(TestDatabase.OneLeg, [new(max.Id, null)], "T20");

        var result = await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        Assert.Equal((1, 1), (result.Received, result.Sent));
        Assert.Equal(new SyncResult(0, 0), await SyncRunner.RunAsync(phone.Sync, pc.Sync));
        Assert.Equal((2.0, 2.0), (await SessionsAsync(pc, max.Id), await SessionsAsync(phone, max.Id)));
        Assert.Equal(18, await pc.CountAsync("SELECT count(*) FROM dart"));

        // The match in progress stays on the phone and is only transferred once it has ended.
        await phone.Matches.AbortAsync(open.SessionId);
        Assert.Equal(1, (await SyncRunner.RunAsync(phone.Sync, pc.Sync)).Sent);
    }

    [Fact]
    public async Task Interrupted_sync_continues()
    {
        using var pc = new TestDatabase("pc");
        using var phone = new TestDatabase("phone");
        var max = await phone.Profiles.CreateAsync("Max");
        for (var i = 0; i < 60; i++)
        {
            var view = await phone.PlayAsync(TestDatabase.OneLeg, [new(max.Id, null)], "S1");
            await phone.Matches.AbortAsync(view.SessionId);
        }

        // Import 1: profiles, import 2: first package, then the connection drops.
        await Assert.ThrowsAsync<IOException>(() => SyncRunner.RunAsync(phone.Sync, new BrokenStore(pc.Sync, 2)));
        Assert.Equal(50, await pc.CountAsync("SELECT count(*) FROM session"));
        Assert.Equal(10, (await SyncRunner.RunAsync(phone.Sync, pc.Sync)).Sent);
    }

    [Fact]
    public async Task Deleted_session_disappears_everywhere_and_does_not_return()
    {
        using var pc = new TestDatabase("pc");
        using var phone = new TestDatabase("phone");
        var max = await pc.Profiles.CreateAsync("Max");
        var test = await pc.SoloAsync(max.Id);
        await pc.SoloAsync(max.Id);
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);

        await phone.Statistics.DeleteSessionAsync(test);
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        Assert.Equal((1.0, 1.0), (await SessionsAsync(pc, max.Id), await SessionsAsync(phone, max.Id)));
        Assert.Equal(new SyncResult(0, 0), await SyncRunner.RunAsync(pc.Sync, phone.Sync));
    }

    [Fact]
    public async Task Later_rename_wins_on_both_sides()
    {
        using var pc = new TestDatabase("pc");
        using var phone = new TestDatabase("phone");
        var max = await pc.Profiles.CreateAsync("Max");
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        pc.Clock.Advance(TimeSpan.FromMinutes(1));
        phone.Clock.Advance(TimeSpan.FromMinutes(2));
        await phone.Profiles.RenameAsync(max.Id, "Später");
        await pc.Profiles.RenameAsync(max.Id, "Früher");
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        Assert.Equal("Später", (await pc.Profiles.ListAsync())[0].Name);
        Assert.Equal("Später", (await phone.Profiles.ListAsync())[0].Name);
    }

    [Fact]
    public async Task Merged_profile_collects_late_sessions()
    {
        using var pc = new TestDatabase("pc");
        using var phone = new TestDatabase("phone");
        var main = await pc.Profiles.CreateAsync("Max");
        var travel = await phone.Profiles.CreateAsync("Max");
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        await phone.SoloAsync(travel.Id);
        await pc.Profiles.MergeAsync(travel.Id, main.Id);
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        Assert.Equal(1.0, await SessionsAsync(pc, main.Id));
        Assert.Equal(main.Id, Assert.Single(await phone.Profiles.ListAsync()).Id);

        await pc.Profiles.RestoreAsync(travel.Id);
        Assert.Equal(0.0, await SessionsAsync(pc, main.Id));
    }

    [Fact]
    public async Task Opposite_merges_are_resolved_the_same_way()
    {
        using var pc = new TestDatabase("pc");
        using var phone = new TestDatabase("phone");
        var a = await pc.Profiles.CreateAsync("A");
        var b = await pc.Profiles.CreateAsync("B");
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        await pc.Profiles.MergeAsync(a.Id, b.Id);
        await phone.Profiles.MergeAsync(b.Id, a.Id);
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        var survivor = Assert.Single(await pc.Profiles.ListAsync()).Id;
        Assert.Equal(survivor, Assert.Single(await phone.Profiles.ListAsync()).Id);
        Assert.Equal(new[] { a.Id, b.Id }.Min(g => g.ToString()), survivor.ToString());
        Assert.Equal(new SyncResult(0, 0), await SyncRunner.RunAsync(phone.Sync, pc.Sync));
    }

    [Fact]
    public async Task Purged_data_stays_deleted_and_late_sessions_are_anonymised()
    {
        using var pc = new TestDatabase("pc");
        using var phone = new TestDatabase("phone");
        var max = await pc.Profiles.CreateAsync("Max");
        var eva = await pc.Profiles.CreateAsync("Eva");
        await pc.SoloAsync(max.Id);
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);

        await pc.Profiles.PurgeAsync(max.Id);
        await phone.SoloAsync(max.Id);
        var shared = await phone.PlayAsync(
            TestDatabase.OneLeg with { StartScore = 40 }, [new(max.Id, null), new(eva.Id, null)], "0", "0", "0", "D20");
        await phone.Matches.CompleteAsync(shared.SessionId);

        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        foreach (var db in new[] { pc, phone })
        {
            Assert.Equal(eva.Id, Assert.Single(await db.Profiles.ListAsync()).Id);
            Assert.Equal(1, await db.CountAsync("SELECT count(*) FROM session"));
            Assert.Equal(1, await db.CountAsync("SELECT count(*) FROM dart"));
            Assert.Equal(0, await db.CountAsync("SELECT count(*) FROM pragma_foreign_key_check"));
        }

        Assert.Equal(new SyncResult(0, 0), await SyncRunner.RunAsync(phone.Sync, pc.Sync));
    }

    [Fact]
    public async Task Late_session_of_a_purged_profile_is_anonymised_on_import()
    {
        using var pc = new TestDatabase("pc");
        using var phone = new TestDatabase("phone");
        var max = await pc.Profiles.CreateAsync("Max");
        var eva = await pc.Profiles.CreateAsync("Eva");
        await SyncRunner.RunAsync(phone.Sync, pc.Sync);
        var shared = await phone.PlayAsync(
            TestDatabase.OneLeg with { StartScore = 40 }, [new(max.Id, null), new(eva.Id, null)], "0", "0", "0", "D20");
        await phone.Matches.CompleteAsync(shared.SessionId);
        var solo = await phone.SoloAsync(max.Id);
        await pc.Profiles.PurgeAsync(max.Id);
        await pc.Sync.ImportAsync(await phone.Sync.ExportAsync(new([], [], [shared.SessionId.ToString(), solo.ToString()])));
        Assert.Equal(1, await pc.CountAsync("SELECT count(*) FROM session"));
        Assert.Equal(1, await pc.CountAsync("SELECT count(*) FROM dart"));
        Assert.Equal(1, await pc.CountAsync("SELECT count(*) FROM participant WHERE kind = 'guest'"));
        Assert.Single(await pc.Profiles.ListAsync());
    }

    [Fact]
    public async Task Host_distributes_between_two_devices()
    {
        using var host = new TestDatabase("host");
        using var a = new TestDatabase("a");
        using var b = new TestDatabase("b");
        var max = await a.Profiles.CreateAsync("Max");
        await new SettingsStore(a.Database).SetAsync(SettingScope.Profile, "x", 5, max.Id);
        await a.SoloAsync(max.Id);
        await SyncRunner.RunAsync(a.Sync, host.Sync);
        await SyncRunner.RunAsync(b.Sync, host.Sync);
        Assert.Equal(1.0, await SessionsAsync(b, max.Id));
        Assert.Equal(5, await new SettingsStore(b.Database).GetAsync<int>(SettingScope.Profile, "x", max.Id));
    }

    [Fact]
    public async Task Second_file_is_read_without_changing_it()
    {
        using var pc = new TestDatabase("pc");
        using var phone = new TestDatabase("phone");
        var max = await phone.Profiles.CreateAsync("Max");
        await phone.SoloAsync(max.Id);
        phone.Database.Dispose();
        var before = await File.ReadAllBytesAsync(phone.File);
        using (var copy = DartsDatabase.OpenCopy(phone.File, Path.Combine(pc.Folder, "kopie.db"), pc.Device))
        {
            await SyncRunner.RunAsync(pc.Sync, new SyncStore(copy), pullOnly: true);
        }

        Assert.Equal(1.0, await SessionsAsync(pc, max.Id));
        Assert.Equal(before, await File.ReadAllBytesAsync(phone.File));
        phone.Reopen();
    }

    private sealed class BrokenStore(ISyncStore inner, int allowedImports) : ISyncStore
    {
        private int _imports;

        public Task<SyncManifest> GetManifestAsync(CancellationToken cancellation) => inner.GetManifestAsync(cancellation);

        public Task<SyncBundle> ExportAsync(SyncRequest request, CancellationToken cancellation) => inner.ExportAsync(request, cancellation);

        public Task<int> ImportAsync(SyncBundle bundle, CancellationToken cancellation) =>
            _imports++ < allowedImports ? inner.ImportAsync(bundle, cancellation) : throw new IOException("Connection lost");
    }
}
