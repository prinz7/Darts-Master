using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.Views;

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Darts-Master";
        Width = 1100;
        Height = 820;
        MinWidth = 360;
        MinHeight = 480;
        Content = new MainView();
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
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

/// <summary>The same message on devices without windows.</summary>
public sealed class StartErrorView : UserControl
{
    public StartErrorView(string text)
    {
        FlowDirection = Texts.Language.FlowDirection;
        FontFamily = Texts.Language.FontFamily;
        Content = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(24),
        };
    }
}
