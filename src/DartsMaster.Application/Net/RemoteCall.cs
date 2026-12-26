using DartsMaster.Application.Games;
using DartsMaster.Application.Statistics;

namespace DartsMaster.Application.Net;

/// <summary>
/// Everything a host offers to paired devices in client mode. Access to the profiles
/// depends on the device, because each one remembers its own last profile.
/// </summary>
public sealed record SharedServices(
    IMatchService Matches,
    IBoardService Board,
    IMentalService Mental,
    IStatisticsService Statistics,
    ISettingsService Settings,
    Func<string, IProfileService> Profiles)
{
    public object For(Type service, string deviceId) =>
        service == typeof(IMatchService) ? Matches
        : service == typeof(IBoardService) ? Board
        : service == typeof(IMentalService) ? Mental
        : service == typeof(IStatisticsService) ? Statistics
        : service == typeof(IProfileService) ? Profiles(deviceId)
        : service == typeof(ISettingsService) ? Settings
        : throw new ArgumentException("Not shared.", nameof(service));
}

/// <summary>
/// Calls of the application interfaces over the network: POST {Prefix}/{service}/{method} with
/// the arguments as a JSON array. Only the methods of the interfaces listed here can be called.
/// </summary>
public static class RemoteCall
{
    /// <summary>First protocol version with client mode.</summary>
    public const int MinProtocol = 2;

    public const string Prefix = "/api/v2/call";

    /// <summary>Address of the SignalR hub that announces changes.</summary>
    public const string LivePath = "/api/v2/live";

    /// <summary>Message with a <see cref="MatchUpdate"/>.</summary>
    public const string MatchChanged = "matchChanged";

    /// <summary>Message without content: the stored sessions have changed. Older clients ignore it.</summary>
    public const string SessionsChanged = "sessionsChanged";

    public static IReadOnlyDictionary<string, Type> Services { get; } = new[]
    {
        typeof(IMatchService),
        typeof(IBoardService),
        typeof(IMentalService),
        typeof(IStatisticsService),
        typeof(IProfileService),
        typeof(ISettingsService),
    }.ToDictionary(t => t.Name);
}

/// <summary>Expected error of a call, with the same meaning as if it had happened on the device itself.</summary>
public sealed record RemoteError(AppError? Error, Domain.GameRule? Rule, string? Detail);
