namespace DartsMaster.Application;

public static class ClockExtensions
{
    public static long UnixNow(this TimeProvider clock) => clock.GetUtcNow().ToUnixTimeMilliseconds();
}

/// <summary>Signals changes to the stored sessions.</summary>
public sealed class SessionNotifier
{
    /// <summary>A session has been closed or deleted here. Triggers the automatic sync.</summary>
    public event Action? SessionsChanged;

    /// <summary>Like <see cref="SessionsChanged"/>, but also after receiving data from another device or file.</summary>
    public event Action? DataChanged;

    public void Raise()
    {
        SessionsChanged?.Invoke();
        DataChanged?.Invoke();
    }

    /// <summary>Received data must not trigger another sync.</summary>
    public void RaiseReceived() => DataChanged?.Invoke();
}
