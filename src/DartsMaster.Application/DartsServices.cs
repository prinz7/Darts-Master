using DartsMaster.Application.Games;
using DartsMaster.Application.Net;
using DartsMaster.Application.Statistics;

namespace DartsMaster.Application;

/// <summary>Everything the user interface needs. The startup program decides which implementation is behind it.</summary>
public sealed record DartsServices(
    IProfileService Profiles,
    ISettingsService Settings,
    IMaintenanceService Maintenance,
    IMatchService Matches,
    IBoardService Board,
    IMentalService Mental,
    IStatisticsService Statistics,
    IHostControl Host,
    ISyncControl Sync,
    IClientControl Client,
    IClientConfigStore Config);
