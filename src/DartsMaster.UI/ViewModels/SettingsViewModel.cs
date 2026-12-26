using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DartsMaster.Application;
using DartsMaster.Application.Net;
using DartsMaster.Application.Sync;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.ViewModels;

public sealed partial class DeviceItem(SettingsViewModel owner, PairedDevice device)
{
    public string Name { get; } = device.Name;

    public string Detail { get; } = device.LastSyncAt is { } at
        ? Texts.Format(Strings.Device_LastSync, device.Platform, at.LocalDateTime)
        : Texts.Format(Strings.Device_NeverSynced, device.Platform);

    [RelayCommand]
    private Task Remove() => owner.RemoveAsync(device);
}

public sealed partial class SettingsViewModel : PageViewModel
{
    [ObservableProperty]
    private Option<ThemeChoice> _theme = ThemeList[0];

    [ObservableProperty]
    private string _deviceName;

    [ObservableProperty]
    private string? _info;

    [ObservableProperty]
    private string _hostAddress = "";

    [ObservableProperty]
    private decimal _hostPort = ClientConfig.DefaultPort;

    [ObservableProperty]
    private string _pairingCode = "";

    [ObservableProperty]
    private bool _isPaired;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Client mode: the data is on the host, so there is nothing to sync or to back up here.</summary>
    public bool IsOnHost => Services.Client.IsActive;

    public string OnHostText => Texts.Format(Strings.Client_Active, Main.HostName);

    [ObservableProperty]
    private string? _syncStatus;

    [ObservableProperty]
    private string? _syncError;

    [ObservableProperty]
    private bool _isHosting;

    [ObservableProperty]
    private decimal _ownPort;

    [ObservableProperty]
    private string? _offerText;

    [ObservableProperty]
    private string? _offerCode;

    [ObservableProperty]
    private Bitmap? _offerQr;

    public SettingsViewModel(MainViewModel main)
        : base(main)
    {
        _deviceName = Services.Config.Current.DeviceName;
        _ownPort = Services.Config.Current.HostPort;
        Services.Sync.Changed += OnChanged;
        Services.Host.Changed += OnChanged;
    }

    public override string Title => Strings.Settings_Title;

    public static IReadOnlyList<Option<ThemeChoice>> ThemeList =>
    [
        new(ThemeChoice.System, Strings.Theme_System),
        new(ThemeChoice.Light, Strings.Theme_Light),
        new(ThemeChoice.Dark, Strings.Theme_Dark),
    ];

    public IReadOnlyList<Option<ThemeChoice>> Themes => ThemeList;

    public string DatabasePath => Services.Maintenance.DatabasePath;

    public string Version => Texts.Format(Strings.Settings_Version, Protocol.AppVersion);

    public ObservableCollection<DeviceItem> Devices { get; } = [];

    public bool HasDevices => Devices.Count > 0;

    public override async Task LoadAsync()
    {
        var theme = await Services.Settings.GetAsync<ThemeChoice>(SettingScope.Device, SettingKeys.Theme);
#pragma warning disable MVVMTK0034 // Loading should not immediately save the value again.
        _theme = ThemeList.First(o => o.Value == theme);
#pragma warning restore MVVMTK0034
        await RefreshAsync();
    }

    public override void Leave()
    {
        Services.Sync.Changed -= OnChanged;
        Services.Host.Changed -= OnChanged;
        SetQr(null);
    }

    internal async Task RemoveAsync(PairedDevice device)
    {
        if (await Main.ConfirmAsync(
            Texts.Format(Strings.Device_RemoveConfirm, device.Name), Strings.Device_RemoveAction))
        {
            await Main.TryAsync(() => Services.Host.RemoveDeviceAsync(device.Id));
        }
    }

    partial void OnThemeChanged(Option<ThemeChoice> value) => _ = Main.TryAsync(async () =>
    {
        Main.ApplyTheme?.Invoke(value.Value);
        await Services.Settings.SetAsync(SettingScope.Device, SettingKeys.Theme, value.Value);
    });

    // The events come from the network and therefore from other threads.
    private void OnChanged() => Dispatcher.UIThread.Post(() => _ = Main.TryAsync(RefreshAsync));

    private async Task RefreshAsync()
    {
        var devices = await Services.Host.ListDevicesAsync();
        Devices.Clear();
        foreach (var device in devices)
        {
            Devices.Add(new DeviceItem(this, device));
        }

        OnPropertyChanged(nameof(HasDevices));
        IsHosting = Services.Host.IsRunning;
        if (!IsHosting)
        {
            OfferCode = null;
            SetQr(null);
        }

        var host = Services.Sync.Host;
        IsPaired = host is not null;
        IsBusy = Services.Sync.State == SyncState.Running;
        SyncStatus = host is null ? null
            : IsBusy ? Strings.Sync_Running
            : host.LastSyncAt is { } at ? Texts.Format(Strings.Sync_Last, host.Name, host.Address, at.LocalDateTime)
            : Texts.Format(Strings.Sync_Never, host.Name, host.Address);
        SyncError = Services.Sync.LastError is { } error ? Texts.Error(error) : null;
    }

    private void SetQr(Bitmap? bitmap)
    {
        var old = OfferQr;
        OfferQr = bitmap;
        old?.Dispose();
    }

    [RelayCommand]
    private Task SaveDeviceName() => Main.TryAsync(() =>
    {
        var name = DeviceName.Trim();
        if (name.Length is > 0 and <= 50)
        {
            Services.Config.Update(c => c with { DeviceName = name });
            Info = Strings.Settings_Saved;
        }

        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task Backup() => Main.TryAsync(async () => Info = Texts.Format(Strings.Settings_BackupDone, Texts.Ltr(await Services.Maintenance.BackupAsync())));

    [RelayCommand]
    private Task ImportFile() => Main.TryAsync(async () =>
    {
        if (Main.PickFile is { } pick && await pick() is { } path)
        {
            var result = await Task.Run(() => Services.Sync.ImportFileAsync(path));
            Info = Texts.Format(Strings.Settings_Imported, result.Received);
        }
    });

    [RelayCommand]
    private Task Pair() => Main.TryAsync(async () =>
    {
        await Services.Sync.PairAsync(HostAddress, (int)HostPort, PairingCode);
        PairingCode = "";
        await SyncWithConfirmationAsync();
        if ((await Services.Profiles.ListAsync()).Count > 1)
        {
            await Main.GoAsync(new ProfilesViewModel(
                Main,
                showMergeHint: true));
        }
    });

    [RelayCommand]
    private Task Sync() => Main.TryAsync(SyncWithConfirmationAsync);

    [RelayCommand]
    private async Task Unpair()
    {
        if (await Main.ConfirmAsync(Strings.Sync_UnpairConfirm, Strings.Sync_UnpairAction))
        {
            Services.Sync.Unpair();
        }
    }

    [RelayCommand]
    private Task WorkOnHost() => Main.TryAsync(() => Main.SwitchAsync(true));

    [RelayCommand]
    private Task WorkHere() => Main.TryAsync(() => Main.SwitchAsync(false));

    [RelayCommand]
    private Task ToggleHost() => Main.TryAsync(async () =>
    {
        if (Services.Host.IsRunning)
        {
            await Services.Host.StopAsync();
        }
        else
        {
            await Services.Host.StartAsync((int)OwnPort);
        }

        Services.Config.Update(c => c with { HostEnabled = Services.Host.IsRunning, HostPort = (int)OwnPort });
        await RefreshAsync();
    });

    [RelayCommand]
    private void AddDevice()
    {
        var offer = Services.Host.CreateOffer();
        OfferCode = offer.Code;
        OfferText = Texts.Format(Strings.Host_Offer, string.Join(Strings.Host_Or, offer.Addresses), offer.Port, offer.ExpiresAt.LocalDateTime);
        using var stream = new MemoryStream(offer.QrPng);
        SetQr(new Bitmap(stream));
    }

    private async Task SyncWithConfirmationAsync()
    {
        SyncResult result;
        try
        {
            result = await Task.Run(() => Services.Sync.SyncAsync());
        }
        catch (AppException e) when (e.Error == AppError.ClockSkew)
        {
            if (!await Main.ConfirmAsync(Texts.Error(e)!, Strings.Sync_Anyway))
            {
                return;
            }

            result = await Task.Run(() => Services.Sync.SyncAsync(ignoreClockSkew: true));
        }

        Info = Texts.Format(Strings.Sync_Result, result.Received, result.Sent);
    }
}
