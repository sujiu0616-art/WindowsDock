using System.Windows;
using System.Windows.Controls;
using WindowsDock.Core;

namespace WindowsDock.UI;

/// <summary>Ask once when a dropped link has no identifiable browser source.</summary>
internal sealed class WebBrowserChoiceWindow : Window
{
    string? _choice;

    WebBrowserChoiceWindow()
    {
        Title = Loc.T("Choose browser");
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var body = new StackPanel { Margin = new Thickness(20) };
        body.Children.Add(new TextBlock
        {
            Text = Loc.T("The source browser could not be identified. Choose a browser for this web app."),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        });
        foreach (var (key, label) in new[] { ("edge", "Microsoft Edge"), ("chrome", "Google Chrome"), ("firefox", "Mozilla Firefox"), ("brave", "Brave") })
        {
            if (WebApps.FindBrowserByName(key) is null) continue;
            var button = new Button { Content = label, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8) };
            button.Click += (_, _) => { _choice = key; DialogResult = true; };
            body.Children.Add(button);
        }
        var cancel = new Button { Content = Loc.T("Cancel"), IsCancel = true, Padding = new Thickness(12, 8, 12, 8) };
        body.Children.Add(cancel);
        Content = body;
    }

    public static string? Choose()
    {
        var dialog = new WebBrowserChoiceWindow();
        return dialog.ShowDialog() == true ? dialog._choice : null;
    }
}
