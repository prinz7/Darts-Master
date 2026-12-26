namespace DartsMaster.Application;

public enum AppError
{
    NotFound,
    Conflict,
    DatabaseInUse,
    DatabaseTooNew,
    NotADatabase,
    HostUnreachable,
    HostIdentityChanged,
    PairingCodeInvalid,
    PairingRejected,
    DeviceUnknown,
    ClientOutdated,
    HostOutdated,
    NotADartsMasterHost,
    PortInUse,
    ClockSkew,
    CameraUnavailable,
}

/// <summary>Expected error for which the user interface has a readable message.</summary>
public sealed class AppException(AppError error, string? detail = null, Exception? inner = null)
    : Exception($"{error}{(detail is null ? "" : $": {detail}")}", inner)
{
    public AppError Error { get; } = error;

    /// <summary>Extra detail for the message, such as the versions of both sides.</summary>
    public string? Detail { get; } = detail;
}
