using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DartsMaster.UI.Resources;
using DartsMaster.UI.ViewModels;

namespace DartsMaster.UI.Views;

public partial class MainView : UserControl
{
    private TopLevel? _window;

    public MainView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Without focus, keys go to the window rather than to this control, so listen there.
        _window = TopLevel.GetTopLevel(this);
        _window?.AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        _window?.BackRequested += OnBackRequested;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window?.RemoveHandler(KeyDownEvent, OnPreviewKeyDown);
        _window?.BackRequested -= OnBackRequested;
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel main)
        {
            main.PickFile = PickFileAsync;
        }
    }

    /// <summary>Back button or gesture of the system. In the main menu it leaves the app.</summary>
    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel main)
        {
            return;
        }

        if (main.Confirm is { } confirm)
        {
            confirm.CancelCommand.Execute(null);
            e.Handled = true;
        }
        else if (main.Page is { CanGoBack: true })
        {
            main.BackCommand.Execute(null);
            e.Handled = true;
        }
    }

    private async Task<string?> PickFileAsync()
    {
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Pick_Title,
            FileTypeFilter = OperatingSystem.IsAndroid()
                ? [FilePickerFileTypes.All]
                : [new FilePickerFileType(Strings.Pick_Type) { Patterns = ["*.db"] }, FilePickerFileTypes.All],
        });
        if (files.Count == 0)
        {
            return null;
        }

        if (files[0].TryGetLocalPath() is { } path)
        {
            return path;
        }

        // Android only provides the content. The copy is replaced by the next one.
        var copy = Path.Combine(Path.GetTempPath(), "import.db");
        await using var source = await files[0].OpenReadAsync();
        await using var target = File.Create(copy);
        await source.CopyToAsync(target);
        return copy;
    }

    /// <summary>Passes keys to the page before a focused button consumes them.</summary>
    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel { Confirm: null, Page: { } page } || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift))
        {
            return;
        }

        // In text boxes everything belongs to the box; only Enter submits.
        var isText = e.Source is TextBox;
        if (!isText || e.Key == Key.Enter)
        {
            e.Handled = page.OnKey(e.Key, isText ? null : e.KeySymbol);
        }
    }
}
