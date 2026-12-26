using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Net;
using DartsMaster.Application.Statistics;

namespace DartsMaster.Storage;

/// <summary>The application services on top of a database, for this device and for devices in client mode.</summary>
public sealed class LocalServices
{
    public LocalServices(DartsDatabase database, TimeProvider clock, SessionNotifier notifier)
    {
        var games = new GameRepository(database);
        Shared = new SharedServices(
            new MatchService(games, clock, notifier, Random.Shared),
            new BoardService(games, clock, notifier, Random.Shared),
            new MentalService(games, notifier, Random.Shared),
            new StatisticsService(games, clock, notifier),
            new SettingsStore(database),
            device => new ProfileStore(database, device));
    }

    public SharedServices Shared { get; }
}
