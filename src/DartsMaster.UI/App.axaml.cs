using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using DartsMaster.UI.ViewModels;
using DartsMaster.UI.Views;

namespace DartsMaster.UI;

public partial class App : Avalonia.Application
{
    /// <summary>Provides the services or throws. Set by the startup program.</summary>
    public static Func<Application.DartsServices>? ServiceFactory { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>The running app, null if it could not start.</summary>
    public MainViewModel? Main { get; private set; }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ServiceFactory is { } factory)
        {
            string? error = null;
            try
            {
                Main = new MainViewModel(factory()) { ApplyTheme = SetTheme };
            }
            catch (Exception e) when (Texts.Error(e) is { } text)
            {
                error = text;
            }

            switch (ApplicationLifetime)
            {
                case IClassicDesktopStyleApplicationLifetime desktop:
                    Main?.Exit = () => desktop.Shutdown();
                    desktop.MainWindow = error is null ? new MainWindow { DataContext = Main } : new StartErrorWindow(error);
                    break;
                case IActivityApplicationLifetime activity:
                    // Android may create the view again at any time, for example after rotating. The state is kept in Main.
                    activity.MainViewFactory = () => error is null ? new MainView { DataContext = Main } : new StartErrorView(error);
                    break;
            }

            _ = Main?.StartAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    public void SetTheme(ThemeChoice choice) => RequestedThemeVariant = choice switch
    {
        ThemeChoice.Light => ThemeVariant.Light,
        ThemeChoice.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}
