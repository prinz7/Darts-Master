using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Net;
using DartsMaster.Domain;
using DartsMaster.Domain.Mental;
using DartsMaster.Domain.Play;
using DartsMaster.UI.ViewModels;

namespace DartsMaster.UI.Tests;

/// <summary>What is different on a phone: little width, back button and pairing by QR code.</summary>
public sealed class PhoneTests
{
    public static TheoryData<string> LanguageCodes => [.. Language.All.Select(l => l.Code)];

    [AvaloniaTheory]
    [MemberData(nameof(LanguageCodes))]
    public async Task Every_page_fits_on_a_phone(string language)
    {
        await using var app = await TestApp.StartAsync("Anna Maria Musterfrau", language: language);
        var main = app.Main;
        main.ScanCode = () => Task.FromResult<string?>(null);
        app.Window.Width = 360;
        app.Window.Height = 740;
        await SampleData.FillAsync(app);
        var id = main.Profile!.Id;

        await CheckAsync(app, language, "menu", new MenuViewModel(main));
        await CheckAsync(app, language, "profiles", new ProfilesViewModel(main));
        await CheckAsync(app, language, "board-setup", new BoardSetupViewModel(main));
        await CheckAsync(app, language, "mental-setup", new MentalSetupViewModel(main));
        await CheckAsync(app, language, "settings", new SettingsViewModel(main));

        var match = await app.Services.Matches.CreateAsync(new X01Config(), [new(id, null), new(null, null, new BotLevel(60, 30))]);
        await CheckAsync(app, language, "match-setup", new MatchSetupViewModel(main));
        var add = app.Window.GetVisualDescendants().OfType<Button>().Where(b => b.Name is "AddProfile" or "AddGuest").ToList();
        Assert.Equal(2, add.Count);
        Assert.Equal(add[0].Bounds.Width, add[1].Bounds.Width);
        Assert.Equal(add[0].Bounds.X, add[1].Bounds.X);
        add[1].BringIntoView();
        app.Capture($"phone-{language}-match-setup-players");
        foreach (var dart in new[] { "T20", "D20" })
        {
            match = await app.Services.Matches.ThrowAsync(match.SessionId, match.DartIndex, dart);
        }

        await CheckAsync(app, language, "match", new MatchPlayViewModel(main, match));
        match = await app.Services.Matches.ThrowAsync(match.SessionId, match.DartIndex, "T20");
        // 341 left: 180, and in the next visit too much.
        for (var visit = 0; visit < 2; visit++)
        {
            while (match.CurrentSeat == 2)
            {
                match = await app.Services.Matches.ThrowBotAsync(match.SessionId, match.DartIndex);
            }

            foreach (var dart in new[] { "T20", "T20", "T20" })
            {
                match = await app.Services.Matches.ThrowAsync(match.SessionId, match.DartIndex, dart);
            }
        }

        Assert.Contains(match.LegVisits, v => v.IsBust);
        await main.GoAsync(new MatchPlayViewModel(main, match));
        app.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("visits")).BringIntoView();
        Check(app, language, "match-visits");

        // The title leaves out what master out means, for lack of space.
        var master = await app.Services.Matches.CreateAsync(new X01Config { StartScore = 10001, Out = OutRule.Master }, [new(id, null)]);
        await CheckAsync(app, language, "match-master", new MatchPlayViewModel(main, master));
        Assert.StartsWith("10001, ", main.Page!.Title, StringComparison.Ordinal);
        Assert.DoesNotContain(main.Page.Title, c => c is '(' or '（');
        await app.Services.Matches.AbortAsync(master.SessionId);
        var board = await app.Services.Board.StartAsync(id, ModeKeys.BoardDoubles, new Domain.Board.BoardConfig());
        await CheckAsync(app, language, "board", new BoardPlayViewModel(main, board));
        var setup = new BoardSetupViewModel(main);
        await main.GoAsync(setup);
        setup.Mode = setup.Modes.Single(m => m.Value == ModeKeys.BoardLadder);
        await TestApp.UntilAsync(() => setup.Visits == 20);
        Check(app, language, "ladder-setup");
        var ladder = await app.Services.Board.StartAsync(id, ModeKeys.BoardLadder, new Domain.Board.BoardConfig { StartScore = 161 });
        foreach (var dart in new[] { "T20", "T17", "D25" })
        {
            ladder = await app.Services.Board.ThrowAsync(ladder.SessionId, ladder.DartIndex, dart);
        }

        await CheckAsync(app, language, "ladder", new BoardPlayViewModel(main, ladder));
        await app.Services.Board.AbortAsync(ladder.SessionId);
        foreach (var mode in new[] { ModeKeys.MentalRemaining, ModeKeys.MentalCheckout })
        {
            var config = new MentalConfig { Ask = AskFor.Both };
            var task = await app.Services.Mental.StartAsync(id, mode, config);
            await CheckAsync(app, language, mode, new MentalPlayViewModel(main, mode, config, task));
        }

        var statistics = new StatisticsViewModel(main);
        await main.GoAsync(statistics);
        for (var tab = 0; tab < 5; tab++)
        {
            statistics.Tab = tab;
            await statistics.LoadAsync();
            Check(app, language, $"statistics-{tab}");
        }
    }

    [AvaloniaFact]
    public async Task Arrows_of_number_fields_react_to_the_first_tap()
    {
        await using var app = await TestApp.StartAsync();
        await app.Main.GoAsync(new MentalSetupViewModel(app.Main));
        Dispatcher.UIThread.RunJobs();
        var arrow = app.Window.GetVisualDescendants().OfType<NumericUpDown>().First().GetVisualDescendants().OfType<RepeatButton>().Last();
        var point = arrow.TranslatePoint(new Point(8, 8), app.Window)!.Value;
        app.Window.TouchEnd(app.Window.TouchBegin(point), point);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(5, app.Page<MentalSetupViewModel>().Tasks);
    }

    [AvaloniaFact]
    public async Task Back_button_closes_the_question_then_the_page_then_the_app()
    {
        await using var app = await TestApp.StartAsync();
        await app.Main.GoAsync(new SettingsViewModel(app.Main));
        Dispatcher.UIThread.RunJobs();
        var answer = app.Main.ConfirmAsync("?", "!");
        Assert.True(Back(app));
        Assert.False(await answer);
        app.Page<SettingsViewModel>();
        Assert.True(Back(app));
        await TestApp.UntilAsync(() => app.Main.Page is MenuViewModel);
        Assert.False(Back(app));
    }

    [AvaloniaFact]
    public async Task Scanning_the_code_brings_the_profiles_to_a_new_phone()
    {
        await using var host = await TestApp.StartAsync("Anna");
        await using var phone = await TestApp.StartAsync(null);
        await host.Services.Host.StartAsync(0);
        var offer = host.Services.Host.CreateOffer();
        var page = phone.Page<ProfilesViewModel>();

        phone.Main.ScanCode = () => Task.FromResult<string?>("https://example.org");
        Assert.True(page.OffersPairing);
        await page.ScanCommand.ExecuteAsync(null);
        Assert.Contains("Kopplungscode", phone.Main.Message, StringComparison.Ordinal);

        // The first address does not answer, as with an unused network card of the host.
        phone.Main.ScanCode = () => Task.FromResult<string?>(new PairingLink(["127.0.0.2:1", "x"], offer.Port, offer.Code).ToString());
        await page.ScanCommand.ExecuteAsync(null);
        Assert.NotNull(phone.Main.Message);
        phone.Main.ScanCode = () => Task.FromResult<string?>(new PairingLink(["unreachable.invalid", "127.0.0.1"], offer.Port, offer.Code).ToString());
        await page.ScanCommand.ExecuteAsync(null);
        Assert.Null(phone.Main.Message);
        page = phone.Page<ProfilesViewModel>();
        Assert.False(page.OffersPairing);
        await page.Profiles.Single().OpenCommand.ExecuteAsync(null);
        Assert.Equal("Anna", phone.Main.Profile!.Name);
        Assert.NotNull(phone.Services.Sync.Host!.LastSyncAt);
    }

    [AvaloniaFact]
    public async Task Link_from_another_app_pairs_only_after_confirmation()
    {
        await using var host = await TestApp.StartAsync("Anna");
        await using var phone = await TestApp.StartAsync("Anna");
        await host.Services.Host.StartAsync(0);
        var offer = host.Services.Host.CreateOffer();
        var link = new PairingLink(["127.0.0.1"], offer.Port, offer.Code).ToString();

        var open = phone.Main.OpenLinkAsync(link);
        await TestApp.UntilAsync(() => phone.Main.Confirm is not null);
        Assert.Contains("127.0.0.1", phone.Main.Confirm!.Text, StringComparison.Ordinal);
        phone.Main.Confirm.CancelCommand.Execute(null);
        await open;
        Assert.Null(phone.Services.Sync.Host);

        open = phone.Main.OpenLinkAsync(link);
        await TestApp.UntilAsync(() => phone.Main.Confirm is not null);
        phone.Main.Confirm!.AcceptCommand.Execute(null);
        await open;
        Assert.NotNull(phone.Services.Sync.Host);
        Assert.Equal(2, phone.Page<ProfilesViewModel>().Profiles.Count);
        Assert.NotNull(phone.Page<ProfilesViewModel>().Hint);
    }

    private static bool Back(TestApp app)
    {
        var args = new RoutedEventArgs(TopLevel.BackRequestedEvent);
        app.Window.RaiseEvent(args);
        return args.Handled;
    }

    private static async Task CheckAsync(TestApp app, string language, string name, PageViewModel page)
    {
        await app.Main.GoAsync(page);
        Check(app, language, name);
    }

    /// <summary>Nothing reaches beyond the screen, and no button cuts off its text.</summary>
    private static void Check(TestApp app, string language, string name)
    {
        Dispatcher.UIThread.RunJobs();
        app.Window.UpdateLayout();
        app.Capture($"phone-{language}-{name}");
        var problems = new List<string>();
        foreach (var control in app.Window.GetVisualDescendants().OfType<Control>().Where(c => c is TextBlock or Button or TextBox or ComboBox && c.IsEffectivelyVisible))
        {
            // The tabs can be scrolled sideways.
            if (control.FindAncestorOfType<TabStrip>() is not null || control.Bounds.Width == 0)
            {
                continue;
            }

            var bounds = new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(app.Window)!.Value);
            var text = (control as TextBlock)?.Text ?? (control as ContentControl)?.Content?.ToString() ?? control.Name;
            if (bounds.Left < -0.5 || bounds.Right > app.Window.Width + 0.5)
            {
                problems.Add($"{control.GetType().Name} '{text}' {bounds.Left:0}-{bounds.Right:0}");
            }

            if (control is TextBlock { TextTrimming: var trimming, TextLayout: var layout } && trimming == Avalonia.Media.TextTrimming.None
                && control.FindAncestorOfType<Viewbox>() is null
                && control.FindAncestorOfType<Button>() is not null && layout.WidthIncludingTrailingWhitespace > control.Bounds.Width + 1)
            {
                problems.Add($"cut off '{text}' {layout.WidthIncludingTrailingWhitespace:0} > {control.Bounds.Width:0}");
            }
        }

        // A panel with too little space cuts off its content.
        foreach (var slot in app.Window.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("slot") && b.IsEffectivelyVisible))
        {
            var list = slot.FindAncestorOfType<ItemsControl>()!;
            if (slot.TranslatePoint(new Point(slot.Bounds.Width, 0), list)!.Value.X > list.Bounds.Width + 0.5)
            {
                problems.Add("dart covered");
            }
        }

        Assert.True(problems.Count == 0, $"{language} {name}: {string.Join("; ", problems)}");
    }
}
