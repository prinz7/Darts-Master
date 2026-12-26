using System.Globalization;
using System.Runtime.InteropServices;
using DartsMaster.Application;
using DartsMaster.Server;
using DartsMaster.Storage;

const string Help = """
    Darts-Master-Server: hält die gemeinsame Datenbank für gekoppelte Geräte.

      --data-dir <Ordner>  Ordner für Datenbank und Schlüssel
      --port <Nummer>      Port, Standard 47180
      --name <Name>        Name, unter dem andere Geräte den Host sehen
      --pair               beim Start gleich einen Kopplungscode anzeigen
      --help               diese Hilfe

    Im laufenden Betrieb: „pair“ zeigt einen neuen Kopplungscode, „devices“ die
    gekoppelten Geräte, „remove <Nummer>“ entzieht einem den Zugang, „quit“ beendet.
    """;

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
            Console.WriteLine(Help);
            return 0;
        default:
            Console.Error.WriteLine($"Ungültige Angabe: {args[i]}\n\n{Help}");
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
    await using var host = new HostController(
        () => HostIdentity.LoadOrCreate(paths.HostKeyFile, PrivateFile.Write),
        new SyncStore(database),
        new DeviceRegistry(database),
        () => config.Current.DeviceName,
        DartsDatabase.LatestVersion,
        TimeProvider.System);
    await host.StartAsync(port ?? config.Current.HostPort);

    var stop = new TaskCompletionSource();
    using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
    using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
    Console.WriteLine($"„{config.Current.DeviceName}“ läuft auf Port {host.Port}. Datenbank: {database.Path}");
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
        AppError.DatabaseInUse => $"Die Datenbank wird bereits verwendet: {e.Detail}",
        AppError.DatabaseTooNew => $"Die Datenbank stammt von einer neueren Version: {e.Detail}",
        AppError.NotADatabase => $"Keine Darts-Master-Datenbank: {e.Detail}",
        AppError.PortInUse => $"Der Port {e.Detail} ist bereits belegt.",
        _ => $"Start fehlgeschlagen: {e.Error} {e.Detail}",
    });
    return 1;
}

static void ShowOffer(HostController host)
{
    var offer = host.CreateOffer();
    Console.WriteLine($"""
        Kopplungscode: {offer.Code}
        Adresse:       {string.Join(" oder ", offer.Addresses)}, Port {offer.Port}
        Gültig bis {offer.ExpiresAt.LocalDateTime:HH:mm} Uhr, einmal verwendbar.
        """);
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
                Console.WriteLine(devices.Count == 0 ? "Keine gekoppelten Geräte." : string.Join('\n', devices.Select((d, i) => $"{i + 1}: {d.Name} ({d.Platform})")));
                break;
            case ["remove", var text] when int.TryParse(text, out var number) && number >= 1 && number <= devices.Count:
                await host.RemoveDeviceAsync(devices[number - 1].Id);
                Console.WriteLine($"{devices[number - 1].Name} hat keinen Zugang mehr.");
                break;
            case ["quit"]:
                stop.TrySetResult();
                return;
            default:
                Console.WriteLine(Help);
                break;
        }
    }
}
