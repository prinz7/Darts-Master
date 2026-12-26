using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DartsMaster.Application.Games;
using DartsMaster.Application.Net;
using DartsMaster.Domain;
using DartsMaster.Domain.Board;
using DartsMaster.Domain.Mental;
using DartsMaster.Domain.Play;
using DartsMaster.UI.ViewModels;
using QRCoder;

namespace DartsMaster.UI.Tests;

/// <summary>
/// Creates the images in docs/images from invented data.
/// Only runs if DARTS_README_IMAGES contains the target folder.
/// </summary>
public sealed class ReadmeScreenshots
{
    private static readonly string Folder = Environment.GetEnvironmentVariable("DARTS_README_IMAGES") ?? "";

    public static bool IsDisabled => Folder.Length == 0;

    [AvaloniaFact(Skip = "Set DARTS_README_IMAGES to create the images.", SkipWhen = nameof(IsDisabled))]
    public async Task Create()
    {
        var clock = new DemoClock();
        await using var app = await TestApp.StartAsync("Anna", clock, s => s with { Host = new DemoHost(clock) }, "en");
        var main = app.Main;
        var opponent = await app.Services.Profiles.CreateAsync("Ben");
        var height = app.Window.Height;
        app.Window.Height = 500;
        app.Capture("menu", folder: Folder);
        app.Capture("menu-dark", ThemeVariant.Dark, Folder);
        app.Window.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "LanguageBox").IsDropDownOpen = true;
        app.Capture("languages", folder: Folder);
        app.Window.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "LanguageBox").IsDropDownOpen = false;
        app.Window.Height = height;
        await new DemoData(app, clock).FillAsync(opponent.Id);

        await main.GoAsync(new MatchSetupViewModel(main));
        var setup = app.Page<MatchSetupViewModel>();
        setup.Preset = setup.Presets[0];
        setup.GuestName = "Guest";
        setup.AddGuestCommand.Execute(null);
        setup.GuestName = "";
        setup.AddBotCommand.Execute(null);
        app.Capture("match-setup", folder: Folder);

        // Long ago, so that the unfinished sessions do not show up in the statistics.
        clock.Offset = TimeSpan.FromDays(-400);
        var match = await app.Services.Matches.CreateAsync(new X01Config(), [new NewPlayer(main.Profile!.Id, null), new NewPlayer(opponent.Id, null)]);
        foreach (var dart in "T20 S20 S20 S20 T20 S5 S20 S20 T20 S20 S1 T20 T20 T20 S20 S19 T19 S20 S20 S20 T20 S20 S20 S5".Split(' '))
        {
            match = await app.Services.Matches.ThrowAsync(match.SessionId, match.DartIndex, dart);
        }

        await main.GoAsync(new MatchPlayViewModel(main, match));
        app.Capture("match", folder: Folder);
        app.Capture("match-dark", ThemeVariant.Dark, Folder);
        await app.Services.Matches.AbortAsync(match.SessionId);

        var board = await app.Services.Board.StartAsync(main.Profile.Id, ModeKeys.BoardDoubles, new BoardConfig());
        foreach (var dart in "S1 D1 D18 S2 D2 D3 S4 D4 S5 0 D5".Split(' '))
        {
            board = await app.Services.Board.ThrowAsync(board.SessionId, board.DartIndex, dart);
        }

        await main.GoAsync(new BoardPlayViewModel(main, board));
        app.Capture("board-training", folder: Folder);
        await app.Services.Board.AbortAsync(board.SessionId);

        await MentalAsync(app, ModeKeys.MentalRemaining, new MentalConfig(), "mental-remaining");
        await MentalAsync(app, ModeKeys.MentalCheckout, new MentalConfig { MinScore = 96, MaxScore = 96 }, "mental-checkout");

        clock.Offset = TimeSpan.Zero;
        await main.GoAsync(new StatisticsViewModel(main));
        var statistics = app.Page<StatisticsViewModel>();
        statistics.Period = StatisticsViewModel.PeriodList[1];
        await ShowTabAsync(app, statistics, 1);
        app.Capture("statistics", folder: Folder);
        app.Capture("statistics-dark", ThemeVariant.Dark, Folder);
        statistics.Period = StatisticsViewModel.PeriodList[2];
        await ShowTabAsync(app, statistics, 1);
        await ScrollAsync(app, 660);
        app.Capture("statistics-trend", folder: Folder);
        await ShowTabAsync(app, statistics, 4);
        await ScrollAsync(app, 0);
        app.Capture("history", folder: Folder);

        await main.GoAsync(new SettingsViewModel(main));
        app.Page<SettingsViewModel>().AddDeviceCommand.Execute(null);
        await ScrollAsync(app, 10000);
        app.Capture("host", folder: Folder);
    }

    private static async Task MentalAsync(TestApp app, string mode, MentalConfig config, string image)
    {
        var task = await app.Services.Mental.StartAsync(app.Main.Profile!.Id, mode, config);
        var play = new MentalPlayViewModel(app.Main, mode, config, task);
        await app.Main.GoAsync(play);
        if (mode == ModeKeys.MentalCheckout)
        {
            play.Pad.IsTriple = true;
            play.Pad.Press(20);
        }

        app.Capture(image, folder: Folder);
        await app.Services.Mental.AbortAsync(task.SessionId);
    }

    private static async Task ShowTabAsync(TestApp app, StatisticsViewModel page, int tab)
    {
        page.Report = null;
        page.Tab = tab;
        await page.LoadAsync();
        await Task.Delay(300);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task ScrollAsync(TestApp app, double offset)
    {
        Dispatcher.UIThread.RunJobs();
        var viewer = app.Window.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Extent.Height > v.Viewport.Height || offset == 0);
        viewer.Offset = new Avalonia.Vector(0, offset);
        await Task.Delay(50);
    }

    /// <summary>Host with invented addresses, so that the images reveal nothing about the computer creating them.</summary>
    private sealed class DemoHost(TimeProvider clock) : IHostControl
    {
        public event Action? Changed
        {
            add { }
            remove { }
        }

        public bool IsRunning => true;

        public Task StartAsync(int port) => Task.CompletedTask;

        public Task StopAsync() => Task.CompletedTask;

        public PairingOffer CreateOffer()
        {
            const string Code = "DEM0-DEM0-DEM0-DEM0-DEM0";
            using var data = QRCodeGenerator.GenerateQrCode("https://github.com/prinz7/Darts-Master", QRCodeGenerator.ECCLevel.M);
            using var qr = new PngByteQRCode(data);
            return new PairingOffer(["192.168.1.20"], 47180, Code, qr.GetGraphic(8), clock.GetUtcNow().AddMinutes(10));
        }

        public Task<IReadOnlyList<PairedDevice>> ListDevicesAsync() =>
            Task.FromResult<IReadOnlyList<PairedDevice>>([new PairedDevice("demo", "Laptop", "linux", clock.GetUtcNow().AddMinutes(-12))]);

        public Task RemoveDeviceAsync(string id) => Task.CompletedTask;
    }
}
