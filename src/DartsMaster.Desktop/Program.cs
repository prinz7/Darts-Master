using System.Globalization;
using Avalonia;
using DartsMaster.Storage;
using DartsMaster.UI;

namespace DartsMaster.Desktop;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // The app only has German texts so far. Numbers and dates should match them.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture =
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        Composition? composition = null;
        App.ServiceFactory = () =>
        {
            composition = new Composition(AppPaths.Create(DataFolder(args)));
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

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    /// <summary>Folder for database and configuration: --data-dir, then DARTSMASTER_DATA_DIR, then the default.</summary>
    private static string? DataFolder(string[] args)
    {
        var index = Array.IndexOf(args, "--data-dir");
        return index >= 0 && index + 1 < args.Length ? args[index + 1]
            : Environment.GetEnvironmentVariable("DARTSMASTER_DATA_DIR") is { Length: > 0 } folder ? folder : null;
    }
}
