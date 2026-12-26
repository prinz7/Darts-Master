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

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && ServiceFactory is { } factory)
        {
            try
            {
                var main = new MainViewModel(factory()) { Exit = () => desktop.Shutdown(), ApplyTheme = SetTheme };
                desktop.MainWindow = new MainWindow { DataContext = main };
                _ = main.StartAsync();
            }
            catch (Exception e) when (Texts.Error(e) is { } text)
            {
                desktop.MainWindow = new StartErrorWindow(text);
            }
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
