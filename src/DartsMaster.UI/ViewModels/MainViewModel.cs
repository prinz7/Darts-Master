using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DartsMaster.Application;
using DartsMaster.Application.Net;
using DartsMaster.Application.Sync;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.ViewModels;

/// <summary>A page of the app.</summary>
public abstract partial class PageViewModel(MainViewModel main) : ObservableObject
{
    public MainViewModel Main { get; } = main;

    public abstract string Title { get; }

    /// <summary>Whether a back button is shown at the top.</summary>
    public virtual bool CanGoBack => true;

    /// <summary>
    /// Builds the page again in another language. Only pages without unsaved
    /// state provide this, and only they offer the language selection.
    /// </summary>
    public virtual Func<PageViewModel>? Recreate => null;

    public bool CanChooseLanguage => Recreate is not null;

    protected DartsServices Services => Main.Services;

    protected Guid ProfileId => Main.Profile!.Id;

    public virtual Task LoadAsync() => Task.CompletedTask;

    public virtual Task GoBackAsync() => Main.ShowMenuAsync();

    /// <summary>Called when leaving the page, to release timers and events.</summary>
    public virtual void Leave()
    {
    }

    /// <summary>Key press outside of text boxes. Returns true if it was handled.</summary>
    public virtual bool OnKey(Key key, string? symbol) => false;
}

public sealed partial class ConfirmViewModel(string text, string action, Action<bool> done) : ObservableObject
{
    public string Text { get; } = text;

    public string Action { get; } = action;

    public string CancelText { get; } = Strings.Main_Cancel;

    [RelayCommand]
    private void Accept() => done(true);

    [RelayCommand]
    private void Cancel() => done(false);
}

/// <summary>Shell of the app: active profile, navigation, error messages and confirmations.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly DartsServices _local;
    private Task _start = Task.CompletedTask;

    [ObservableProperty]
    private PageViewModel? _page;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProfile))]
    private ProfileDto? _profile;

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    private Language _language = Texts.Language;

    [ObservableProperty]
    private ConfirmViewModel? _confirm;

    /// <summary>State of the connection to the host while it needs attention.</summary>
    [ObservableProperty]
    private string? _connection;

    public MainViewModel(DartsServices services)
    {
        _local = services;
        Services = services;
        services.Client.Changed += () => Dispatcher.UIThread.Post(ShowConnection);
    }

    /// <summary>Works on this device or, in client mode, on the host.</summary>
    public DartsServices Services { get; private set; }

    public string HostName => Services.Config.Current.Remote?.Name ?? "";

    public IReadOnlyList<Language> Languages => Language.All;

    /// <summary>Right to left for Arabic.</summary>
    public FlowDirection FlowDirection => Texts.Language.FlowDirection;

    public FontFamily FontFamily => Texts.Language.FontFamily;

    public string BackText => Strings.Main_Back;

    public string LanguageText => Strings.Main_Language;

    public bool HasProfile => Profile is not null;

    /// <summary>Closes the app. Set by the startup program.</summary>
    public Action? Exit { get; set; }

    /// <summary>Asks for a file. Set by the window.</summary>
    public Func<Task<string?>>? PickFile { get; set; }

    /// <summary>Switches between light, dark and the system default. Set by the app.</summary>
    public Action<ThemeChoice>? ApplyTheme { get; set; }

    /// <summary>Scans a QR code and returns its text, or null if cancelled. Only set on devices with a camera scanner.</summary>
    public Func<Task<string?>>? ScanCode { get; set; }

    public Task StartAsync() => _start = TryAsync(async () =>
    {
        ApplyTheme?.Invoke(await Services.Settings.GetAsync<ThemeChoice>(SettingScope.Device, SettingKeys.Theme));
        var problem = Services.Config.Current is { WorkOnHost: true, Remote: not null } ? await TryConnectAsync() : null;
        await OpenLastAsync();
        Message = problem;
    });

    /// <summary>Pairs with the host whose QR code is scanned.</summary>
    public Task ScanAsync() => TryAsync(async () =>
    {
        if (ScanCode is { } scan && await scan() is { } text)
        {
            await PairAsync(PairingLink.TryParse(text, out var link) ? link : throw new AppException(AppError.PairingCodeInvalid));
        }
    });

    /// <summary>
    /// Opens a pairing link from another app, usually the camera. Any app or web page
    /// can do this, so nothing happens without confirmation.
    /// </summary>
    public async Task OpenLinkAsync(string text)
    {
        await _start;
        await TryAsync(async () =>
        {
            var link = PairingLink.TryParse(text, out var parsed) ? parsed : throw new AppException(AppError.PairingCodeInvalid);
            if (Confirm is null && await ConfirmAsync(Texts.Format(Strings.Sync_PairConfirm, string.Join(", ", link.Addresses)), Strings.Sync_Pair))
            {
                await PairAsync(link);
            }
        });
    }

    /// <summary>First sync after pairing. Several profiles may belong to the same person, so they are shown afterwards.</summary>
    public async Task<SyncResult?> FinishPairingAsync()
    {
        var result = await SyncAsync();
        if (Profile is null || (await Services.Profiles.ListAsync()).Count > 1)
        {
            await GoAsync(new ProfilesViewModel(this, showMergeHint: Profile is not null));
        }

        return result;
    }

    /// <summary>Syncs and asks first if the clocks differ. Returns null if cancelled.</summary>
    public async Task<SyncResult?> SyncAsync()
    {
        try
        {
            return await Task.Run(() => Services.Sync.SyncAsync());
        }
        catch (AppException e) when (e.Error == AppError.ClockSkew)
        {
            return await ConfirmAsync(Texts.Error(e)!, Strings.Sync_Anyway)
                ? await Task.Run(() => Services.Sync.SyncAsync(ignoreClockSkew: true))
                : null;
        }
    }

    private async Task PairAsync(PairingLink link)
    {
        if (Services.Client.IsActive)
        {
            await SwitchAsync(false);
        }

        Connection = Strings.Sync_Running;
        try
        {
            await Task.Run(() => PairWithAnyAsync(link));
            await FinishPairingAsync();
        }
        finally
        {
            ShowConnection();
        }
    }

    /// <summary>A host can have several addresses, not all of which are reachable from here.</summary>
    private async Task PairWithAnyAsync(PairingLink link)
    {
        foreach (var address in link.Addresses)
        {
            try
            {
                await _local.Sync.PairAsync(address, link.Port, link.Code);
                return;
            }
            catch (AppException e) when (e.Error == AppError.HostUnreachable && address != link.Addresses[^1])
            {
            }
        }
    }

    /// <summary>Switches between the data of this device and client mode.</summary>
    public async Task SwitchAsync(bool toHost)
    {
        if (toHost)
        {
            await ConnectAsync();
        }
        else
        {
            Services = _local;
            await Task.Run(_local.Client.DisconnectAsync);
        }

        await OpenLastAsync();
    }

    /// <summary>At startup the app remains usable without the host. Returns the reason if it does.</summary>
    private async Task<string?> TryConnectAsync()
    {
        try
        {
            await ConnectAsync();
            return null;
        }
        catch (AppException e)
        {
            return e.Error == AppError.HostUnreachable ? Texts.Format(Strings.Client_Offline, HostName) : Texts.Error(e);
        }
    }

    private async Task ConnectAsync()
    {
        Connection = Strings.Sync_Running;
        try
        {
            Services = await Task.Run(() => _local.Client.ConnectAsync(_local));
        }
        finally
        {
            ShowConnection();
        }
    }

    private void ShowConnection() =>
        Connection = _local.Client is { IsActive: true, IsConnected: false } ? Texts.Format(Strings.Client_Lost, HostName) : null;

    /// <summary>Opens the active profile again or the last one, otherwise the profile selection.</summary>
    private async Task OpenLastAsync()
    {
        var current = Profile is null ? null : (await Services.Profiles.ListAsync()).FirstOrDefault(p => p.Id == Profile.Id);
        current ??= await Services.Profiles.GetLastAsync();
        if (current is not null)
        {
            await OpenProfileAsync(current);
        }
        else
        {
            Profile = null;
            await GoAsync(new ProfilesViewModel(this));
        }
    }

    public async Task OpenProfileAsync(ProfileDto profile)
    {
        await Services.Profiles.SetLastAsync(profile.Id);
        Profile = profile;
        await GoAsync(new MenuViewModel(this));
    }

    /// <summary>Shows the main menu, or the profile selection if the profile has been deleted or merged in the meantime.</summary>
    public async Task ShowMenuAsync()
    {
        Profile = Profile is null ? null : (await Services.Profiles.ListAsync()).FirstOrDefault(p => p.Id == Profile.Id);
        await GoAsync(Profile is null ? new ProfilesViewModel(this) : new MenuViewModel(this));
    }

    public async Task GoAsync(PageViewModel page)
    {
        await page.LoadAsync();
        Page?.Leave();
        Message = null;
        Page = page;
    }

    /// <summary>Runs an action and shows expected errors as a message.</summary>
    public async Task<bool> TryAsync(Func<Task> action)
    {
        try
        {
            Message = null;
            await action();
            return true;
        }
        catch (Exception e) when (Texts.Error(e) is { } text)
        {
            Message = text;
            return false;
        }
    }

    public async Task<bool> ConfirmAsync(string text, string action)
    {
        var result = new TaskCompletionSource<bool>();
        Confirm = new ConfirmViewModel(text, action, result.SetResult);
        try
        {
            return await result.Task;
        }
        finally
        {
            Confirm = null;
        }
    }

    partial void OnLanguageChanged(Language value) => _ = TryAsync(() => ChangeLanguageAsync(value));

    private async Task ChangeLanguageAsync(Language language)
    {
        Texts.Use(language);
        Services.Config.Update(c => c with { Language = language.Code });
        OnPropertyChanged(nameof(FlowDirection));
        OnPropertyChanged(nameof(FontFamily));
        OnPropertyChanged(nameof(BackText));
        OnPropertyChanged(nameof(LanguageText));
        var old = Page;
        if (old?.Recreate?.Invoke() is not { } page)
        {
            return;
        }

        await page.LoadAsync();
        if (Page == old)
        {
            // Without the detour, the view would be kept for a page of the same type, along with its old texts.
            old.Leave();
            Page = null;
            Page = page;
        }
    }

    [RelayCommand]
    private Task Back() => TryAsync(() => Page!.GoBackAsync());

    [RelayCommand]
    private void DismissMessage() => Message = null;
}

public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

public static class SettingKeys
{
    public const string Theme = "ui.theme";
    public const string Setup = "setup.";
    public const string Bot = "setup.bot";
}

public sealed partial class MenuViewModel(MainViewModel main) : PageViewModel(main)
{
    public override string Title => Strings.Menu_Title;

    public override Func<PageViewModel> Recreate => () => new MenuViewModel(Main);

    public override bool CanGoBack => false;

    [ObservableProperty]
    private string? _playHint;

    public static string Version => Protocol.AppVersion;

    public string? HostHint => Services.Client.IsActive ? Texts.Format(Strings.Client_Menu, Main.HostName) : null;

    public override async Task LoadAsync()
    {
        var open = await Services.Matches.ListActiveAsync(ProfileId);
        PlayHint = open.Count == 0 ? Strings.Menu_PlayHint : Strings.Menu_PlayResume;
    }

    [RelayCommand]
    private Task Play() => Open(new MatchSetupViewModel(Main));

    [RelayCommand]
    private Task Board() => Open(new BoardSetupViewModel(Main));

    [RelayCommand]
    private Task Mental() => Open(new MentalSetupViewModel(Main));

    [RelayCommand]
    private Task Statistics() => Open(new StatisticsViewModel(Main));

    [RelayCommand]
    private Task Settings() => Open(new SettingsViewModel(Main));

    [RelayCommand]
    private Task Profiles() => Open(new ProfilesViewModel(Main));

    /// <summary>On Android, apps are not closed by a button.</summary>
    public bool CanExit => Main.Exit is not null;

    [RelayCommand]
    private void Exit() => Main.Exit?.Invoke();

    private Task Open(PageViewModel page) => Main.TryAsync(() => Main.GoAsync(page));
}
