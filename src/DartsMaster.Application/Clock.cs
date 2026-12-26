namespace DartsMaster.Application;

public static class ClockExtensions
{
    public static long UnixNow(this TimeProvider clock) => clock.GetUtcNow().ToUnixTimeMilliseconds();
}

/// <summary>Signals that a session has been closed. Triggers the automatic sync.</summary>
public sealed class SessionNotifier
{
    public event Action? SessionClosed;

    public void Raise() => SessionClosed?.Invoke();
}
