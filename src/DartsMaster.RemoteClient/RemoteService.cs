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
    private MatchEvents _events = null!;
    private string _service = "";

    internal static T Create<T>(HostConnection connection, MatchEvents events)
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
        switch (targetMethod!.Name)
        {
            case $"add_{nameof(IMatchService.Changed)}":
                _events.Changed += (Action<MatchUpdate>)args![0]!;
                return null;
            case $"remove_{nameof(IMatchService.Changed)}":
                _events.Changed -= (Action<MatchUpdate>)args![0]!;
                return null;
        }

        var result = targetMethod.ReturnType == typeof(Task) ? typeof(object) : targetMethod.ReturnType.GetGenericArguments()[0];
        return CallMethod.MakeGenericMethod(result).Invoke(_connection, [_service, targetMethod.Name, args ?? []]);
    }
}

/// <summary>Changes announced by the host.</summary>
internal sealed class MatchEvents
{
    public event Action<MatchUpdate>? Changed;

    public void Raise(MatchUpdate update) => Changed?.Invoke(update);
}
