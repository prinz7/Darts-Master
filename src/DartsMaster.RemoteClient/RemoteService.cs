using System.Reflection;
using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Net;

namespace DartsMaster.RemoteClient;

/// <summary>Implements an application interface by passing every call on to the host.</summary>
public class RemoteService : DispatchProxy
{
    private static readonly MethodInfo CallMethod = typeof(HostConnection).GetMethod(nameof(HostConnection.CallAsync))!;

    private HostConnection _connection = null!;
    private HostEvents _events = null!;
    private string _service = "";

    internal static T Create<T>(HostConnection connection, HostEvents events)
        where T : class
    {
        var proxy = Create<T, RemoteService>();
        var service = (RemoteService)(object)proxy;
        service._connection = connection;
        service._events = events;
        service._service = typeof(T).Name;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        // Events are the only members without a task as their result.
        if (targetMethod!.ReturnType == typeof(void))
        {
            _events.Subscribe((Delegate)args![0]!, targetMethod.Name.StartsWith("add_", StringComparison.Ordinal));
            return null;
        }

        var result = targetMethod.ReturnType == typeof(Task) ? typeof(object) : targetMethod.ReturnType.GetGenericArguments()[0];
        return CallMethod.MakeGenericMethod(result).Invoke(_connection, [_service, targetMethod.Name, args ?? []]);
    }
}

/// <summary>Changes announced by the host.</summary>
internal sealed class HostEvents
{
    private event Action<MatchUpdate>? MatchChanged;

    private event Action? SessionsChanged;

    public void RaiseMatch(MatchUpdate update) => MatchChanged?.Invoke(update);

    public void RaiseSessions() => SessionsChanged?.Invoke();

    /// <summary>Every event has its own type of handler, which tells them apart.</summary>
    public void Subscribe(Delegate handler, bool add)
    {
        switch (handler)
        {
            case Action<MatchUpdate> match when add:
                MatchChanged += match;
                break;
            case Action<MatchUpdate> match:
                MatchChanged -= match;
                break;
            case Action sessions when add:
                SessionsChanged += sessions;
                break;
            case Action sessions:
                SessionsChanged -= sessions;
                break;
            default:
                throw new NotSupportedException(handler.GetType().Name);
        }
    }
}
