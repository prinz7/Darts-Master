using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using DartsMaster.Application;
using DartsMaster.Application.Net;
using DartsMaster.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;

namespace DartsMaster.Server;

/// <summary>Runs calls of the shared application interfaces for devices in client mode.</summary>
internal static class RemoteCalls
{
    public static async Task<IResult> RunAsync(SharedServices services, string deviceId, string service, string method, JsonElement body)
    {
        if (!RemoteCall.Services.TryGetValue(service, out var type)
            || type.GetMethod(method) is not { IsSpecialName: false } target
            || body.ValueKind != JsonValueKind.Array
            || body.GetArrayLength() != target.GetParameters().Length)
        {
            return Results.NotFound();
        }

        try
        {
            var arguments = target.GetParameters().Zip(body.EnumerateArray(), (p, a) => a.Deserialize(p.ParameterType, Json.Options)).ToArray();
            var task = Invoke(target, services.For(type, deviceId), arguments);
            await task;
            return target.ReturnType == typeof(Task)
                ? Results.Ok()
                : Results.Json(target.ReturnType.GetProperty(nameof(Task<object>.Result))!.GetValue(task), Json.Options);
        }
        catch (AppException e)
        {
            return Results.Json(new RemoteError(e.Error, null, e.Detail), Json.Options, statusCode: StatusCodes.Status409Conflict);
        }
        catch (GameRuleException e)
        {
            return Results.Json(new RemoteError(null, e.Rule, null), Json.Options, statusCode: StatusCodes.Status409Conflict);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or FormatException)
        {
            return Results.BadRequest();
        }
    }

    private static Task Invoke(MethodInfo method, object service, object?[] arguments)
    {
        try
        {
            return (Task)method.Invoke(service, arguments)!;
        }
        catch (TargetInvocationException e) when (e.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Throw(inner);
            throw;
        }
    }
}

/// <summary>Announces changes to connected devices. The devices cannot call anything here.</summary>
internal sealed class LiveHub(LiveConnections connections) : Hub
{
    public override Task OnConnectedAsync()
    {
        connections.Add(Context, (string)Context.GetHttpContext()!.Items["device"]!);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        connections.Remove(Context);
        return base.OnDisconnectedAsync(exception);
    }
}

/// <summary>Open live connections, so that a removed device loses its connection immediately.</summary>
internal sealed class LiveConnections
{
    private readonly ConcurrentDictionary<string, (HubCallerContext Context, string Device)> _open = new();

    public void Add(HubCallerContext context, string device) => _open[context.ConnectionId] = (context, device);

    public void Remove(HubCallerContext context) => _open.TryRemove(context.ConnectionId, out _);

    public void Abort(string device)
    {
        foreach (var (context, _) in _open.Values.Where(c => c.Device == device))
        {
            context.Abort();
        }
    }
}
