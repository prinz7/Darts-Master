using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Statistics;
using DartsMaster.Domain.Play;

namespace DartsMaster.Storage.Tests;

/// <summary>An app instance with its own file in a temporary folder.</summary>
internal sealed class TestDatabase : IDisposable
{
    public static readonly X01Config OneLeg = new() { Sets = new(GoalType.FirstTo, 1), Legs = new(GoalType.FirstTo, 1) };

    public static readonly string[] Leg9 = ["T20", "T20", "T20", "T20", "T20", "T20", "T20", "T19", "D12"];

    public TestDatabase(string device = "geraet-a")
    {
        Folder = Directory.CreateTempSubdirectory("darts-test-").FullName;
        Device = new DeviceIdentity(device, device, "test");
        Database = DartsDatabase.Open(File, Device, Clock);
        Wire();
    }

    public string Folder { get; }

    public string File => Path.Combine(Folder, "darts.db");

    public DeviceIdentity Device { get; }

    public TestClock Clock { get; } = new();

    public DartsDatabase Database { get; private set; }

    public ProfileStore Profiles { get; private set; } = null!;

    public GameRepository Games { get; private set; } = null!;

    public MatchService Matches { get; private set; } = null!;

    public BoardService Board { get; private set; } = null!;

    public MentalService Mental { get; private set; } = null!;

    public StatisticsService Statistics { get; private set; } = null!;

    public SyncStore Sync { get; private set; } = null!;

    public void Reopen()
    {
        Database.Dispose();
        Database = DartsDatabase.Open(File, Device, Clock);
        Wire();
    }

    public async Task<MatchView> PlayAsync(X01Config config, IReadOnlyList<NewPlayer> players, params string[] darts)
    {
        var view = await Matches.CreateAsync(config, players);
        foreach (var dart in darts)
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
            view = await Matches.ThrowAsync(view.SessionId, view.DartIndex, dart);
        }

        return view;
    }

    /// <summary>Plays one leg alone to the end.</summary>
    public async Task<Guid> SoloAsync(Guid profile)
    {
        var view = await PlayAsync(OneLeg, [new(profile, null)], Leg9);
        await Matches.CompleteAsync(view.SessionId);
        return view.SessionId;
    }

    public Task<long> CountAsync(string sql) => Database.RunAsync(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    });

    public void Dispose()
    {
        Database.Dispose();
        Directory.Delete(Folder, true);
    }

    private void Wire()
    {
        var notifier = new SessionNotifier();
        Profiles = new ProfileStore(Database);
        Games = new GameRepository(Database);
        Matches = new MatchService(Games, Clock, notifier, new Random(1));
        Board = new BoardService(Games, Clock, notifier, new Random(1));
        Mental = new MentalService(Games, notifier, new Random(1));
        Statistics = new StatisticsService(Games, Clock, notifier);
        Sync = new SyncStore(Database);
    }
}

internal sealed class TestClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    public void Advance(TimeSpan time) => _now += time;

    public override DateTimeOffset GetUtcNow() => _now;
}
