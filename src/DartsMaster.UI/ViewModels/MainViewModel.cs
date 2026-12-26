using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DartsMaster.Application;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.ViewModels;

/// <summary>A page of the app.</summary>
public abstract partial class PageViewModel(MainViewModel main) : ObservableObject
{
    public MainViewModel Main { get; } = main;

    public abstract string Title { get; }

    /// <summary>Whether a back button is shown at the top.</summary>
    public virtual bool CanGoBack => true;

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

    [RelayCommand]
    private void Accept() => done(true);

    [RelayCommand]
    private void Cancel() => done(false);
}

/// <summary>Shell of the app: active profile, navigation, error messages and confirmations.</summary>
public sealed partial class MainViewModel(DartsServices services) : ObservableObject
{
    [ObservableProperty]
    private PageViewModel? _page;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProfile))]
    private ProfileDto? _profile;

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    private ConfirmViewModel? _confirm;

    public DartsServices Services { get; } = services;

    public bool HasProfile => Profile is not null;

    /// <summary>Closes the app. Set by the startup program.</summary>
    public Action? Exit { get; set; }

    /// <summary>Asks for a file. Set by the window.</summary>
    public Func<Task<string?>>? PickFile { get; set; }

    /// <summary>Switches between light, dark and the system default. Set by the app.</summary>
    public Action<ThemeChoice>? ApplyTheme { get; set; }

    public Task StartAsync() => TryAsync(async () =>
    {
        ApplyTheme?.Invoke(await Services.Settings.GetAsync<ThemeChoice>(SettingScope.Device, SettingKeys.Theme));
        if (await Services.Profiles.GetLastAsync() is { } last)
        {
            await OpenProfileAsync(last);
        }
        else
        {
            await GoAsync(new ProfilesViewModel(this));
        }
    });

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
}

public sealed partial class MenuViewModel(MainViewModel main) : PageViewModel(main)
{
    public override string Title => Strings.Menu_Title;

    public override bool CanGoBack => false;

    [ObservableProperty]
    private string? _playHint;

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

    [RelayCommand]
    private void Exit() => Main.Exit?.Invoke();

    private Task Open(PageViewModel page) => Main.TryAsync(() => Main.GoAsync(page));
}
