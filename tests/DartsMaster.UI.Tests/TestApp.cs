using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DartsMaster.Application;
using DartsMaster.Desktop;
using DartsMaster.Storage;
using DartsMaster.UI.Tests;
using DartsMaster.UI.ViewModels;
using DartsMaster.UI.Views;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace DartsMaster.UI.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        return AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}

/// <summary>The real app with its own database in an invisible window.</summary>
public sealed class TestApp : IAsyncDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darts-ui-").FullName;
    private readonly Composition _composition;

    private TestApp(TimeProvider? clock, Func<DartsServices, DartsServices>? replace)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        _composition = new Composition(AppPaths.Create(_folder), clock);
        Services = replace?.Invoke(_composition.Services) ?? _composition.Services;
        Main = new MainViewModel(Services) { ApplyTheme = ((App)Avalonia.Application.Current!).SetTheme };
        Window = new MainWindow { DataContext = Main };
    }

    public MainViewModel Main { get; }

    public MainWindow Window { get; }

    public DartsServices Services { get; }

    public static async Task<TestApp> StartAsync(
        string? profile = "Anna", TimeProvider? clock = null, Func<DartsServices, DartsServices>? replace = null)
    {
        var app = new TestApp(clock, replace);
        app.Window.Show();
        await app.Main.StartAsync();
        if (profile is not null)
        {
            ((ProfilesViewModel)app.Main.Page!).NewName = profile;
            await ((ProfilesViewModel)app.Main.Page!).CreateCommand.ExecuteAsync(null);
        }

        return app;
    }

    public T Page<T>()
        where T : PageViewModel => Assert.IsType<T>(Main.Page);

    /// <summary>Waits until a change started in the background has arrived.</summary>
    public static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(condition(), "Timed out");
    }

    public IEnumerable<string> VisibleTexts()
    {
        Dispatcher.UIThread.RunJobs();
        return Window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");
    }

    /// <summary>Saves an image for review if DARTS_SCREENSHOTS is set.</summary>
    public void Capture(string name, ThemeVariant? theme = null, string? folder = null)
    {
        Avalonia.Application.Current!.RequestedThemeVariant = theme ?? ThemeVariant.Light;
        Dispatcher.UIThread.RunJobs();
        using var frame = Window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        folder ??= Environment.GetEnvironmentVariable("DARTS_SCREENSHOTS");
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
            frame.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Window.Close();
        await _composition.DisposeAsync();
        Directory.Delete(_folder, true);
    }
}
