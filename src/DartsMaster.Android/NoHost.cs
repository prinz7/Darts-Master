using DartsMaster.Application.Net;

namespace DartsMaster.Android;

/// <summary>An Android device cannot act as a host, because ASP.NET Core does not run there.</summary>
internal sealed class NoHost : IHostControl
{
    public event Action? Changed
    {
        add { }
        remove { }
    }

    public bool IsSupported => false;

    public bool IsRunning => false;

    public Task StartAsync(int port) => throw new NotSupportedException();

    public Task StopAsync() => Task.CompletedTask;

    public PairingOffer CreateOffer() => throw new NotSupportedException();

    public Task<IReadOnlyList<PairedDevice>> ListDevicesAsync() => Task.FromResult<IReadOnlyList<PairedDevice>>([]);

    public Task RemoveDeviceAsync(string id) => Task.CompletedTask;
}
