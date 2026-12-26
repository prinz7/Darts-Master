using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window?.RemoveHandler(KeyDownEvent, OnPreviewKeyDown);
        _window = null;
        base.OnDetachedFromVisualTree(e);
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
