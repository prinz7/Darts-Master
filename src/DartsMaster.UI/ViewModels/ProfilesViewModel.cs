using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DartsMaster.Application;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.ViewModels;

public sealed partial class ProfileItem(ProfilesViewModel owner, ProfileDto profile, bool showDate) : ObservableObject
{
    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private string _newName = profile.Name;

    [ObservableProperty]
    private Option<Guid>? _mergeTarget;

    public ProfileDto Profile { get; } = profile;

    public string Name => Profile.Name;

    /// <summary>The creation date distinguishes profiles with the same name.</summary>
    public string? Detail => Profile.MergedInto is not null ? Strings.Profile_Merged
        : Profile.IsDeleted ? Strings.Profile_Deleted
        : showDate ? Texts.Format(Strings.Profile_Created, Profile.CreatedAt.LocalDateTime) : null;

    public IReadOnlyList<Option<Guid>> MergeTargets { get; set; } = [];

    public bool CanMerge => MergeTargets.Count > 0;

    [RelayCommand]
    private Task Open() => owner.Main.TryAsync(() => owner.Main.OpenProfileAsync(Profile));

    [RelayCommand]
    private void Edit() => IsEditing = !IsEditing;

    [RelayCommand]
    private Task Rename() => owner.ChangeAsync(s => s.RenameAsync(Profile.Id, NewName));

    [RelayCommand]
    private Task Delete() => owner.ChangeAsync(s => s.DeleteAsync(Profile.Id));

    [RelayCommand]
    private Task Restore() => owner.ChangeAsync(s => s.RestoreAsync(Profile.Id));

    [RelayCommand]
    private async Task Purge()
    {
        if (await owner.Main.ConfirmAsync(
            Texts.Format(Strings.Profile_PurgeConfirm, Name),
            Strings.Profile_PurgeAction))
        {
            await owner.ChangeAsync(s => s.PurgeAsync(Profile.Id));
        }
    }

    [RelayCommand]
    private async Task Merge()
    {
        if (MergeTarget is { } target && await owner.Main.ConfirmAsync(
            Texts.Format(Strings.Profile_MergeConfirm, Name, target.Label),
            Strings.Profile_MergeAction))
        {
            await owner.ChangeAsync(s => s.MergeAsync(Profile.Id, target.Value));
        }
    }
}

public sealed partial class ProfilesViewModel(MainViewModel main, bool showMergeHint = false) : PageViewModel(main)
{
    [ObservableProperty]
    private string _newName = "";

    [ObservableProperty]
    private bool _hasInactive;

    public override string Title => Strings.Profiles_Title;

    public override bool CanGoBack => Main.HasProfile;

    public override Func<PageViewModel> Recreate => () => new ProfilesViewModel(Main, showMergeHint) { NewName = NewName };

    public string? Hint { get; } = showMergeHint ? Strings.Profiles_MergeHint : null;

    /// <summary>Someone who already has a profile on another device does not need a new one.</summary>
    public bool OffersPairing => Main.ScanCode is not null && !Main.HasProfile && Services.Sync.Host is null;

    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    public ObservableCollection<ProfileItem> Inactive { get; } = [];

    public override async Task LoadAsync()
    {
        var active = await Services.Profiles.ListAsync();
        var duplicates = active.GroupBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        Profiles.Clear();
        foreach (var profile in active)
        {
            Profiles.Add(new ProfileItem(this, profile, duplicates.Contains(profile.Name))
            {
                MergeTargets = [.. active.Where(p => p.Id != profile.Id).Select(p => new Option<Guid>(p.Id, duplicates.Contains(p.Name) ? Texts.Format("{0} ({1:g})", p.Name, p.CreatedAt.LocalDateTime) : p.Name))],
            });
        }

        Inactive.Clear();
        foreach (var profile in await Services.Profiles.ListInactiveAsync())
        {
            Inactive.Add(new ProfileItem(this, profile, false));
        }

        HasInactive = Inactive.Count > 0;
        if (Main.Profile is { } current)
        {
            Main.Profile = active.FirstOrDefault(p => p.Id == current.Id);
            OnPropertyChanged(nameof(CanGoBack));
        }
    }

    internal Task ChangeAsync(Func<IProfileService, Task> change) => Main.TryAsync(async () =>
    {
        await change(Services.Profiles);
        await LoadAsync();
    });

    [RelayCommand]
    private Task Scan() => Main.ScanAsync();

    [RelayCommand]
    private Task Create() => Main.TryAsync(async () => await Main.OpenProfileAsync(await Services.Profiles.CreateAsync(NewName)));
}
