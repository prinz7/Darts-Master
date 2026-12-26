using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DartsMaster.UI.Resources;
using DartsMaster.UI.ViewModels;

namespace DartsMaster.UI.Views;

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Darts-Master";
        Width = 1100;
        Height = 820;
        MinWidth = 640;
        MinHeight = 480;
        Content = new MainView();
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel main)
        {
            main.PickFile = PickFileAsync;
        }
    }

    private async Task<string?> PickFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Pick_Title,
            FileTypeFilter = [new FilePickerFileType(Strings.Pick_Type) { Patterns = ["*.db"] }, FilePickerFileTypes.All],
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }
}

/// <summary>Message shown when the database cannot be opened.</summary>
public sealed class StartErrorWindow : Window
{
    public StartErrorWindow(string text)
    {
        Title = "Darts-Master";
        SizeToContent = SizeToContent.Height;
        Width = 520;
        CanResize = false;
        FlowDirection = Texts.Language.FlowDirection;
        FontFamily = Texts.Language.FontFamily;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var close = new Button { Content = Strings.Main_Ok, HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true };
        close.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(24),
            Spacing = 16,
            Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, close },
        };
    }
}
