using System.Collections;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Net;
using DartsMaster.Application.Statistics;
using DartsMaster.Domain;
using DartsMaster.Domain.Mental;
using DartsMaster.Domain.Play;
using DartsMaster.UI.Controls;
using DartsMaster.UI.ViewModels;
using DartsMaster.UI.Views;

namespace DartsMaster.UI.Tests;

public sealed class PageTests
{
    [AvaloniaFact]
    public async Task First_start_asks_for_a_profile_and_the_next_start_opens_it()
    {
        await using var app = await TestApp.StartAsync(null);
        var page = app.Page<ProfilesViewModel>();
        Assert.False(page.CanGoBack);
        page.NewName = "  ";
        await page.CreateCommand.ExecuteAsync(null);
        Assert.Equal("Der Name muss 1 bis 50 Zeichen lang sein.", app.Main.Message);

        page.NewName = "Anna";
        await page.CreateCommand.ExecuteAsync(null);
        app.Page<MenuViewModel>();
        Assert.Contains("Anna", app.VisibleTexts());
        app.Capture("menu");
        app.Capture("menu-dunkel", ThemeVariant.Dark);

        await app.Main.StartAsync();
        app.Page<MenuViewModel>();
        Assert.Equal("Anna", app.Main.Profile!.Name);
    }

    [AvaloniaFact]
    public async Task Menu_offers_everything_and_each_page_leads_back()
    {
        await using var app = await TestApp.StartAsync();
        var texts = app.VisibleTexts().ToList();
        foreach (var entry in new[] { "Spielen", "Training mit Dartboard", "Training ohne Dartboard", "Statistiken", "Einstellungen", "Profil wechseln" })
        {
            Assert.Contains(entry, texts);
        }

        var exited = false;
        app.Main.Exit = () => exited = true;
        var menu = app.Page<MenuViewModel>();
        menu.ExitCommand.Execute(null);
        Assert.True(exited);

        foreach (var open in new[] { menu.PlayCommand, menu.BoardCommand, menu.MentalCommand, menu.StatisticsCommand, menu.SettingsCommand, menu.ProfilesCommand })
        {
            await open.ExecuteAsync(null);
            Assert.Null(app.Main.Message);
            app.Capture("seite-" + app.Main.Page!.GetType().Name);
            await app.Main.BackCommand.ExecuteAsync(null);
            app.Page<MenuViewModel>();
        }
    }

    [AvaloniaFact]
    public async Task Language_can_be_changed_in_the_menu_and_the_profile_selection()
    {
        await using var app = await TestApp.StartAsync(null);
        var box = app.Window.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "LanguageBox");
        Assert.True(box.IsEffectivelyVisible);
        var profilesPlace = Place(box);
        await ChooseAsync("ar", "ملف شخصي جديد");
        Assert.Equal(profilesPlace, Place(box));
        app.Capture("language-ar-ProfilesViewModel");
        app.Page<ProfilesViewModel>().NewName = "Anna";
        await ChooseAsync("fr", "Nouveau profil");
        Assert.Equal("Choisir un profil", app.Page<ProfilesViewModel>().Title);
        Assert.Equal("Anna", app.Page<ProfilesViewModel>().NewName);
        Assert.Contains("Français", app.VisibleTexts());

        await app.Page<ProfilesViewModel>().CreateCommand.ExecuteAsync(null);
        app.Capture("language-fr");
        var menuPlace = Place(box);
        foreach (var (code, menu, back, theme) in new[]
        {
            ("es", "Jugar", "‹ Atrás", "Como el sistema"), ("en", "Play", "‹ Back", "Same as the system"),
            ("fr", "Jouer", "‹ Retour", "Comme le système"),
            ("it", "Gioca", "‹ Indietro", "Come il sistema"), ("pt", "Jogar", "‹ Voltar", "Como o sistema"),
            ("hi", "खेलें", "‹ वापस", "सिस्टम के अनुसार"), ("zh", "比赛", "‹ 返回", "跟随系统"),
            ("ar", "العب", "‹ رجوع", "مثل النظام"), ("ja", "プレー", "‹ 戻る", "システムに合わせる"),
            ("de", "Spielen", "‹ Zurück", "Wie das System"),
        })
        {
            await ChooseAsync(code, menu);
            Assert.Equal(code, app.Services.Config.Current.Language);
            Assert.Equal(code == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, app.Page<MenuViewModel>().Main.FlowDirection);
            app.Capture("language-" + code);

            // Header and version stay where they are, even with a right-to-left layout.
            Assert.Equal(menuPlace, Place(box));
            var version = app.Window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "VersionText");
            Assert.Equal(Protocol.AppVersion, version.Text);
            Assert.Equal(16, Place(version).X);

            // The choice also applies to option lists and the header of the other pages.
            var page = app.Page<MenuViewModel>();
            foreach (var open in new[] { page.PlayCommand, page.BoardCommand, page.MentalCommand, page.StatisticsCommand, page.SettingsCommand })
            {
                await open.ExecuteAsync(null);
                Assert.Null(app.Main.Message);
                Assert.Contains(back, app.VisibleTexts());
                Assert.False(box.IsEffectivelyVisible);
                app.Capture($"language-{code}-{app.Main.Page!.GetType().Name}");
            }

            Assert.Contains(theme, app.VisibleTexts());
            await app.Main.BackCommand.ExecuteAsync(null);
        }

        Rect Place(Control control)
        {
            app.Window.UpdateLayout();
            return new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(app.Window)!.Value);
        }

        async Task ChooseAsync(string code, string expected)
        {
            box.SelectedItem = Language.All.Single(l => l.Code == code);
            await TestApp.UntilAsync(() => app.VisibleTexts().Contains(expected));
        }
    }

    [AvaloniaFact]
    public void Arabic_dates_contain_no_direction_marks()
    {
        var culture = Language.All.Single(l => l.Code == "ar").Culture;
        Assert.DoesNotContain('\u200F', new DateTime(2026, 12, 24).ToString("d", culture));
    }

    /// <summary>If this fails after a text change, tools/build-fonts.py has to be run again.</summary>
    [AvaloniaFact]
    public void Bundled_fonts_contain_every_character()
    {
        foreach (var language in Language.All)
        {
            var typefaces = new[] { FontWeight.Normal, FontWeight.Bold }.Select(weight =>
                new[] { AppFonts.Inter, language.Font }.OfType<string>().Select(f =>
                {
                    Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(f, FontStyle.Normal, weight), out var glyphs));
                    Assert.Equal(f[(f.IndexOf('#', StringComparison.Ordinal) + 1)..], glyphs.FamilyName);
                    return glyphs;
                }).ToList()).ToList();
            var texts = Resources.Strings.ResourceManager.GetResourceSet(new CultureInfo(language.Code), true, true)!
                .Cast<DictionaryEntry>().Select(e => (string)e.Value!).Append(language.Name);
            var missing = texts.SelectMany(t => t.EnumerateRunes()).Distinct()
                .Where(r => r.Value is not ('\n' or 0x200F or 0x2066 or 0x2069) && !typefaces.All(fonts => fonts.Any(f => f.CharacterToGlyphMap.ContainsGlyph(r.Value)))).ToList();
            Assert.True(missing.Count == 0, $"{language.Code}: {string.Concat(missing)}");
        }
    }

    [AvaloniaFact]
    public async Task Profiles_can_be_renamed_merged_deleted_and_purged()
    {
        await using var app = await TestApp.StartAsync();
        var second = await app.Services.Profiles.CreateAsync("Anna");
        await app.Main.GoAsync(new ProfilesViewModel(app.Main));
        var page = app.Page<ProfilesViewModel>();
        Assert.All(page.Profiles, p => Assert.StartsWith("angelegt am", p.Detail, StringComparison.Ordinal));

        var item = page.Profiles.Single(p => p.Profile.Id == second.Id);
        item.EditCommand.Execute(null);
        app.Capture("profile-bearbeiten");
        item.NewName = "Bea";
        await item.RenameCommand.ExecuteAsync(null);
        item = page.Profiles.Single(p => p.Name == "Bea");
        item.MergeTarget = item.MergeTargets.Single();
        var merge = item.MergeCommand.ExecuteAsync(null);
        Assert.NotNull(app.Main.Confirm);
        app.Capture("rueckfrage");
        app.Main.Confirm.AcceptCommand.Execute(null);
        await merge;
        Assert.Single(page.Profiles);
        await page.Inactive.Single().RestoreCommand.ExecuteAsync(null);
        await page.Profiles.Single(p => p.Name == "Bea").DeleteCommand.ExecuteAsync(null);

        var purge = page.Inactive.Single().PurgeCommand.ExecuteAsync(null);
        app.Main.Confirm!.CancelCommand.Execute(null);
        await purge;
        Assert.Single(page.Inactive);
        purge = page.Inactive.Single().PurgeCommand.ExecuteAsync(null);
        app.Main.Confirm!.AcceptCommand.Execute(null);
        await purge;
        Assert.Empty(page.Inactive);
    }

    [AvaloniaFact]
    public async Task Match_with_a_guest_is_played_by_keyboard()
    {
        await using var app = await TestApp.StartAsync();
        await app.Main.GoAsync(new MatchSetupViewModel(app.Main));
        var setup = app.Page<MatchSetupViewModel>();
        setup.GuestName = "Gustav";
        setup.AddGuestCommand.Execute(null);
        setup.SetsType = setup.LegsType = MatchSetupViewModel.GoalTypes[0];
        setup.Sets = setup.Legs = 1;
        app.Capture("spiel-einrichten");
        await setup.StartCommand.ExecuteAsync(null);
        var play = app.Page<MatchPlayViewModel>();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("First to 1 Leg", play.Goal);
        Assert.False(play.ShowSets);

        await ThrowAsync(app, play, "t20", "t20", "t20");
        Assert.Equal("321", play.Players[0].Remaining);
        Assert.True(play.Players[1].IsCurrent);
        await ThrowAsync(app, play, "1", "0", "25");
        Assert.Equal("475", play.Players[1].Remaining);
        app.Window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        await TestApp.UntilAsync(() => play.Slots[0] == "1");
        await ThrowAsync(app, play, "b");
        Assert.Equal("450", play.Players[1].Remaining);
        await ThrowAsync(app, play, "t20", "t20", "t20", "20", "20", "20");
        Assert.Equal("T20   T19   D12", play.Hint);
        Assert.Equal(["60 390", "180 141", "51 450", "180 321"], play.History.Select(v => $"{v.Points} {v.Remaining}"));
        app.Capture("spiel");
        app.Capture("spiel-dunkel", ThemeVariant.Dark);
        await ThrowAsync(app, play, "t20", "t19", "d12");
        Assert.Equal("Anna gewinnt!", play.Winner);
        Assert.Equal("Doppel 100,0 % (1/1)", play.Players[0].Checkout);
        Assert.Equal("Doppel –", play.Players[1].Checkout);
        app.Capture("spiel-gewonnen");

        await play.CompleteCommand.ExecuteAsync(null);
        app.Page<MenuViewModel>();
        var history = await app.Services.Statistics.GetHistoryAsync(app.Main.Profile!.Id, new StatisticsFilter());
        Assert.Equal(SessionResult.Won, history.Single().Result);
        Assert.DoesNotContain("Gustav", string.Join(' ', history.Single().Opponents), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Open_statistics_follow_changes_made_elsewhere()
    {
        await using var app = await TestApp.StartAsync();
        await app.Page<MenuViewModel>().StatisticsCommand.ExecuteAsync(null);
        var page = app.Page<StatisticsViewModel>();
        page.Tab = 4;
        await TestApp.UntilAsync(() => page.IsEmpty);

        // The same way as calls from other devices, without involving the page.
        var match = await app.Services.Matches.CreateAsync(new X01Config(), [new(app.Main.Profile!.Id, null)]);
        await app.Services.Matches.ThrowAsync(match.SessionId, 0, "T20");
        await app.Services.Matches.AbortAsync(match.SessionId);
        await TestApp.UntilAsync(() => page.History.Count == 1);
        await app.Services.Statistics.DeleteSessionAsync(match.SessionId);
        await TestApp.UntilAsync(() => page.History.Count == 0 && page.IsEmpty);
    }

    [AvaloniaFact]
    public async Task Simulated_opponent_takes_its_turn()
    {
        MatchPlayViewModel.BotDelay = TimeSpan.FromMilliseconds(1);
        await using var app = await TestApp.StartAsync();
        await app.Main.GoAsync(new MatchSetupViewModel(app.Main));
        var setup = app.Page<MatchSetupViewModel>();
        setup.BotAverage = 65;
        setup.BotCheckout = 30;
        setup.AddBotCommand.Execute(null);
        Assert.Equal("Simulierter Gegner, Average 65, Doppelquote 30 %", setup.Players[1].Kind);
        app.Capture("spiel-einrichten-computer");
        await setup.StartCommand.ExecuteAsync(null);
        var play = app.Page<MatchPlayViewModel>();
        Assert.Equal("Computer (65)", play.Players[1].Name);
        await ThrowAsync(app, play, "t20", "t20", "20");
        await TestApp.UntilAsync(() => play.Players[0].IsCurrent);
        Assert.Equal(3, play.Players[1].Player.DartsInLeg);
        Assert.Equal("Computer (65)", play.History[0].Name);
        Assert.Equal(2, app.VisibleTexts().Count(t => t == "Computer (65)"));
        app.Capture("spiel-computer");

        // Undo leads back to the own last dart.
        app.Window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        await TestApp.UntilAsync(() => play.Slots[1] == "T20" && play.Slots[2] == "·");
        Assert.Equal("501", play.Players[1].Remaining);

        // The level is suggested again for the next match.
        await app.Main.GoAsync(new MatchSetupViewModel(app.Main));
        Assert.Equal((65, 30), (app.Page<MatchSetupViewModel>().BotAverage, app.Page<MatchSetupViewModel>().BotCheckout));
        Assert.EndsWith("Anna – Computer (65)", Assert.Single(app.Page<MatchSetupViewModel>().Active).Label);
    }

    [AvaloniaFact]
    public async Task Pad_clicks_count_and_an_interrupted_match_resumes()
    {
        await using var app = await TestApp.StartAsync();
        await app.Main.GoAsync(new MatchSetupViewModel(app.Main));
        await app.Page<MatchSetupViewModel>().StartCommand.ExecuteAsync(null);
        var play = app.Page<MatchPlayViewModel>();
        Click(app, "Triple");
        Click(app, "T20");
        await TestApp.UntilAsync(() => play.Slots[0] == "T20");
        Click(app, "Bull");
        await TestApp.UntilAsync(() => play.Slots[1] == "Bull");
        Assert.Equal("391", play.Players[0].Remaining);

        await app.Main.BackCommand.ExecuteAsync(null);
        var setup = app.Page<MatchSetupViewModel>();
        app.Capture("spiel-fortsetzen");
        await setup.Active.Single().ResumeCommand.ExecuteAsync(null);
        Assert.Equal("391", app.Page<MatchPlayViewModel>().Players[0].Remaining);

        var abort = app.Page<MatchPlayViewModel>().AbortCommand.ExecuteAsync(null);
        app.Main.Confirm!.AcceptCommand.Execute(null);
        await abort;
        app.Page<MenuViewModel>();
        Assert.Empty(await app.Services.Matches.ListActiveAsync(app.Main.Profile!.Id));
    }

    [AvaloniaTheory]
    [InlineData(ModeKeys.BoardSingles, "S1")]
    [InlineData(ModeKeys.BoardDoubles, "D1")]
    [InlineData(ModeKeys.BoardScoring, "T20")]
    [InlineData(ModeKeys.BoardCheckout, null)]
    [InlineData(ModeKeys.BoardLadder, null)]
    public async Task Board_training_runs(string mode, string? target)
    {
        await using var app = await TestApp.StartAsync();
        await app.Main.GoAsync(new BoardSetupViewModel(app.Main));
        var setup = app.Page<BoardSetupViewModel>();
        setup.Mode = setup.Modes.Single(m => m.Value == mode);
        await Task.Delay(50);
        setup.Visits = setup.Count = 1;
        app.Capture("uebung-einrichten-" + mode);
        await setup.StartCommand.ExecuteAsync(null);
        var play = app.Page<BoardPlayViewModel>();
        Dispatcher.UIThread.RunJobs();
        if (target is null)
        {
            // One score, one visit: three misses end the exercise.
            app.Capture("uebung-" + mode);
            foreach (var expected in new[] { 1, 2, 3 })
            {
                await PressAsync(app, "0");
                await TestApp.UntilAsync(() => play.Score.Contains($"Darts {expected}", StringComparison.Ordinal));
            }
        }
        else
        {
            Assert.Equal(target, play.Goal);
            app.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await TestApp.UntilAsync(() => play.Slots[0] == Texts.Darts(target) || play.Goal != target);
            app.Capture("uebung-" + mode);
        }

        if (play.IsFinished)
        {
            await play.CompleteCommand.ExecuteAsync(null);
            app.Page<BoardSetupViewModel>();
        }
    }

    [AvaloniaFact]
    public async Task Mental_remaining_counts_errors_and_pauses()
    {
        await using var app = await TestApp.StartAsync();
        await app.Main.GoAsync(new MentalSetupViewModel(app.Main));
        var setup = app.Page<MentalSetupViewModel>();
        setup.Tasks = 2;
        await setup.StartCommand.ExecuteAsync(null);
        var play = app.Page<MentalPlayViewModel>();
        app.Capture("rechnen");
        Assert.IsType<TextBox>(app.Window.FocusManager!.GetFocusedElement());

        app.Window.KeyTextInput("0");
        app.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await TestApp.UntilAsync(() => play.Feedback is not null);
        Assert.False(play.IsGoodFeedback);

        play.PauseCommand.Execute(null);
        Assert.False(play.IsRunning);
        play.PauseCommand.Execute(null);
        for (var i = 1; i <= 2; i++)
        {
            Assert.Equal($"Aufgabe {i} von 2", play.Progress);
            var rest = int.Parse(play.Prompt) - play.Darts.Sum(d => Dart.Parse(d).Value);
            play.Remaining = $"{rest}";
            await play.SubmitCommand.ExecuteAsync(null);
            Assert.True(play.IsGoodFeedback);
        }

        Assert.StartsWith("2 von 2 Aufgaben gelöst\nBeim ersten Versuch richtig: 50,0 %\nFehler: 1", play.Summary, StringComparison.Ordinal);
        app.Capture("rechnen-ergebnis");
    }

    [AvaloniaFact]
    public async Task Mental_checkout_accepts_any_valid_route()
    {
        await using var app = await TestApp.StartAsync();
        await app.Main.GoAsync(new MentalSetupViewModel(app.Main));
        var setup = app.Page<MentalSetupViewModel>();
        setup.Mode = setup.Modes[1];
        await TestApp.UntilAsync(() => setup.Max == 170);
        setup.Min = setup.Max = 40;
        setup.Tasks = 1;
        await setup.StartCommand.ExecuteAsync(null);
        var play = app.Page<MentalPlayViewModel>();
        Dispatcher.UIThread.RunJobs();
        await PressAsync(app, "2");
        await PressAsync(app, "0");
        app.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await PressAsync(app, "d");
        await PressAsync(app, "1");
        await PressAsync(app, "0");
        app.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(["20", "D10"], play.Route);
        app.Capture("checkout-finden");
        app.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await TestApp.UntilAsync(() => play.Summary is not null);
        Assert.True(play.IsGoodFeedback);
    }

    [AvaloniaFact]
    public async Task Time_limit_ends_the_run()
    {
        await using var app = await TestApp.StartAsync();
        var config = new MentalConfig { Tasks = 0, TimeLimitSeconds = 1 };
        var task = await app.Services.Mental.StartAsync(app.Main.Profile!.Id, ModeKeys.MentalRemaining, config);
        await app.Main.GoAsync(new MentalPlayViewModel(app.Main, ModeKeys.MentalRemaining, config, task));
        await TestApp.UntilAsync(() => app.Page<MentalPlayViewModel>().Summary is not null);
    }

    [AvaloniaFact]
    public async Task Statistics_show_played_sessions()
    {
        await using var app = await TestApp.StartAsync();
        await app.Main.GoAsync(new StatisticsViewModel(app.Main));
        Assert.True(app.Page<StatisticsViewModel>().IsEmpty);
        app.Capture("statistik-leer");
        await SampleData.FillAsync(app);
        await app.Main.GoAsync(new StatisticsViewModel(app.Main));
        var page = app.Page<StatisticsViewModel>();
        for (var tab = 0; tab < 5; tab++)
        {
            page.Tab = tab;
            await TestApp.UntilAsync(() => tab == 4 ? page.History.Count > 0 : page.Report is not null);
            await Task.Delay(100);
            app.Capture($"statistik-{tab}");
            Assert.False(page.IsEmpty);
        }

        page.Tab = 1;
        Assert.Equal("Letzte 20 Durchgänge", page.Period.Label);
        await TestApp.UntilAsync(() => page.Report?.Trends.Any(t => t.Trend.Points.All(p => p.At is not null)) == true);
        app.Capture("statistik-letzte");
        page.Opponents = StatisticsViewModel.OpponentList[2];
        await TestApp.UntilAsync(() => page.IsEmpty);
    }

    [AvaloniaFact]
    public async Task History_entry_is_deleted_after_confirmation()
    {
        await using var app = await TestApp.StartAsync();
        await SampleData.FillAsync(app);
        var ben = await app.Services.Profiles.CreateAsync("Ben");
        var match = await app.Services.Matches.CreateAsync(new X01Config(), [new NewPlayer(app.Main.Profile!.Id, null), new NewPlayer(ben.Id, null)]);
        await app.Services.Matches.ThrowAsync(match.SessionId, 0, "T20");
        await app.Services.Matches.AbortAsync(match.SessionId);
        await app.Main.GoAsync(new StatisticsViewModel(app.Main));
        var page = app.Page<StatisticsViewModel>();
        page.Tab = 4;
        await TestApp.UntilAsync(() => page.History.Count == 4);

        var item = page.History.Single(h => h.SessionId == match.SessionId);
        var delete = page.DeleteCommand.ExecuteAsync(item);
        Assert.Contains("Verlauf und den Statistiken von Ben", app.Main.Confirm!.Text, StringComparison.Ordinal);
        app.Capture("verlauf-loeschen");
        app.Main.Confirm.CancelCommand.Execute(null);
        await delete;
        Assert.Equal(4, page.History.Count);

        delete = page.DeleteCommand.ExecuteAsync(item);
        app.Main.Confirm!.AcceptCommand.Execute(null);
        await delete;
        await TestApp.UntilAsync(() => page.History.Count == 3);
        Assert.DoesNotContain(page.History, h => h.SessionId == match.SessionId);

        // A session without other profiles does not mention any.
        delete = page.DeleteCommand.ExecuteAsync(page.History[0]);
        Assert.DoesNotContain("\n", app.Main.Confirm!.Text, StringComparison.Ordinal);
        app.Main.Confirm.CancelCommand.Execute(null);
        await delete;
    }

    [AvaloniaTheory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(40, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    [InlineData(100, true)]
    public async Task Chart_draws_any_number_of_points(int count, bool single)
    {
        await using var app = await TestApp.StartAsync();
        var points = Enumerable.Range(0, count).Select(i => new TrendPoint(new DateOnly(2026, 1, 1).AddDays(single ? 0 : i * i), 45 + (10 * Math.Sin(i / 3.0)) + (i / 4.0), single ? new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero).AddMinutes(i) : null)).ToList();
        var item = new TrendItem("3-Dart-Average", new Trend("Average", MetricFormat.Decimal, points));
        app.Window.Content = new ReportView { DataContext = new ReportItem([], [item], []) };
        Dispatcher.UIThread.RunJobs();
        var chart = app.Window.GetVisualDescendants().OfType<TrendChart>().Single();
        app.Window.MouseMove(chart.TranslatePoint(new Point(chart.Bounds.Width / 2, 50), app.Window)!.Value);
        app.Capture($"diagramm-{count}-{single}");
        app.Capture($"diagramm-{count}-{single}-dunkel", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Two_apps_pair_and_sync_through_the_settings()
    {
        await using var host = await TestApp.StartAsync("Anna");
        await using var client = await TestApp.StartAsync("Anna mobil");
        await host.Main.GoAsync(new SettingsViewModel(host.Main));
        var hostPage = host.Page<SettingsViewModel>();
        hostPage.OwnPort = FreePort();
        await hostPage.ToggleHostCommand.ExecuteAsync(null);
        Assert.True(hostPage.IsHosting, host.Main.Message);
        hostPage.AddDeviceCommand.Execute(null);
        host.Capture("einstellungen-host");

        await client.Main.GoAsync(new SettingsViewModel(client.Main));
        var page = client.Page<SettingsViewModel>();
        page.HostAddress = "127.0.0.1";
        page.HostPort = hostPage.OwnPort;
        page.PairingCode = "0000-0000-0000-0000-0000";
        await page.PairCommand.ExecuteAsync(null);
        Assert.Contains("Kopplungscode", client.Main.Message, StringComparison.Ordinal);
        page.PairingCode = hostPage.OfferCode!;
        await page.PairCommand.ExecuteAsync(null);

        var profiles = client.Page<ProfilesViewModel>();
        Assert.NotNull(profiles.Hint);
        Assert.Equal(2, profiles.Profiles.Count);
        Assert.Equal(2, (await host.Services.Profiles.ListAsync()).Count);
        client.Capture("nach-dem-koppeln");
        await TestApp.UntilAsync(() => hostPage.HasDevices);

        await client.Main.GoAsync(new SettingsViewModel(client.Main));
        Assert.True(client.Page<SettingsViewModel>().IsPaired);
        client.Capture("einstellungen-gekoppelt");
        Assert.Equal(SyncState.Idle, client.Services.Sync.State);
    }

    [AvaloniaFact]
    public async Task Two_devices_show_and_control_the_same_match()
    {
        await using var host = await TestApp.StartAsync("Anna");
        await using var client = await TestApp.StartAsync("Ben");
        await host.Services.Host.StartAsync(FreePort());
        var offer = host.Services.Host.CreateOffer();
        await client.Services.Sync.PairAsync("127.0.0.1", offer.Port, offer.Code);
        await client.Main.GoAsync(new SettingsViewModel(client.Main));
        client.Capture("einstellungen-direkt");
        await client.Page<SettingsViewModel>().WorkOnHostCommand.ExecuteAsync(null);
        Assert.Null(client.Main.Message);
        Assert.Equal("Ben", client.Main.Profile!.Name);
        Assert.Contains(client.VisibleTexts(), t => t.StartsWith("Arbeitet auf ", StringComparison.Ordinal));
        client.Capture("menue-auf-host");

        // The match started on the host appears on the other device without reloading.
        await client.Main.GoAsync(new MatchSetupViewModel(client.Main));
        Assert.False(client.Page<MatchSetupViewModel>().HasActive);
        var ben = (await host.Services.Profiles.ListAsync()).Single(p => p.Name == "Ben");
        await host.Main.GoAsync(new MatchSetupViewModel(host.Main));
        var setup = host.Page<MatchSetupViewModel>();
        setup.ProfileToAdd = new Option<Guid>(ben.Id, ben.Name);
        setup.AddProfileCommand.Execute(null);
        await setup.StartCommand.ExecuteAsync(null);
        await TestApp.UntilAsync(() => client.Page<MatchSetupViewModel>().HasActive);
        await client.Page<MatchSetupViewModel>().Active.Single().ResumeCommand.ExecuteAsync(null);

        // Both can enter darts and take them back.
        var hostPlay = host.Page<MatchPlayViewModel>();
        var clientPlay = client.Page<MatchPlayViewModel>();
        await ThrowAsync(host, hostPlay, "t20", "t20", "t20");
        await TestApp.UntilAsync(() => clientPlay.Players[0].Remaining == "321" && clientPlay.Players[1].IsCurrent);
        await ThrowAsync(client, clientPlay, "20");
        await TestApp.UntilAsync(() => hostPlay.Slots[0] == "20");
        client.Capture("spiel-auf-host");
        host.Window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        await TestApp.UntilAsync(() => clientPlay.Slots[0] == "·");

        // An interruption is shown and catches up on its own.
        var port = offer.Port;
        await host.Services.Host.StopAsync();
        await TestApp.UntilAsync(() => client.Main.Connection is not null);
        client.Capture("verbindung-unterbrochen");
        await ThrowAsync(host, hostPlay, "t19");
        await host.Services.Host.StartAsync(port);
        await TestApp.UntilAsync(() => client.Main.Connection is null && clientPlay.Slots[0] == "T19");

        var abort = hostPlay.AbortCommand.ExecuteAsync(null);
        host.Main.Confirm!.AcceptCommand.Execute(null);
        await abort;
        await TestApp.UntilAsync(() => client.Main.Page is MenuViewModel && client.Main.Message is not null);
        Assert.Equal("Das Spiel wurde auf einem anderen Gerät beendet.", client.Main.Message);
        Assert.Null(host.Main.Message);

        // Back to the own data, which has the match by then.
        await client.Main.GoAsync(new SettingsViewModel(client.Main));
        client.Capture("einstellungen-auf-host");
        await client.Page<SettingsViewModel>().WorkHereCommand.ExecuteAsync(null);
        Assert.False(client.Services.Client.IsActive);
        Assert.Single(await client.Services.Statistics.GetHistoryAsync(ben.Id, new()));

        // Without the host, the app starts with its own data and says so.
        client.Services.Config.Update(c => c with { WorkOnHost = true });
        await host.Services.Host.StopAsync();
        await client.Main.StartAsync();
        Assert.Contains("ist nicht erreichbar", client.Main.Message, StringComparison.Ordinal);
        Assert.IsType<MenuViewModel>(client.Main.Page);
    }

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task ThrowAsync(TestApp app, MatchPlayViewModel play, params string[] darts)
    {
        foreach (var dart in darts)
        {
            var before = string.Join('|', play.Slots) + play.Players.Sum(p => p.Player.DartsInLeg) + play.History.Count;
            foreach (var key in dart)
            {
                await PressAsync(app, key.ToString());
            }

            if (dart is not ("b" or "0"))
            {
                app.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            }

            await TestApp.UntilAsync(() => before != string.Join('|', play.Slots) + play.Players.Sum(p => p.Player.DartsInLeg) + play.History.Count);
        }
    }

    private static Task PressAsync(TestApp app, string symbol)
    {
        var key = symbol[0] is >= '0' and <= '9' ? Enum.Parse<Key>("D" + symbol) : Enum.Parse<Key>(symbol, true);
        app.Window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, symbol);
        return Task.CompletedTask;
    }

    private static void Click(TestApp app, string label)
    {
        Dispatcher.UIThread.RunJobs();
        var button = app.Window.GetVisualDescendants().OfType<ContentControl>()
            .First(b => b is Button && b.IsEffectivelyVisible
                && (Equals(b.Content, label) || b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == label)));
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), app.Window)!.Value;
        app.Window.MouseDown(center, MouseButton.Left);
        app.Window.MouseUp(center, MouseButton.Left);
    }
}
