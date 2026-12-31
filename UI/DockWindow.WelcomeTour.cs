using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WindowsDock.Core;

namespace WindowsDock.UI;

internal sealed partial class DockWindow
{
    WelcomeTourWindow? _welcomeTour;
    SquircleSurface? _welcomeRing;
    WelcomeHighlight _welcomeHighlight;

    public void ShowWelcomeTourIfPending()
    {
        if (_config.WelcomeTourPending && !_config.IsDegradedUnsaved) ShowWelcomeTour();
    }

    void ShowWelcomeTour()
    {
        if (_welcomeTour is { } existing)
        {
            existing.Activate();
            return;
        }
        var tour = new WelcomeTourWindow(SetWelcomeHighlight,
            web => AddToLaunchpadDialog.Ask(_welcomeTour, web));
        _welcomeTour = tour;
        tour.Closed += (_, _) =>
        {
            SetWelcomeHighlight(WelcomeHighlight.None);
            _welcomeTour = null;
            if (_config.WelcomeTourPending && DockConfig.TryUpdate(c => { c.WelcomeTourPending = false; return true; }))
                _config.WelcomeTourPending = false;
            _anyWindowAt = 0;
            if (_config.Settings.AutoHide && !_hovered && AnyVisibleAppWindow()) SetHideRequested(true, "welcome-tour-closed");
            EnsureAnimating();
        };
        _hideTimer.Stop();
        if (_hideRequested) SetHideRequested(false, "welcome-tour");
        EnsureAnimating();
        tour.Show();
        tour.Activate();
    }

    void SetWelcomeHighlight(WelcomeHighlight highlight)
    {
        _welcomeHighlight = highlight;
        if (highlight != WelcomeHighlight.None && _welcomeRing is null)
        {
            _welcomeRing = new SquircleSurface
            {
                BorderBrush = new UiTheme(Theme.IsDark).Accent,
                BorderThickness = new Thickness(2),
                Radius = 12,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
            };
            Panel.SetZIndex(_welcomeRing, 900);
            _canvas.Children.Add(_welcomeRing);
        }
        if (highlight == WelcomeHighlight.None && _welcomeRing is not null)
        {
            _canvas.Children.Remove(_welcomeRing);
            _welcomeRing = null;
        }
        UpdateWelcomeHighlight();
        EnsureAnimating();
    }

    void UpdateWelcomeHighlight()
    {
        if (_welcomeRing is not { } ring) return;
        DockItem? item = _welcomeHighlight switch
        {
            WelcomeHighlight.Launchpad => _pinned.FirstOrDefault(i => i.IsStart),
            WelcomeHighlight.DockApp => _pinned.FirstOrDefault(i =>
                !i.IsStart && !i.IsTrash && !i.IsFolder && _views.ContainsKey(i)),
            _ => null
        };
        var bounds = item is not null && _views.TryGetValue(item, out var view) ? view.MainBounds : Rect.Empty;
        if (_welcomeHighlight == WelcomeHighlight.None || _hide > 0.1 || bounds.IsEmpty || bounds.Width <= 0)
        {
            ring.Visibility = Visibility.Collapsed;
            return;
        }
        ring.Visibility = Visibility.Visible;
        Canvas.SetLeft(ring, bounds.Left - 4);
        Canvas.SetTop(ring, bounds.Top - 4);
        ring.Width = bounds.Width + 8;
        ring.Height = bounds.Height + 8;
    }
}
