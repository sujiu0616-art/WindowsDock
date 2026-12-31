using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WindowsDock.Core;

namespace WindowsDock.UI;

/// <summary>设置页「关于」分区：版本信息 / 软件更新 / 自动检查更新 / GitHub 仓库 / 退出。</summary>
internal sealed partial class SettingsWindow
{
    TextBlock _updateStatus = null!;
    TextBlock _updateNotes = null!;
    TextBlock _updateLabel = null!;
    CancellationTokenSource? _updateCts;
    UpdateInfo? _availableUpdate;
    bool _busyUpdate;
    bool _downloading;

    FrameworkElement AboutSection() => Cards(
        Section(Loc.T("About"),
            BuildVersionRow(),
            BuildUpdateRow(),
            BuildToggleRow(Loc.T("Check for updates automatically"), null,
                _settings.AutoCheckUpdates, v => _settings.AutoCheckUpdates = v),
            ClickableRow(LabelStack(Loc.T("Welcome tour"), Loc.T("Explore the Dock and Launchpad"), _font, _text, _subtle), _showWelcomeTour),
            BuildRepoRow()),
        Section(Loc.T("Quit"), ActionRow(Loc.T("Quit {0}", AppInfo.Name), _quit, _theme.Danger)));

    static ImageSource? LoadAppIcon()
    {
        try
        {
            string path = System.IO.Path.Combine(AppContext.BaseDirectory, "WindowsDock.ico");
            if (!System.IO.File.Exists(path)) return null;
            using var stream = System.IO.File.OpenRead(path);
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            return decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
        }
        catch (Exception)
        {
            return null;
        }
    }

    UIElement BuildVersionRow()
    {
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var iconImage = new Image { Source = LoadAppIcon(), Stretch = Stretch.Uniform, Width = 26, Height = 26 };
        var iconBox = new SquircleSurface
        {
            Width = 40,
            Height = 40,
            Radius = 10,
            Background = _theme.Field,
            Padding = new Thickness(7),
            Margin = new Thickness(0, 0, 12, 0),
            Child = iconImage,
            VerticalAlignment = VerticalAlignment.Center,
        };
        left.Children.Add(iconBox);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = AppInfo.Name, FontFamily = _font, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = _theme.Text };
        Typo.Crisp(name);
        var version = new TextBlock
        {
            Text = Loc.T("Version {0}", AppInfo.Version),
            FontFamily = _font,
            FontSize = 12,
            Foreground = _subtle,
            Margin = new Thickness(0, 2, 0, 0),
        };
        Typo.Crisp(version);
        text.Children.Add(name);
        text.Children.Add(version);
        left.Children.Add(text);

        // 去掉右侧复制小按钮：整行可点，点击复制版本信息；用副标题短暂显示“已复制”作为反馈，
        // 右侧保留一个纯图形提示（不可单独点击）表明整行可点。
        var copyGlyph = new TextBlock
        {
            Text = "\uE8C8",
            FontFamily = Typo.Icons,
            FontSize = 13,
            Foreground = _theme.Muted,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Typo.Crisp(copyGlyph);
        string baseVersion = Loc.T("Version {0}", AppInfo.Version);
        DispatcherTimer? copyTimer = null;
        void CopyVersion()
        {
            try
            {
                Clipboard.SetText($"{AppInfo.Name} {AppInfo.Version} · .NET 10 · WPF");
                version.Text = baseVersion + " · " + Loc.T("Copied");
                copyGlyph.Text = "\uE73E";
                copyTimer?.Stop();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    version.Text = baseVersion;
                    copyGlyph.Text = "\uE8C8";
                };
                copyTimer = timer;
                timer.Start();
            }
            catch (Exception ex) { Log.Error(ex, "Copying version information"); }
        }
        var row = ClickableRow(left, CopyVersion, copyGlyph);
        AutomationProperties.SetName(row, Loc.T("Copy version information"));
        return row;
    }

    UIElement BuildUpdateRow()
    {
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { Text = Loc.T("Software Update"), FontFamily = _font, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = _text };
        Typo.Crisp(title);
        _updateStatus = new TextBlock
        {
            Text = Loc.T("Check for and install new versions"),
            FontFamily = _font,
            FontSize = 12,
            Foreground = _subtle,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        };
        Typo.Crisp(_updateStatus);
        AutomationProperties.SetLiveSetting(_updateStatus, AutomationLiveSetting.Polite);
        left.Children.Add(title);
        left.Children.Add(_updateStatus);

        // 去掉右侧强调色按钮：整行可点，右侧只保留纯文字状态提示（无底色/边框）。
        _updateLabel = new TextBlock
        {
            Text = Loc.T("Check for updates"),
            FontFamily = _font,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.Accent,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false,
        };
        Typo.Crisp(_updateLabel);
        var row = ClickableRow(left, () => { _ = OnUpdateButtonAsync(); }, _updateLabel);
        AutomationProperties.SetName(row, Loc.T("Software Update"));

        _updateNotes = new TextBlock
        {
            FontFamily = _font,
            FontSize = 12,
            Foreground = _subtle,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18,
            Margin = new Thickness(20, 0, 20, 12),
            Visibility = Visibility.Collapsed,
        };
        Typo.Crisp(_updateNotes);
        var wrap = new StackPanel();
        wrap.Children.Add(row);
        wrap.Children.Add(_updateNotes);

        if (UpdateChecker.Cached is { } cached) ApplyUpdateResult(cached);
        return wrap;
    }

    UIElement BuildRepoRow()
    {
        var left = LabelStack(Loc.T("GitHub Repository"), null, _font, _text, _subtle);
        var glyph = new TextBlock
        {
            Text = "\uE8A7",
            FontFamily = Typo.Icons,
            FontSize = 13,
            Foreground = _theme.Muted,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Typo.Crisp(glyph);
        // 去掉右侧小图标按钮：整行可点直接打开仓库，右侧保留 ↗ 提示可跳转。
        var row = ClickableRow(left, () =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppInfo.RepositoryUrl) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) { Log.Error(ex, "Opening the GitHub repository"); }
        }, glyph);
        AutomationProperties.SetName(row, Loc.T("GitHub Repository"));
        AutomationProperties.SetHelpText(row, Loc.T("View source code"));
        return row;
    }

    void SetUpdateButton(bool enabled, string text)
    {
        _updateLabel.Text = text;
        _updateLabel.Opacity = enabled ? 1 : 0.5;
        AutomationProperties.SetName(_updateLabel, text);
    }

    void ApplyUpdateResult(UpdateCheckResult result)
    {
        if (result.Status == UpdateStatus.Available && result.Update is { } info)
        {
            _availableUpdate = info;
            _updateStatus.Text = Loc.T("Update available: v{0}", info.Version);
            string notes = info.Notes?.Trim() ?? "";
            _updateNotes.Text = notes;
            _updateNotes.Visibility = notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            SetUpdateButton(true, Loc.T("Download and install"));
        }
        else if (result.Status == UpdateStatus.UpToDate)
        {
            _availableUpdate = null;
            _updateStatus.Text = Loc.T("Up to date");
            _updateNotes.Visibility = Visibility.Collapsed;
            SetUpdateButton(true, Loc.T("Check for updates"));
        }
        else
        {
            _availableUpdate = null;
            _updateStatus.Text = Loc.T("Update check failed: {0}", result.Error ?? "?");
            _updateNotes.Visibility = Visibility.Collapsed;
            SetUpdateButton(true, Loc.T("Retry"));
        }
    }

    async Task OnUpdateButtonAsync()
    {
        if (_busyUpdate) return;
        if (_availableUpdate is { } available)
        {
            await DownloadAndInstallAsync(available);
            return;
        }
        _busyUpdate = true;
        _updateCts?.Cancel();
        _updateCts = new CancellationTokenSource();
        var token = _updateCts.Token;
        try
        {
            _updateNotes.Visibility = Visibility.Collapsed;
            _updateStatus.Text = Loc.T("Checking for updates…");
            SetUpdateButton(false, Loc.T("Checking…"));
            var result = await UpdateChecker.CheckAsync(force: true, token);
            if (!IsLoaded) return;
            ApplyUpdateResult(result);
        }
        catch (OperationCanceledException)
        {
            if (IsLoaded) SetUpdateButton(true, Loc.T("Check for updates"));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Checking for updates from Settings");
            if (IsLoaded)
            {
                _updateStatus.Text = Loc.T("Update check failed: {0}", ex.Message);
                _updateNotes.Visibility = Visibility.Collapsed;
                SetUpdateButton(true, Loc.T("Retry"));
            }
        }
        finally
        {
            _busyUpdate = false;
        }
    }

    async Task DownloadAndInstallAsync(UpdateInfo info)
    {
        _busyUpdate = true;
        _downloading = true;
        _updateCts?.Cancel();
        _updateCts = new CancellationTokenSource();
        var token = _updateCts.Token;
        try
        {
            _updateStatus.Text = Loc.T("Downloading update… {0}%", 0);
            SetUpdateButton(false, Loc.T("Downloading…"));
            var progress = new Progress<double>(value =>
            {
                if (!IsLoaded) return;
                int pct = value >= 0 ? (int)Math.Round(value * 100) : 0;
                _updateStatus.Text = Loc.T("Downloading update… {0}%", pct);
            });
            string setup = await UpdateChecker.DownloadAsync(info, progress, token);
            if (IsLoaded)
            {
                _updateStatus.Text = Loc.T("Starting installer…");
                SetUpdateButton(false, Loc.T("Installing…"));
            }
            if (!UpdateChecker.TryStartInstaller(setup, out string error))
            {
                Log.Error(new InvalidOperationException(error), "Starting update installer");
                if (IsLoaded)
                {
                    _updateStatus.Text = Loc.T("Update check failed: {0}", error);
                    SetUpdateButton(true, Loc.T("Retry"));
                }
                return;
            }
            // 安装包已启动：退出当前进程；安装器完成后经 /RELAUNCH=1 重新拉起 WindowsDock。
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            if (IsLoaded) SetUpdateButton(true, Loc.T("Check for updates"));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Downloading update");
            if (IsLoaded)
            {
                _updateStatus.Text = Loc.T("Update check failed: {0}", ex.Message);
                SetUpdateButton(true, Loc.T("Retry"));
            }
        }
        finally
        {
            _busyUpdate = false;
            _downloading = false;
        }
    }
}
