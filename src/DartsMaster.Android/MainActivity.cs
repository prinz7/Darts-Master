using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DartsMaster.UI;

namespace DartsMaster.Android;

[Activity(
    Label = "Darts-Master",
    Theme = "@style/AppTheme",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize
        | ConfigChanges.ScreenLayout | ConfigChanges.UiMode | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Density)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "dartsmaster", DataHost = "pair")]
public sealed class MainActivity : AvaloniaMainActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Darts are thrown between two inputs, so the screen should not switch off.
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        if ((Avalonia.Application.Current as App)?.Main is { } main)
        {
            main.ScanCode = () => ScannerActivity.ScanAsync(this);
        }

        if (savedInstanceState is null)
        {
            Open(Intent);
        }
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Open(intent);
    }

    protected override void OnRestart()
    {
        base.OnRestart();
        MainApplication.Composition?.SyncInBackground();
    }

    /// <summary>
    /// Avalonia arranges changes made while the app is covered with a height of zero and
    /// does not correct this afterwards, so everything is arranged again on return.
    /// </summary>
    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus && Content is Control content && TopLevel.GetTopLevel(content) is { } top)
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    foreach (var control in top.GetSelfAndVisualDescendants().OfType<Layoutable>())
                    {
                        control.InvalidateMeasure();
                        control.InvalidateArrange();
                    }
                },
                DispatcherPriority.Background);
        }
    }

    private static void Open(Intent? intent)
    {
        // An intent from the list of recent apps was already handled earlier.
        if (intent is { Action: Intent.ActionView, DataString: { } link } && !intent.Flags.HasFlag(ActivityFlags.LaunchedFromHistory))
        {
            _ = (Avalonia.Application.Current as App)?.Main?.OpenLinkAsync(link);
        }
    }
}
