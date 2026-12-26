using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DartsMaster.UI.ViewModels;

namespace DartsMaster.UI.Views;

public partial class MentalPlayView : UserControl
{
    private MentalPlayViewModel? _model;

    public MentalPlayView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
        {
            _model.FocusRequested -= FocusInput;
        }

        _model = DataContext as MentalPlayViewModel;
        if (_model is not null)
        {
            _model.FocusRequested += FocusInput;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FocusInput();
    }

    private void FocusInput() => Dispatcher.UIThread.Post(() =>
    {
        if (_model is { IsRemaining: true })
        {
            (_model.AsksSum ? SumBox : RemainingBox).Focus();
        }
    });
}
