using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WindowsDock.Core;

namespace WindowsDock.UI;

internal enum WelcomeHighlight { None, DockApp, Launchpad }

/// <summary>A short, dismissible introduction to the Dock and Launchpad.</summary>
internal sealed class WelcomeTourWindow : Window
{
    readonly UiTheme _theme = new(Theme.IsDark);
    readonly Action<WelcomeHighlight> _highlight;
    readonly Action<bool> _openAddDialog;
    readonly Grid _root = new();
    readonly StackPanel _content = new();
    int _step;
    bool _closed;
    IntPtr _handle;

    public WelcomeTourWindow(Action<WelcomeHighlight> highlight, Action<bool> openAddDialog)
    {
        _highlight = highlight;
        _openAddDialog = openAddDialog;
        Title = Loc.T("Welcome tour");
        Width = 570;
        SizeToContent = SizeToContent.Height;
        MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height - 32);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Typo.Ui;
        Typo.Crisp(this);

        _root.Children.Add(new SquircleShadow(18, 18, 13, 3, _theme.Dark ? .72 : .30));
        var plate = new SquircleSurface
        {
            Margin = new Thickness(18), Radius = 18, Background = _theme.Surface,
            BorderBrush = _theme.Divider, BorderThickness = new Thickness(1),
            Padding = new Thickness(26, 24, 26, 24),
            Child = new ScrollViewer
            {
                Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
            }
        };
        _root.Children.Add(plate);
        Content = _root;
        RenderStep();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        WindowRules.RegisterOwnAppWindow(_handle);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _highlight(WelcomeHighlight.None);
        if (_handle != IntPtr.Zero) WindowRules.UnregisterOwnAppWindow(_handle);
        base.OnClosed(e);
    }

    TextBlock Text(string value, double size, Brush brush, FontWeight weight, double lineHeight = 0)
    {
        var block = new TextBlock
        {
            Text = value, FontSize = size, FontWeight = weight, Foreground = brush,
            TextWrapping = TextWrapping.Wrap
        };
        if (lineHeight > 0) block.LineHeight = lineHeight;
        Typo.Crisp(block);
        return block;
    }

    SquircleButton Button(string label, Action action, bool primary = false, bool quiet = false)
    {
        var normal = primary ? _theme.Accent : quiet ? Brushes.Transparent : _theme.Field;
        var button = new SquircleButton(_theme)
        {
            Radius = 10, Padding = new Thickness(15, 9, 15, 9),
            Background = normal, NormalBackground = normal,
            HoverBackground = primary ? _theme.AccentHover : _theme.FieldHover,
            PressedBackground = primary ? _theme.AccentPressed : _theme.FieldPressed,
            FocusRingBrush = primary ? _theme.FocusRing : _theme.Accent,
            Child = Text(label, 14, primary ? _theme.AccentText : _theme.Text, FontWeights.SemiBold)
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    void RenderStep()
    {
        _highlight(_step switch
        {
            1 => WelcomeHighlight.DockApp,
            2 => WelcomeHighlight.Launchpad,
            _ => WelcomeHighlight.None
        });
        _content.Children.Clear();
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var eyebrow = Text(Loc.T("Windows dock"), 13, _theme.Accent, FontWeights.SemiBold);
        eyebrow.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(eyebrow);
        var close = Button("×", Close, quiet: true);
        AutomationProperties.SetName(close, Loc.T("Close"));
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        _content.Children.Add(header);

        string[] titles = ["Welcome to Windows dock", "Style a Dock icon", "Add local apps", "Add web apps", "Recommended layout"];
        string[] descriptions =
        [
            "Personalize your Dock and add apps or websites to Launchpad. You can revisit this tour in Settings.",
            "Right-click a Dock app, then open Options → Icon style. Choose the default, a white or dark plate, fill, or the original icon. The style also applies in Launchpad.",
            "Open Settings → Launchpad → Add app to Launchpad. Choose a .exe or .lnk and enable the Dock switch to pin it to both. You can also right-click an app in Launchpad and choose Add to Dock.",
            "Open Add app to Launchpad, choose Web app, and enter a name and URL. Enable the Dock switch to add it to both. A web app in Launchpad can also be right-clicked and added to the Dock.",
            "For the best experience, try these settings. Windows taskbar options appear on supported Windows builds."
        ];
        var visual = new SquircleSurface
        {
            Radius = 16, Background = _theme.Card, BorderBrush = _theme.Divider,
            BorderThickness = new Thickness(1), Padding = new Thickness(16, 14, 14, 14),
            Margin = new Thickness(0, 18, 0, 20)
        };
        var illustration = new StackPanel();
        var caption = Text(Loc.T("Step {0} of {1}", _step + 1, titles.Length), 13, _theme.Muted, FontWeights.SemiBold);
        illustration.Children.Add(caption);
        var preview = BuildPreview();
        var previewPlate = new SquircleSurface
        {
            Background = _theme.Field, BorderBrush = _theme.Divider, BorderThickness = new Thickness(1),
            Radius = 14, Padding = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 12, 0, 2), Child = preview
        };
        illustration.Children.Add(previewPlate);
        visual.Child = illustration;
        _content.Children.Add(visual);

        var title = Text(Loc.T(titles[_step]), 27, _theme.Text, FontWeights.SemiBold);
        _content.Children.Add(title);
        var body = Text(Loc.T(descriptions[_step]), 15, _theme.Muted, FontWeights.Normal, 23);
        body.Margin = new Thickness(0, 8, 0, 0);
        body.MinHeight = 46;
        _content.Children.Add(body);

        if (_step == 4)
        {
            _content.Children.Add(LayoutDetails());
        }
        else
        {
            var actionSlot = new Grid { MinHeight = 44, Margin = new Thickness(0, 8, 0, 0) };
            if (_step is 2 or 3)
            {
                var action = Button(Loc.T(_step == 2 ? "Add local app" : "Add web app"),
                    () => _openAddDialog(_step == 3));
                action.HorizontalAlignment = HorizontalAlignment.Left;
                actionSlot.Children.Add(action);
            }
            _content.Children.Add(actionSlot);
        }

        var footer = new Grid { Margin = new Thickness(0, 22, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var progress = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < titles.Length; i++)
            progress.Children.Add(new SquircleSurface
            {
                Width = i == _step ? 20 : 7, Height = 7, Radius = 4,
                Background = i == _step ? _theme.Accent : _theme.FieldHover,
                Margin = new Thickness(0, 0, 5, 0)
            });
        footer.Children.Add(progress);
        var nav = new StackPanel { Orientation = Orientation.Horizontal };
        nav.Children.Add(Button(Loc.T(_step == 0 ? "Skip tour" : "Back"), () =>
        {
            if (_step == 0) Close();
            else { _step--; RenderStep(); }
        }, quiet: true));
        var next = Button(Loc.T(_step == 0 ? "Start tour" : _step == titles.Length - 1 ? "Done" : "Next"), () =>
        {
            if (_step == titles.Length - 1) Close();
            else { _step++; RenderStep(); }
        }, primary: true);
        next.Margin = new Thickness(6, 0, 0, 0);
        nav.Children.Add(next);
        Grid.SetColumn(nav, 1);
        footer.Children.Add(nav);
        _content.Children.Add(footer);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsVisible && !_closed) next.Focus();
        }));
    }

    FrameworkElement BuildPreview()
    {
        if (_step == 1) return StylePreview();
        if (_step is 2 or 3) return AddPreview(_step == 3);
        if (_step == 4) return LayoutPreview();
        var strip = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false };

        string[] keys = ["start", "file-explorer", "edge", "settings"];
        foreach (string key in keys)
        {
            var entry = IconLibrary.Entries.FirstOrDefault(e => e.Key == key);
            var source = key == "start" ? StartMenu.Icon
                : entry is null ? null : IconLibrary.For(entry.Target, null, null, _theme.Dark, 48);
            var image = new Image { Source = source, Width = 36, Height = 36, Stretch = Stretch.Uniform };
            strip.Children.Add(new SquircleSurface
            {
                Width = 48, Height = 48, Radius = 12, Padding = new Thickness(4),
                Margin = new Thickness(3, 0, 0, 0), Background = _theme.Field,
                Child = image
            });
        }
        return strip;
    }

    FrameworkElement LayoutPreview()
    {
        var screen = new Grid { Width = 150, Height = 58, IsHitTestVisible = false };
        screen.Children.Add(new SquircleSurface
        {
            Radius = 9, Background = _theme.Card, BorderBrush = _theme.Border, BorderThickness = new Thickness(1)
        });
        screen.Children.Add(new SquircleSurface
        {
            Height = 9, Radius = 4, Background = _theme.FieldHover,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5, 4, 5, 0)
        });
        screen.Children.Add(new SquircleSurface
        {
            Width = 26, Height = 5, Radius = 3, Background = _theme.Accent,
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0)
        });
        screen.Children.Add(new SquircleSurface
        {
            Width = 64, Height = 9, Radius = 4, Background = _theme.AccentSoft,
            BorderBrush = _theme.Accent, BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 5)
        });
        return screen;
    }

    FrameworkElement LayoutDetails()
    {
        var details = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        void Section(string heading, string path, params string[] settings)
        {
            var section = new StackPanel();
            section.Children.Add(Text(Loc.T(heading), 14, _theme.Text, FontWeights.SemiBold));
            var route = Text(path, 13, _theme.Muted, FontWeights.Normal, 19);
            route.Margin = new Thickness(0, 3, 0, 0);
            section.Children.Add(route);
            foreach (string setting in settings)
            {
                var line = Text(setting, 14, _theme.Text, FontWeights.Normal, 20);
                line.Margin = new Thickness(0, 2, 0, 0);
                section.Children.Add(line);
            }
            details.Children.Add(section);
        }
        string Path(params string[] parts) => string.Join(" → ", parts.Select(Loc.T));
        string Setting(string label, string value) => Loc.T(label) + ": " + Loc.T(value);
        Section("Windows Settings", Path("Personalization", "Taskbar", "Taskbar behaviors"),
            Setting("Taskbar position", "Top"), Setting("Taskbar size", "Small"));
        details.Children.Add(new SquircleSurface
        {
            Height = 1, Background = _theme.DividerFade, Margin = new Thickness(0, 12, 0, 12)
        });
        Section("Windows dock Settings", Path("Dock") + " / " + Path("Music island"),
            Setting("Dock position", "Bottom"), Setting("Music island position", "Top"));
        return details;
    }

    TextBlock Glyph(string glyph, Brush brush, double size = 22)
    {
        var text = Text(glyph, size, brush, FontWeights.Normal);
        text.FontFamily = Typo.Icons;
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.VerticalAlignment = VerticalAlignment.Center;
        return text;
    }

    FrameworkElement StylePreview()
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false };
        var styles = new (string Label, Brush Plate, Brush Ink)[]
        {
            ("White plate", Brushes.White, new SolidColorBrush(Color.FromRgb(55, 105, 195))),
            ("Dark plate", new SolidColorBrush(Color.FromRgb(42, 44, 52)), new SolidColorBrush(Color.FromRgb(130, 172, 255))),
            ("Fill", _theme.Accent, _theme.AccentText),
            ("Original", Brushes.Transparent, _theme.Text)
        };
        foreach (var (label, plate, ink) in styles)
        {
            var cell = new StackPanel { Width = 82, Margin = new Thickness(3, 0, 3, 0) };
            cell.Children.Add(new SquircleSurface
            {
                Width = 44, Height = 44, Radius = 11, Background = plate,
                HorizontalAlignment = HorizontalAlignment.Center, Child = Glyph("\uE8B7", ink)
            });
            var caption = Text(Loc.T(label), 11, _theme.Muted, FontWeights.Normal);
            caption.TextAlignment = TextAlignment.Center;
            caption.Margin = new Thickness(0, 5, 0, 0);
            cell.Children.Add(caption);
            strip.Children.Add(cell);
        }
        return strip;
    }

    FrameworkElement AddPreview(bool web)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false };
        void Node(string label, string glyph, bool accent)
        {
            var cell = new StackPanel { Width = 82, Margin = new Thickness(3, 0, 3, 0) };
            cell.Children.Add(new SquircleSurface
            {
                Width = 44, Height = 44, Radius = 11, HorizontalAlignment = HorizontalAlignment.Center,
                Background = accent ? _theme.AccentSoft : _theme.Card, Child = Glyph(glyph, _theme.Accent)
            });
            var caption = Text(Loc.T(label), 11, _theme.Muted, FontWeights.Normal);
            caption.TextAlignment = TextAlignment.Center;
            caption.Margin = new Thickness(0, 5, 0, 0);
            cell.Children.Add(caption);
            strip.Children.Add(cell);
        }
        void Symbol(string symbol)
        {
            var text = Text(symbol, 17, _theme.Muted, FontWeights.Normal);
            text.VerticalAlignment = VerticalAlignment.Top;
            text.Margin = new Thickness(3, 10, 3, 0);
            strip.Children.Add(text);
        }
        Node(web ? "Web app" : "Local app", web ? "\uE774" : "\uE8A7", true);
        Symbol("→");
        Node("Launchpad", "\uE71D", false);
        Symbol("+");
        Node("Dock (optional)", "\uE8A7", false);
        return strip;
    }

}
