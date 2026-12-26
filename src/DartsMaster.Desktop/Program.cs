using Avalonia;
using DartsMaster.Application;
using DartsMaster.Application.Net;
using DartsMaster.Application.Sync;
using DartsMaster.Server;
using DartsMaster.Startup;
using DartsMaster.Storage;
using DartsMaster.UI;

namespace DartsMaster.Desktop;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Composition? composition = null;
        App.ServiceFactory = () =>
        {
            var paths = AppPaths.Create(DataFolder(args));

            // Before the database is opened, so that an error is already shown in the right language.
            Texts.Use(Language.Find(new ClientConfigStore(paths.ConfigFile).Current.Language));
            composition = new Composition(paths, CreateHost);
            _ = Task.Run(composition.StartNetworkAsync);
            return composition.Services;
        };
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            if (composition is not null)
            {
                Task.Run(async () => await composition.DisposeAsync()).Wait(TimeSpan.FromSeconds(5));
            }
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithAppFonts().LogToTrace();

    internal static IHostControl CreateHost(
        AppPaths paths, DartsDatabase database, ISyncStore syncStore, SharedServices shared, IClientConfigStore config, TimeProvider clock) => new HostController(
            () => HostIdentity.LoadOrCreate(paths.HostKeyFile, PrivateFile.Write),
            syncStore,
            shared,
            new DeviceRegistry(database),
            () => config.Current.DeviceName,
            DartsDatabase.LatestVersion,
            clock);

    /// <summary>Folder for database and configuration: --data-dir, then DARTSMASTER_DATA_DIR, then the default.</summary>
    private static string? DataFolder(string[] args)
    {
        var index = Array.IndexOf(args, "--data-dir");
        return index >= 0 && index + 1 < args.Length ? args[index + 1]
            : Environment.GetEnvironmentVariable("DARTSMASTER_DATA_DIR") is { Length: > 0 } folder ? folder : null;
    }
}
