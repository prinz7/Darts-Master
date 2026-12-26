using Android.App;
using Android.OS;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using DartsMaster.Startup;
using DartsMaster.Storage;
using DartsMaster.UI;

namespace DartsMaster.Android;

/// <summary>Lives as long as the process and therefore holds the database, unlike the activity.</summary>
[Application]
public sealed class MainApplication(IntPtr handle, JniHandleOwnership transfer) : AvaloniaAndroidApplication<App>(handle, transfer)
{
    internal static Composition? Composition { get; private set; }

    public override void OnCreate()
    {
        App.ServiceFactory = () =>
        {
            var paths = AppPaths.Create(FilesDir!.AbsolutePath);
            Texts.Use(Language.Find(new ClientConfigStore(paths.ConfigFile, Build.Model).Current.Language));
            Composition = new Composition(paths, (_, _, _, _, _, _) => new NoHost(), deviceName: Build.Model);
            _ = Task.Run(Composition.StartNetworkAsync);
            return Composition.Services;
        };
        base.OnCreate();
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) => base.CustomizeAppBuilder(builder).WithAppFonts();
}
