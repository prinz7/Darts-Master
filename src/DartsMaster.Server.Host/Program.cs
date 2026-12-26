using System.Globalization;
using System.Runtime.InteropServices;
using DartsMaster.Application;
using DartsMaster.Server;
using DartsMaster.Server.Host.Resources;
using DartsMaster.Storage;

// The texts follow the language of the system and fall back to English.
string? folder = Environment.GetEnvironmentVariable("DARTSMASTER_DATA_DIR") is { Length: > 0 } value ? value : null;
string? name = null;
int? port = null;
var pairAtStart = false;
for (var i = 0; i < args.Length; i++)
{
    var next = i + 1 < args.Length ? args[i + 1] : null;
    switch (args[i])
    {
        case "--data-dir" when next is not null:
            folder = next;
            i++;
            break;
        case "--name" when next is { Length: <= 50 }:
            name = next;
            i++;
            break;
        case "--port" when int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is > 0 and <= 65535:
            port = number;
            i++;
            break;
        case "--pair":
            pairAtStart = true;
            break;
        case "--help":
            Console.WriteLine(Strings.Help);
            return 0;
        default:
            Console.Error.WriteLine(Text(Strings.InvalidArgument, args[i]) + "\n\n" + Strings.Help);
            return 2;
    }
}

try
{
    var paths = AppPaths.Create(folder);
    var config = new ClientConfigStore(paths.ConfigFile);
    if (name is not null)
    {
        config.Update(c => c with { DeviceName = name });
    }

    using var database = DartsDatabase.Open(config.Current.DatabasePath ?? paths.DefaultDatabase, config.Device);
    var notifier = new SessionNotifier();
    await using var host = new HostController(
        () => HostIdentity.LoadOrCreate(paths.HostKeyFile, PrivateFile.Write),
        new SyncStore(database, notifier),
        new LocalServices(database, TimeProvider.System, notifier).Shared,
        new DeviceRegistry(database),
        () => config.Current.DeviceName,
        DartsDatabase.LatestVersion,
        TimeProvider.System);
    await host.StartAsync(port ?? config.Current.HostPort);

    var stop = new TaskCompletionSource();
    using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
    using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
    Console.WriteLine(Text(Strings.Running, config.Current.DeviceName, host.Port, database.Path));
    if (pairAtStart)
    {
        ShowOffer(host);
    }

    _ = Task.Run(() => ReadCommandsAsync(host, stop));
    await stop.Task;
    return 0;

    void Stop(PosixSignalContext context)
    {
        context.Cancel = true;
        stop.TrySetResult();
    }
}
catch (AppException e)
{
    Console.Error.WriteLine(e.Error switch
    {
        AppError.DatabaseInUse => Text(Strings.DatabaseInUse, e.Detail),
        AppError.DatabaseTooNew => Text(Strings.DatabaseTooNew, e.Detail),
        AppError.NotADatabase => Text(Strings.NotADatabase, e.Detail),
        AppError.PortInUse => Text(Strings.PortInUse, e.Detail),
        _ => Text(Strings.StartFailed, e.Error, e.Detail),
    });
    return 1;
}

static string Text(string template, params object?[] args) => string.Format(CultureInfo.CurrentCulture, template, args);

static void ShowOffer(HostController host)
{
    var offer = host.CreateOffer();
    Console.WriteLine(Text(Strings.Offer, offer.Code, string.Join(Strings.Or, offer.Addresses), offer.Port, offer.ExpiresAt.LocalDateTime));
}

// Without a console (service) ReadLine returns null immediately. The server then keeps running without commands.
static async Task ReadCommandsAsync(HostController host, TaskCompletionSource stop)
{
    while (Console.ReadLine() is { } line)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var devices = await host.ListDevicesAsync();
        switch (words)
        {
            case []:
                break;
            case ["pair"]:
                ShowOffer(host);
                break;
            case ["devices"]:
                Console.WriteLine(devices.Count == 0 ? Strings.NoDevices : string.Join('\n', devices.Select((d, i) => $"{i + 1}: {d.Name} ({d.Platform})")));
                break;
            case ["remove", var text] when int.TryParse(text, out var number) && number >= 1 && number <= devices.Count:
                await host.RemoveDeviceAsync(devices[number - 1].Id);
                Console.WriteLine(Text(Strings.Removed, devices[number - 1].Name));
                break;
            case ["quit"]:
                stop.TrySetResult();
                return;
            default:
                Console.WriteLine(Strings.Help);
                break;
        }
    }
}
