using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WindowsDock.Core;
using WindowsDock.Interop;

namespace WindowsDock.UI;

/// <summary>
/// WindowsDock 设置窗口：侧栏分区导航 + 右侧单页卡片（macOS 系统设置式双栏），
/// 三层底色拉开呼吸与层次，所有圆角统一走 <see cref="Squircle"/>。
/// 改动在 40ms 防抖后应用（滑块拖动中 Dock 实时预览）；关闭时先落盘未应用的变化。
/// </summary>
internal sealed partial class SettingsWindow : Window
{
    readonly DockSettings _settings;
    readonly Func<bool> _apply;
    readonly Action<bool> _setAutoStart;
    readonly Action _reopen;
    readonly Action _addApp;
    readonly Action _quit;
    readonly Action _showWelcomeTour;
    readonly UiTheme _theme;
    readonly Brush _text, _subtle;
    readonly FontFamily _font = Typo.Ui;
    readonly DispatcherTimer _applyTimer;
    readonly List<SquircleButton> _navButtons = new();
    readonly List<TextBlock> _navLabels = new();
    readonly List<FrameworkElement> _navSections = new();
    StackPanel _contentHost = null!;
    string? _currentSection;
    TextBlock _pageTitle = null!;
    SquircleScrollViewer _scroll = null!;
    SquircleSurface _saveNoticeBox = null!;
    TextBlock _saveNotice = null!;
    SquircleCombo? _themeCombo, _languageCombo;
    static double _savedScrollOffset;
    static Rect? _savedBounds;
    static string? _savedSection;
    static string? _pendingFocus;
    bool _loading = true;
    bool _pendingApply;
    readonly SquircleSurface _frame;
    readonly SquircleShadow _shadow;
    readonly DispatcherTimer _flatTimer;
    bool _flat;              // 贴靠 / 最大化：卡片贴满预览区，不留阴影边（圆角照旧）
    bool _flatCheckQueued;

    public SettingsWindow(DockSettings settings, Func<bool> apply, bool autoStart, Action<bool> setAutoStart,
        Action reopen, Action addApp, Action quit, Action showWelcomeTour)
    {
        _settings = settings;
        _apply = apply;
        _setAutoStart = setAutoStart;
        _reopen = reopen;
        _addApp = addApp;
        _quit = quit;
        _showWelcomeTour = showWelcomeTour;
        bool dark = Theme.IsDark;
        _theme = new UiTheme(dark);
        _text = _theme.Text;
        _subtle = _theme.Muted;
        _applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _applyTimer.Tick += (_, _) => FlushApply();
        // 位置刚变时 WPF 还没更新 WindowState（WM_SIZE 在 WM_WINDOWPOSCHANGED 之后才派发）：延后到 Background 优先级再算，
        // 200ms 后补一次。
        _flatTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _flatTimer.Tick += (_, _) => { _flatTimer.Stop(); UpdateFlat(); };
        StateChanged += (_, _) => ScheduleFlat();
        Closed += (_, _) =>
        {
            _savedScrollOffset = _scroll.VerticalOffset;
            _savedSection = _currentSection;
            if (WindowState == WindowState.Normal) _savedBounds = RestorableBounds();
            // 正在下载更新时不取消：窗口关掉也让它下完并启动安装器；只是检查更新则取消。
            if (!_downloading) _updateCts?.Cancel();
            FlushApply();
        };

        Title = Loc.T("{0} Settings", AppInfo.Name);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = true;
        ResizeMode = ResizeMode.CanResize;
        MinWidth = 720;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (_savedBounds is Rect saved && saved.Width >= MinWidth && saved.Height >= MinHeight)
        {
            // 主题/语言切换会关窗重开：恢复上次的位置和尺寸，不跳回屏幕中央。
            Width = Math.Min(saved.Width, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
            Height = Math.Min(saved.Height, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Math.Clamp(saved.Left, SystemParameters.VirtualScreenLeft - Width + 160,
                SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 160);
            Top = Math.Clamp(saved.Top, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80);
        }
        else
        {
            // 初始尺寸与启动台一致（响应式按屏幕宽度插值，见 AppsPanelLayout），两者是同一套玻璃面板语言。
            var display = NativeMethods.GetCursorPos(out var cursor) ? Displays.FromPoint(cursor) : Displays.Primary();
            var panelLayout = AppsPanelLayout.ForWorkArea(display.Work.Width / display.Scale,
                display.Work.Height / display.Scale, display.Bounds.Width / display.Scale);
            Width = Math.Max(MinWidth, panelLayout.Width);
            Height = Math.Max(MinHeight, panelLayout.Height);
        }
        FontFamily = _font;
        Foreground = _text;
        Typo.Crisp(this);
        Resources.Add(typeof(ToolTip), BuildToolTipStyle());

        _pageTitle = new TextBlock
        {
            FontFamily = _font,
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.Text,
            Margin = new Thickness(0, 0, 0, 20),
        };
        Typo.Crisp(_pageTitle);
        // Stretch（不是 Center）：Center 会让 StackPanel 按每页内容各自的最宽行定宽，导致「外观」宽、「系统」窄。
        // Stretch 下每个分区卡片都撑满滚动区可用宽度（上限 620），所有页宽度严格一致。
        var content = new StackPanel
        {
            Margin = new Thickness(36, 32, 36, 44),
            MaxWidth = 620,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        content.Children.Add(_pageTitle);

        // ── 外观 ─────────────────────────────────────────────
        // 按统一风格精简：行内只留标题 + 右侧控件，删掉说明小字；拆成「外观」「玻璃」两张卡。
        UIElement themeRow = BuildThemeRow();
        UIElement ratioRow = null!;
        UIElement iconRow = null!;
        ratioRow = BuildSliderRow(Loc.T("Magnification ratio"), null, 100, 200,
            Math.Clamp(Math.Round(_settings.MagnificationRatio * 100), 100, 200), "%",
            v =>
            {
                _settings.SetMagnificationRatio(v / 100.0);
                ScheduleApply();
            }, out var ratioSlider, out var ratioInput);
        iconRow = BuildSliderRow(Loc.T("Icon size"), null, 24, 96, _settings.IconSize, "px",
            v =>
            {
                double ratio = Math.Clamp(ratioSlider.Value / 100.0, DockSettings.MinMagnificationRatio, DockSettings.MaxMagnificationRatio);
                _settings.IconSize = Math.Round(v);
                _settings.SetMagnificationRatio(ratio);
                ratioSlider.SetValue(Math.Clamp(Math.Round(_settings.MagnificationRatio * 100), 100, 200), notify: false);
                ratioInput.Text = ((int)Math.Round(ratioSlider.Value)).ToString();
                ScheduleApply();
            }, out _, out _);

        var ratioDivider = DividerLine();
        void RefreshRatioRow()
        {
            var visibility = _settings.Magnification ? Visibility.Visible : Visibility.Collapsed;
            ratioRow.Visibility = visibility;
            ratioDivider.Visibility = visibility;
        }
        UIElement magnifyRow = BuildToggleRow(Loc.T("Magnify icons under the pointer"), null, _settings.Magnification, v =>
        {
            _settings.Magnification = v;
            RefreshRatioRow();
        });
        RefreshRatioRow();

        // 影响观感的可调项（2026-12-30 用户："把 dock 中间透明的比例调大 / 写进设置 用户能自己调节"）：
        // 术语偏开发，按评审收进默认折叠的「高级外观」，并提供「恢复默认」；滑块仍 40ms 防抖实时预览。
        UIElement glassClearRow = BuildSliderRow(Loc.T("Dock glass center transparency"), null,
            0, 100, _settings.DockGlassTransparency, "%", v =>
            {
                _settings.DockGlassTransparency = Math.Round(v);
                ScheduleApply();
            }, out var glassClearSlider, out _);
        UIElement glassTransitionRow = BuildSliderRow(Loc.T("Glass tone transition"), null,
            300, 3000, _settings.GlassTransitionMs, "ms", v =>
            {
                _settings.GlassTransitionMs = Math.Round(v);
                ScheduleApply();
            }, out var glassTransitionSlider, out _);
        UIElement dockRimRow = BuildSliderRow(Loc.T("Dock edge rim brightness"), null,
            0, 200, _settings.DockRimStrength, "%", v =>
            {
                _settings.DockRimStrength = Math.Round(v);
                ScheduleApply();
            }, out var dockRimSlider, out _);
        UIElement dockRimGradientRow = BuildSliderRow(Loc.T("Dock edge rim gradient"), null,
            0, 100, _settings.DockRimGradient, "%", v =>
            {
                _settings.DockRimGradient = Math.Round(v);
                ScheduleApply();
            }, out var dockRimGradientSlider, out _);
        UIElement dockEndFadeRow = BuildSliderRow(Loc.T("Dock glass thickness fade"), null,
            0, 200, _settings.DockEndThicknessFade, "%", v =>
            {
                _settings.DockEndThicknessFade = Math.Round(v);
                ScheduleApply();
            }, out var dockEndFadeSlider, out _);
        UIElement dockThicknessGradientRow = BuildSliderRow(Loc.T("Dock glass thickness gradient"), null,
            0, 200, _settings.DockEndThicknessGradient, "%", v =>
            {
                _settings.DockEndThicknessGradient = Math.Round(v);
                ScheduleApply();
            }, out var dockThicknessGradientSlider, out _);

        void ResetAdvancedAppearance()
        {
            var defaults = new DockSettings();
            glassClearSlider.SetValue(defaults.DockGlassTransparency, notify: true);
            glassTransitionSlider.SetValue(defaults.GlassTransitionMs, notify: true);
            dockRimSlider.SetValue(defaults.DockRimStrength, notify: true);
            dockRimGradientSlider.SetValue(defaults.DockRimGradient, notify: true);
            dockEndFadeSlider.SetValue(defaults.DockEndThicknessFade, notify: true);
            dockThicknessGradientSlider.SetValue(defaults.DockEndThicknessGradient, notify: true);
            ApplyNow();
        }

        var appearanceBody = new StackPanel();
        appearanceBody.Children.Add(themeRow);
        appearanceBody.Children.Add(DividerLine());
        appearanceBody.Children.Add(iconRow);
        appearanceBody.Children.Add(DividerLine());
        appearanceBody.Children.Add(magnifyRow);
        appearanceBody.Children.Add(ratioDivider);
        appearanceBody.Children.Add(ratioRow);

        var advancedContent = new StackPanel { Visibility = Visibility.Collapsed };
        advancedContent.Children.Add(DividerLine());
        advancedContent.Children.Add(glassClearRow);
        advancedContent.Children.Add(DividerLine());
        advancedContent.Children.Add(glassTransitionRow);
        advancedContent.Children.Add(DividerLine());
        advancedContent.Children.Add(dockRimRow);
        advancedContent.Children.Add(DividerLine());
        advancedContent.Children.Add(dockRimGradientRow);
        advancedContent.Children.Add(DividerLine());
        advancedContent.Children.Add(dockEndFadeRow);
        advancedContent.Children.Add(DividerLine());
        advancedContent.Children.Add(dockThicknessGradientRow);
        advancedContent.Children.Add(DividerLine());
        advancedContent.Children.Add(ActionRow(Loc.T("Restore defaults"), ResetAdvancedAppearance));

        var advancedChevron = new TextBlock
        {
            Text = "\uE76C",
            FontFamily = Typo.Icons,
            FontSize = 12,
            Foreground = _theme.Muted,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Typo.Crisp(advancedChevron);
        bool advancedOpen = false;
        var advancedHeader = ClickableRow(LabelStack(Loc.T("Advanced appearance"), null, _font, _text, _subtle), () =>
        {
            advancedOpen = !advancedOpen;
            advancedContent.Visibility = advancedOpen ? Visibility.Visible : Visibility.Collapsed;
            advancedChevron.Text = advancedOpen ? "\uE70D" : "\uE76C";
        }, advancedChevron);
        var advancedBody = new StackPanel();
        advancedBody.Children.Add(advancedHeader);
        advancedBody.Children.Add(advancedContent);

        var appearance = Cards(
            Section(Loc.T("Appearance"), appearanceBody),
            Section(Loc.T("Advanced appearance"), advancedBody));

        // ── 程序坞 ───────────────────────────────────────────
        // 2026-12-30 按评审重构：拆成「位置」「显示方式」两张卡；显示逻辑合成一个三选一模式，
        // 只有「仅桌面显示」才展开临时呼出 / 退场方式（不再用置灰控件，避免歧义和长说明文字）。
        double initialGap = _settings.DesktopEdgeGap ?? Math.Max(0, Math.Round(_settings.IconSize * 0.09));
        UIElement edgeGapRow = BuildSliderRow(Loc.T("Distance from screen edge"), null,
            0, 40, initialGap, "px", v =>
            {
                _settings.DesktopEdgeGap = Math.Round(v);
                ScheduleApply();
            }, out _, out _);
        UIElement revealRow = null!;
        FrameworkElement exitStyleRow = null!;
        Border revealDivider = null!, exitDivider = null!;
        void RefreshDockRows()
        {
            bool desktopOnly = !_settings.AutoHide && !_settings.ResidentOnMaximized;
            var visibility = desktopOnly ? Visibility.Visible : Visibility.Collapsed;
            revealRow.Visibility = visibility;
            exitStyleRow.Visibility = visibility;
            revealDivider.Visibility = visibility;
            exitDivider.Visibility = visibility;
        }
        revealRow = BuildToggleRow(Loc.T("Reveal when touching the screen edge"), null,
            _settings.DesktopEdgeReveal, v => _settings.DesktopEdgeReveal = v);
        exitStyleRow = BuildDesktopExitStyleRow();
        var displayModeRow = BuildDisplayModeRow(RefreshDockRows);

        var dockPositionRows = new List<UIElement>
        {
            BuildDockPositionRow(),
            edgeGapRow,
        };
        var displays = Displays.All();
        if (displays.Count > 1)
        {
            dockPositionRows.Add(BuildDisplayRow(displays));
            dockPositionRows.Add(BuildToggleRow(Loc.T("Follow the pointer to the top edge of another display"),
                null, _settings.FollowPointer, v => _settings.FollowPointer = v));
        }
        var dockPositionSection = Section(Loc.T("Position"), dockPositionRows.ToArray());

        // 显示方式卡：收起时连同两条分隔线一起隐藏，卡片高度随内容收缩。
        var displayBody = new StackPanel();
        displayBody.Children.Add(displayModeRow);
        revealDivider = new Border { Height = 1, Margin = new Thickness(20, 0, 20, 0), Background = _theme.DividerFade };
        displayBody.Children.Add(revealDivider);
        displayBody.Children.Add(revealRow);
        exitDivider = new Border { Height = 1, Margin = new Thickness(20, 0, 20, 0), Background = _theme.DividerFade };
        displayBody.Children.Add(exitDivider);
        displayBody.Children.Add(exitStyleRow);
        var dockDisplaySection = Section(Loc.T("Display"), displayBody);
        dockDisplaySection.Margin = new Thickness(0, 12, 0, 0);
        RefreshDockRows();
        var dockPage = new StackPanel();
        dockPage.Children.Add(dockPositionSection);
        dockPage.Children.Add(dockDisplaySection);

        // ── 音乐灵动岛 ───────────────────────────────────────
        UIElement islandPositionRow = BuildIslandPositionRow();
        var islandDivider = new Border { Height = 1, Margin = new Thickness(20, 0, 20, 0), Background = _theme.DividerFade };
        void RefreshIslandRows()
        {
            var visibility = _settings.MusicIsland ? Visibility.Visible : Visibility.Collapsed;
            islandPositionRow.Visibility = visibility;
            islandDivider.Visibility = visibility;
        }
        var islandToggle = BuildToggleRow(Loc.T("Show the music island while something is playing"), null,
            _settings.MusicIsland, v =>
            {
                _settings.MusicIsland = v;
                RefreshIslandRows();
            });
        RefreshIslandRows();
        var islandBody = new StackPanel();
        islandBody.Children.Add(islandToggle);
        islandBody.Children.Add(islandDivider);
        islandBody.Children.Add(islandPositionRow);
        var islandSection = Section(Loc.T("Music island"), islandBody);

        // ── 游戏 ─────────────────────────────────────────────
        string shortcut = _settings.GameModeHotkey.Replace("+", " + ");
        var gameModeRows = new UIElement[]
        {
            BuildToggleRow(Loc.T("Do Not Disturb"), Loc.T("Shortcut: {0}", shortcut),
                _settings.GameMode, v => _settings.GameMode = v),
            BuildToggleRow(Loc.T("Turn on automatically in full-screen apps"), null,
                _settings.GameModeAuto, v => _settings.GameModeAuto = v),
        };
        var gameModeSection = Section(Loc.T("Gaming"), gameModeRows);

        // ── 启动台 ───────────────────────────────────────────
        var launchpadSection = Section(Loc.T("Launchpad"),
            BuildToggleRow(Loc.T("Show suggestions at the top"), null,
                _settings.LaunchpadSuggestions, v => _settings.LaunchpadSuggestions = v),
            BuildCategoryOrderRow(),
            ActionRow(Loc.T("Add app to Launchpad"), _addApp));

        // ── 系统 ─────────────────────────────────────────────
        var systemSection = Section(Loc.T("System"),
            BuildToggleRow(Loc.T("Start with Windows"), null, autoStart, v => _setAutoStart(v)),
            BuildLanguageRow());

        _contentHost = content;
        var pages = new (string Title, FrameworkElement Content)[]
        {
            (Loc.T("Appearance"), appearance),
            (Loc.T("Dock"), dockPage),
            (Loc.T("Music island"), islandSection),
            (Loc.T("Launchpad"), launchpadSection),
            (Loc.T("Gaming"), gameModeSection),
            (Loc.T("System"), systemSection),
            (Loc.T("About"), AboutSection()),
        };

        // 侧栏：选中项是一枚悬浮胶囊 + 左侧强调细条，未选中保持克制；每一页只有一张卡，留白给内容呼吸。
        var nav = new StackPanel { Margin = new Thickness(12, 22, 12, 0) };
        int initial = 0;
        if (_savedSection is not null)
        {
            int idx = Array.FindIndex(pages, p => string.Equals(p.Title, _savedSection, StringComparison.Ordinal));
            if (idx >= 0) initial = idx;
        }
        for (int i = 0; i < pages.Length; i++)
        {
            int index = i;
            var marker = new SquircleSurface
            {
                Width = 3,
                Height = 16,
                Radius = 1.5,
                Background = _theme.SectionMarker,
                Visibility = Visibility.Hidden,
                Margin = new Thickness(0, 0, 11, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var label = new TextBlock
            {
                Text = pages[i].Title,
                FontFamily = _font,
                FontSize = 13.5,
                Foreground = _theme.Muted,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Typo.Crisp(label);
            var cell = new Grid();
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cell.Children.Add(marker);
            Grid.SetColumn(label, 1);
            cell.Children.Add(label);
            var button = new SquircleButton(_theme)
            {
                Height = 40,
                Radius = 10,
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(13, 0, 12, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                NormalBackground = Brushes.Transparent,
                HoverBackground = _theme.RowTint,
                PressedBackground = _theme.RowHover,
                FocusRingBrush = _theme.FocusRing,
                Child = cell,
            };
            AutomationProperties.SetName(button, pages[i].Title);
            button.Click += (_, _) => SelectSection(index);
            _navButtons.Add(button);
            _navLabels.Add(label);
            _navSections.Add(pages[i].Content);
            nav.Children.Add(button);
        }
        var navColumn = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        navColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        navColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(nav, 0);
        navColumn.Children.Add(nav);
        var brand = new TextBlock
        {
            Text = $"{AppInfo.Name}  ·  {AppInfo.Version}",
            FontFamily = _font,
            FontSize = 11,
            Foreground = _theme.Muted,
            Margin = new Thickness(24, 0, 12, 18),
            Opacity = 0.85,
        };
        Typo.Crisp(brand);
        Grid.SetRow(brand, 1);
        navColumn.Children.Add(brand);
        var navPanel = new SquircleSurface
        {
            Background = _theme.NavPanel,
            Radius = 14,
            Margin = new Thickness(12, 12, 0, 12),
            Child = navColumn,
        };

        var scroll = new SquircleScrollViewer(content, _theme);
        _scroll = scroll;
        SelectSection(initial);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(202) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(navPanel, 0);
        body.Children.Add(navPanel);
        Grid.SetColumn(scroll, 1);
        body.Children.Add(scroll);

        var frame = new SquircleSurface
        {
            Background = _theme.Surface,
            BorderBrush = _theme.Divider,
            BorderThickness = new Thickness(1),
            Radius = 18,
            Margin = new Thickness(SnapFrame.CardMargin),
        };
        _frame = frame;
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(BuildTitleBar());
        var divider = new Border { Height = 1, Background = _theme.DividerFade };
        Grid.SetRow(divider, 1);
        layout.Children.Add(divider);
        Grid.SetRow(body, 2);
        layout.Children.Add(body);

        // 保存失败提示：浮在滚动区底部，不随内容滚走，也不占布局高度。
        _saveNotice = new TextBlock
        {
            Text = Loc.T("Settings could not be saved. Check disk space or permissions."),
            FontFamily = _font,
            FontSize = 12,
            Foreground = _theme.Danger,
            TextWrapping = TextWrapping.Wrap,
        };
        Typo.Crisp(_saveNotice);
        AutomationProperties.SetLiveSetting(_saveNotice, AutomationLiveSetting.Polite);
        _saveNoticeBox = new SquircleSurface
        {
            Background = _theme.Card,
            BorderBrush = _theme.Danger,
            BorderThickness = new Thickness(1),
            Radius = 10,
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(36, 0, 36, 20),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = _saveNotice,
        };
        Grid.SetRow(_saveNoticeBox, 2);
        layout.Children.Add(_saveNoticeBox);

        // 窗口按钮放在滚动内容之后：Tab 顺序先走设置项，最后才到最小化/关闭。
        var buttons = BuildWindowButtons();
        Grid.SetRow(buttons, 0);
        layout.Children.Add(buttons);

        AddResizeGrips(layout);
        frame.Child = layout;
        var root = new Grid();
        _shadow = new SquircleShadow(18, 18, 13, 4, dark ? 0.72 : 0.30);
        root.Children.Add(_shadow);
        root.Children.Add(frame);
        Content = root;

        // 主题/语言切换会关窗重开（_reopen）：恢复重开前的滚动位置与焦点，避免跳回顶部。
        Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (Math.Abs(_savedScrollOffset) > 0.5) _scroll.VerticalOffset = _savedScrollOffset;
            if (_pendingFocus == "theme") _themeCombo?.Focus();
            else if (_pendingFocus == "language") _languageCombo?.Focus();
            _pendingFocus = null;
        }), DispatcherPriority.Loaded);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            // 下拉面板打开或正在编辑数值框时，Escape 交给控件自己处理（收起面板 / 取消编辑），不直接关窗。
            if (Keyboard.FocusedElement is SquircleCombo { IsDropDownOpen: true }) return;
            if (Keyboard.FocusedElement is TextBox) return;
            e.Handled = true;
            Close();
        };
        _loading = false;
    }

    IntPtr _ownAppHandle;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _ownAppHandle = new WindowInteropHelper(this).Handle;
        WindowRules.RegisterOwnAppWindow(_ownAppHandle);
        HwndSource.FromHwnd(_ownAppHandle)!.AddHook(WndProc);
    }

    protected override void OnClosed(EventArgs e)
    {
        _flatTimer.Stop();
        WindowRules.UnregisterOwnAppWindow(_ownAppHandle);
        _ownAppHandle = IntPtr.Zero;
        base.OnClosed(e);
    }

    // ── 贴靠 / 最大化几何 ───────────────────────────────────
    //
    // 这扇窗没有标题栏却可以缩放，Windows 摆放它时仍按“带标准边框的窗口”算：最大化时矩形是整块显示器四边各多一截
    // 隐形边框（连任务栏一起盖住），贴靠时矩形是预览区那块，可卡片四周还留着阴影边。几何对账的纯计算在
    // Core/SnapFrame.cs，这里只负责接消息和改卡片留白。
    // 钩子顺序：HwndSource.AddHook 是插到最前面的，这里挂的钩子比 WPF 自己的先收到消息，别把 handled 置 true。

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case NativeMethods.WM_WINDOWPOSCHANGING when lParam != IntPtr.Zero:
                FitMaximize(lParam);
                break;
            case NativeMethods.WM_WINDOWPOSCHANGED:
                ScheduleFlat();
                break;
            case NativeMethods.WM_SETTINGCHANGE when (int)wParam == NativeMethods.SPI_SETWORKAREA:
                ScheduleFlat();   // 任务栏 / Dock 的占位变了，工作区跟着变
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// 最大化时 Windows 把无标题栏窗口铺满整块显示器（连任务栏和 Dock 一起盖住）；提议矩形一旦长这样，就改成工作区——
    /// 和带标题栏的窗口最大化后一样，也和“最大化”的贴靠预览重合。不用 WM_GETMINMAXINFO：那条给的是可见框架的尺寸，
    /// 系统还会按 WS_THICKFRAME 把窗口矩形往外再放大一圈边框；直接改 WINDOWPOS 才能把矩形本身钉在工作区上。
    /// </summary>
    void FitMaximize(IntPtr lParam)
    {
        var pos = Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(lParam);
        // 只动 z 序、只改位置或只改尺寸的调用，WINDOWPOS 里另一半坐标是旧值，不碰。
        if ((pos.flags & (NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE)) != 0) return;
        var display = Displays.FromWindow(pos.hwnd);
        var proposal = new RECT(pos.x, pos.y, pos.x + pos.cx, pos.y + pos.cy);
        if (!SnapFrame.LooksLikeMonitorWide(proposal, display.Bounds)) return;
        pos.x = display.Work.Left;
        pos.y = display.Work.Top;
        pos.cx = display.Work.Width;
        pos.cy = display.Work.Height;
        Marshal.StructureToPtr(pos, lParam, false);
    }

    void ScheduleFlat()
    {
        if (_ownAppHandle == IntPtr.Zero) return;
        _flatTimer.Stop();
        _flatTimer.Start();
        if (_flatCheckQueued) return;
        _flatCheckQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _flatCheckQueued = false;
            UpdateFlat();
        }));
    }

    /// <summary>
    /// 贴靠 / 最大化期间卡片贴满“窗口矩形 ∩ 工作区”（= 贴靠预览那块），不留阴影边，圆角照旧（用户：“圆角没了兄弟”）；
    /// 回到普通窗口恢复 18 DIU 留白。只认几何（矩形至少两条边贴着工作区），不看 IsWindowArranged：
    /// 从贴靠拖走时那个标记晚一拍才清，期间卡片会先缩后放跳一下（2026-12-27 日志里看到两次）。
    /// </summary>
    void UpdateFlat()
    {
        if (_ownAppHandle == IntPtr.Zero || WindowState == WindowState.Minimized) return;
        var display = Displays.FromWindow(_ownAppHandle);
        if (!NativeMethods.GetWindowRect(_ownAppHandle, out var rect)) return;
        double scale = DpiScale();
        bool flat = WindowState == WindowState.Maximized
                    || SnapFrame.LooksSnapped(rect, display.Work, SnapFrame.FrameTolerance(scale));
        if (flat != _flat)
        {
            _flat = flat;
            _shadow.Visibility = flat ? Visibility.Collapsed : Visibility.Visible;
            Log.Info($"Settings: card {(flat ? "flush" : "floating")} rect={rect} work={display.Work}");
        }
        var margin = flat ? SnapFrame.FlatMargin(rect, display.Work, scale) : new Thickness(SnapFrame.CardMargin);
        if (_frame.Margin != margin) _frame.Margin = margin;
    }

    double DpiScale()
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return scale > 0 && !double.IsNaN(scale) ? scale : 1;
    }

    /// <summary>
    /// 下次打开时恢复的普通位置和尺寸（DIU）。贴靠状态下关窗要记贴靠前的位置，不然下次打开会以贴靠时的尺寸出现；
    /// Windows 的 rcNormalPosition 存的就是它，用的是工作区坐标，要加回工作区相对显示器的偏移。
    /// </summary>
    Rect RestorableBounds()
    {
        var current = new Rect(Left, Top, Width, Height);
        if (_ownAppHandle == IntPtr.Zero || !IslandScreenState.SafeIsWindowArranged(_ownAppHandle)) return current;
        var placement = new NativeMethods.WINDOWPLACEMENT { length = Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>() };
        if (!NativeMethods.GetWindowPlacement(_ownAppHandle, ref placement)) return current;
        var r = placement.rcNormalPosition;
        if (r.Width <= 0 || r.Height <= 0) return current;
        var display = Displays.FromWindow(_ownAppHandle);
        double scale = DpiScale();
        return new Rect((r.Left + display.Work.Left - display.Bounds.Left) / scale,
            (r.Top + display.Work.Top - display.Bounds.Top) / scale, r.Width / scale, r.Height / scale);
    }

    /// <summary>“跟随系统”时 Windows 切换深浅色：Dock 刷新后通知设置窗重建，保留位置/滚动/焦点。</summary>
    internal void OnSystemThemeChanged()
    {
        if (_pendingFocus is not null) return; // 设置窗自己切换主题时已经安排了重开，避免连开两次
        if (_theme.IsDark == Theme.IsDark) return;
        _pendingFocus = "system";
        Dispatcher.BeginInvoke(new Action(_reopen), DispatcherPriority.Background);
    }

    Style BuildToolTipStyle()
    {
        var template = new ControlTemplate(typeof(ToolTip));
        var surface = new FrameworkElementFactory(typeof(SquircleSurface));
        surface.SetValue(SquircleSurface.BackgroundProperty, _theme.Card);
        surface.SetValue(SquircleSurface.BorderBrushProperty, _theme.Border);
        surface.SetValue(SquircleSurface.BorderThicknessProperty, new Thickness(1));
        surface.SetValue(SquircleSurface.RadiusProperty, 8.0);
        surface.SetValue(SquircleSurface.PaddingProperty, new Thickness(8, 5, 8, 5));
        surface.SetValue(MaxWidthProperty, 360.0);
        surface.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        template.VisualTree = surface;
        template.Seal();
        var style = new Style(typeof(ToolTip));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.ForegroundProperty, _theme.Text));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, _font));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
        style.Setters.Add(new Setter(ToolTipService.HasDropShadowProperty, false));
        style.Seal();
        return style;
    }

    void SelectSection(int index)
    {
        if (index < 0 || index >= _navSections.Count) return;
        var title = _navLabels[index].Text;
        if (_currentSection == title) return;
        _currentSection = title;
        _pageTitle.Text = title;
        for (int i = 0; i < _navButtons.Count; i++)
        {
            bool active = i == index;
            var button = _navButtons[i];
            var activeBrush = active ? _theme.Card : Brushes.Transparent;
            button.NormalBackground = activeBrush;
            button.Background = activeBrush;
            _navLabels[i].Foreground = active ? _theme.Text : _theme.Muted;
            _navLabels[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            if (button.Child is Grid cell && cell.Children.Count > 0 && cell.Children[0] is SquircleSurface marker)
                marker.Visibility = active ? Visibility.Visible : Visibility.Hidden;
        }
        while (_contentHost.Children.Count > 1) _contentHost.Children.RemoveAt(_contentHost.Children.Count - 1);
        _contentHost.Children.Add(_navSections[index]);
        if (_scroll is not null) _scroll.VerticalOffset = 0;
    }

    // ── 标题栏 / 窗口按钮 ─────────────────────────────────────

    UIElement BuildTitleBar()
    {
        var bar = new Grid { Background = Brushes.Transparent, Height = 64 };
        bar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(24, 0, 0, 0),
        };
        var iconBox = new SquircleSurface
        {
            Width = 30,
            Height = 30,
            Radius = 9,
            Background = _theme.Card,
            Padding = new Thickness(5),
            Margin = new Thickness(0, 0, 12, 0),
            Child = new Image
            {
                Source = LoadAppIcon(),
                Stretch = Stretch.Uniform,
            },
        };
        brand.Children.Add(iconBox);
        var title = new TextBlock
        {
            Text = Loc.T("Settings"),
            FontFamily = _font,
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.Text,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Typo.Crisp(title);
        brand.Children.Add(title);
        bar.Children.Add(brand);
        return bar;
    }

    UIElement BuildWindowButtons()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 16, 14, 0),
        };

        var minGlyph = new TextBlock
        {
            Text = "\uE921",
            FontFamily = Typo.Icons,
            FontSize = 11,
            Foreground = _theme.Muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var minimize = new SquircleButton(_theme)
        {
            Width = 32,
            Height = 32,
            Radius = 16,
            Background = Brushes.Transparent,
            NormalBackground = Brushes.Transparent,
            HoverBackground = _theme.CloseHover,
            PressedBackground = _theme.Border,
            Margin = new Thickness(0, 0, 4, 0),
            Child = minGlyph,
        };
        AutomationProperties.SetName(minimize, Loc.T("Minimize"));
        minimize.Click += (_, _) => WindowState = WindowState.Minimized;
        panel.Children.Add(minimize);

        var closeGlyph = new TextBlock
        {
            Text = "\uE8BB",
            FontFamily = Typo.Icons,
            FontSize = 11,
            Foreground = _theme.Muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var close = new SquircleButton(_theme)
        {
            Width = 32,
            Height = 32,
            Radius = 16,
            Background = Brushes.Transparent,
            NormalBackground = Brushes.Transparent,
            HoverBackground = _theme.CloseHover,
            PressedBackground = _theme.Border,
            // 必须拦住 MouseDown：标题栏的 DragMove 挂在冒泡上，不拦的话点叉会进入拖动、吞掉 MouseUp。
            SwallowMouseDown = true,
            Child = closeGlyph,
        };
        AutomationProperties.SetName(close, Loc.T("Close"));
        close.Click += (_, _) => Close();
        panel.Children.Add(close);
        return panel;
    }

    // ── 分组与行 ─────────────────────────────────────────────

    /// <summary>多张卡片纵向排列，卡片间统一 12 DIU 间距。</summary>
    FrameworkElement Cards(params FrameworkElement[] cards)
    {
        if (cards.Length == 1) return cards[0];
        var stack = new StackPanel();
        for (int i = 0; i < cards.Length; i++)
        {
            if (i > 0) cards[i].Margin = new Thickness(0, 12, 0, 0);
            stack.Children.Add(cards[i]);
        }
        return stack;
    }

    FrameworkElement Section(string heading, params UIElement[] rows)
    {
        var body = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            body.Children.Add(rows[i]);
            if (i < rows.Length - 1)
            {
                body.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(20, 0, 20, 0),
                    Background = _theme.DividerFade,
                });
            }
        }
        var card = new SquircleSurface
        {
            Background = _theme.Card,
            Radius = 16,
            Padding = new Thickness(0, 8, 0, 8),
            Child = body,
        };
        var group = new Grid();
        group.Children.Add(card);
        // 顶部内沿一道渐隐高光：收进圆角直边内，给白卡一点玻璃片的厚度，不做整圈线框。
        group.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(18, 0, 18, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Background = _theme.CardHighlight,
            IsHitTestVisible = false,
        });
        AutomationProperties.SetName(group, heading);
        return group;
    }

    Border DividerLine() => new()
    {
        Height = 1,
        Margin = new Thickness(20, 0, 20, 0),
        Background = _theme.DividerFade,
    };

    static StackPanel LabelStack(string title, string? description, FontFamily font, Brush text, Brush muted, double titleSize = 14)
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var label = new TextBlock
        {
            Text = title,
            FontFamily = font,
            FontSize = titleSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = text,
            TextWrapping = TextWrapping.Wrap,
        };
        Typo.Crisp(label);
        stack.Children.Add(label);
        if (!string.IsNullOrWhiteSpace(description))
        {
            var desc = new TextBlock
            {
                Text = description,
                FontFamily = font,
                FontSize = 12,
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0),
                LineHeight = 18,
            };
            Typo.Crisp(desc);
            stack.Children.Add(desc);
        }
        return stack;
    }

    FrameworkElement ControlRow(StackPanel left, FrameworkElement control, double minHeight = 66, Action? onClick = null)
    {
        var grid = new Grid { MinHeight = minHeight, Background = Brushes.Transparent };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        left.VerticalAlignment = VerticalAlignment.Center;
        left.Margin = new Thickness(14, 0, 0, 0);
        grid.Children.Add(left);
        control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = new Thickness(16, 0, 14, 0);
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        var host = new SquircleSurface
        {
            Radius = 12,
            Background = Brushes.Transparent,
            Margin = new Thickness(6, 2, 6, 2),
            Child = grid,
        };
        host.MouseEnter += (_, _) => { if (host.IsEnabled) host.Background = _theme.RowTint; };
        host.MouseLeave += (_, _) => host.Background = Brushes.Transparent;
        if (onClick is not null)
        {
            host.Cursor = Cursors.Hand;
            host.MouseLeftButtonUp += (_, e) =>
            {
                if (!host.IsEnabled) return;
                e.Handled = true;
                onClick();
            };
        }
        return host;
    }

    /// <summary>
    /// 整行可点的动作行（版本复制 / 打开仓库 / 软件更新等）：不再单独放小按钮，
    /// 行本身是透明按钮，整行悬停高亮、手型光标、点击执行；<paramref name="trailing"/> 仅作纯文字提示。
    /// </summary>
    FrameworkElement ClickableRow(FrameworkElement content, Action onClick, FrameworkElement? trailing = null, double minHeight = 66)
    {
        var grid = new Grid { MinHeight = minHeight, Background = Brushes.Transparent };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(content);
        if (trailing is not null)
        {
            trailing.VerticalAlignment = VerticalAlignment.Center;
            if (trailing is FrameworkElement fe) fe.IsHitTestVisible = false;
            trailing.Margin = new Thickness(16, 0, 0, 0);
            Grid.SetColumn(trailing, 1);
            grid.Children.Add(trailing);
        }
        var row = new SquircleButton(_theme)
        {
            Background = Brushes.Transparent,
            NormalBackground = Brushes.Transparent,
            HoverBackground = _theme.RowTint,
            PressedBackground = _theme.RowHover,
            Radius = 12,
            Margin = new Thickness(6, 2, 6, 2),
            Padding = new Thickness(14, 0, 14, 0),
            Cursor = Cursors.Hand,
            Child = grid,
        };
        row.Click += (_, _) =>
        {
            FlushApply();
            onClick();
        };
        return row;
    }

    FrameworkElement BuildToggleRow(string title, string? description, bool value, Action<bool> set)
    {
        var left = LabelStack(title, description, _font, _text, _subtle);
        var toggle = new SquircleToggle(_theme, value);
        AutomationProperties.SetName(toggle, title);
        if (!string.IsNullOrWhiteSpace(description)) AutomationProperties.SetHelpText(toggle, description);
        toggle.Changed += (_, _) =>
        {
            if (_loading) return;
            set(toggle.IsChecked);
            ApplyNow();
        };
        return ControlRow(left, toggle, onClick: () => { if (toggle.IsEnabled) toggle.IsChecked = !toggle.IsChecked; });
    }

    FrameworkElement BuildSliderRow(string title, string? description, double min, double max, double value, string unit,
        Action<double> onChanged, out SquircleSlider slider, out TextBox input)
    {
        var left = LabelStack(title, description, _font, _text, _subtle);
        slider = new SquircleSlider(_theme)
        {
            Minimum = min,
            Maximum = max,
            Step = 1,
            Value = value,
            Width = 168,
        };
        AutomationProperties.SetName(slider, title);
        if (!string.IsNullOrWhiteSpace(description)) AutomationProperties.SetHelpText(slider, description);
        input = new TextBox
        {
            Text = ((int)Math.Round(Math.Clamp(value, min, max), MidpointRounding.AwayFromZero)).ToString(),
            Width = 36,
            MinWidth = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            BorderThickness = new Thickness(0),
            BorderBrush = Brushes.Transparent,
            Background = Brushes.Transparent,
            Foreground = _theme.Text,
            CaretBrush = _theme.Text,
            SelectionBrush = _theme.Accent,
            FontFamily = _font,
            FontSize = 14,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            FocusVisualStyle = null,
        };
        InputMethod.SetIsInputMethodEnabled(input, false);
        TextOptions.SetTextFormattingMode(input, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(input, TextRenderingMode.Grayscale);
        var unitLabel = new TextBlock
        {
            Text = unit,
            FontFamily = _font,
            FontSize = 12,
            Foreground = _subtle,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(1, 0, 0, 0),
        };
        Typo.Crisp(unitLabel);
        var valueInner = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        valueInner.Children.Add(input);
        valueInner.Children.Add(unitLabel);
        // 数值直接以纯文字贴在滑块右侧，不再套一个像按钮的圆角输入框；
        // 非法输入改用红字 + 悬停范围提示反馈。
        var valueBox = new SquircleSurface
        {
            Width = 60,
            Height = 32,
            Radius = 0,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = valueInner,
        };

        var s = slider;
        var box = input;
        bool invalid = false, settingText = false;
        string RangeHint() => Loc.T("Enter a whole number between {0} and {1}", (int)min, (int)max);
        void SetText(string text)
        {
            settingText = true;
            box.Text = text;
            settingText = false;
        }
        void SetInvalid(bool on)
        {
            if (invalid == on) return;
            invalid = on;
            box.Foreground = on ? _theme.Danger : _theme.Text;
            valueBox.ToolTip = on ? RangeHint() : null;
        }
        string CurrentText() => ((int)Math.Round(s.Value, MidpointRounding.AwayFromZero)).ToString();
        bool CommitText(bool fromBlur)
        {
            if (double.TryParse(box.Text.Trim(), out double parsed) && !double.IsNaN(parsed) && !double.IsInfinity(parsed))
            {
                double v = Math.Clamp(Math.Round(parsed, MidpointRounding.AwayFromZero), min, max);
                SetInvalid(false);
                s.SetValue(v, notify: true);
                SetText(((int)Math.Round(s.Value, MidpointRounding.AwayFromZero)).ToString());
                return true;
            }
            // 非法输入不再静默回退：红边 + 悬停提示说明允许范围；失焦时恢复上次有效值。
            if (fromBlur)
            {
                SetText(CurrentText());
                SetInvalid(false);
            }
            else
            {
                SetInvalid(true);
                box.SelectAll();
            }
            return false;
        }

        AutomationProperties.SetName(box, title);
        AutomationProperties.SetHelpText(box, RangeHint());
        box.GotKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(new Action(() => box.SelectAll()), DispatcherPriority.Input);
        box.PreviewTextInput += (_, e) =>
        {
            foreach (char c in e.Text)
            {
                if (c < '0' || c > '9') { e.Handled = true; break; }
            }
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (CommitText(fromBlur: false)) Keyboard.ClearFocus();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                SetText(CurrentText());
                SetInvalid(false);
                Keyboard.ClearFocus();
            }
        };
        box.LostFocus += (_, _) => CommitText(fromBlur: true);
        box.TextChanged += (_, _) => { if (!settingText && invalid) SetInvalid(false); };

        s.ValueChanged += (_, _) =>
        {
            SetText(((int)Math.Round(s.Value, MidpointRounding.AwayFromZero)).ToString());
            SetInvalid(false);
            onChanged(s.Value);
        };

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Width = 236,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        right.Children.Add(s);
        right.Children.Add(valueBox);
        return ControlRow(left, right);
    }

    /// <summary>设置行里统一的“标签 + 下拉框”骨架；<paramref name="onPick"/> 只在选项真的变了时被调用。</summary>
    FrameworkElement ComboRow(string title, string? desc, IReadOnlyList<string> labels, int selected,
        Action<int> onPick, Action<SquircleCombo>? keep = null)
    {
        var left = LabelStack(title, desc, _font, _text, _subtle);
        var combo = new SquircleCombo(_theme, 236);
        AutomationProperties.SetName(combo, title);
        if (desc is not null) AutomationProperties.SetHelpText(combo, desc);
        combo.SetItems(labels, selected);
        keep?.Invoke(combo);
        combo.SelectionChanged += (_, _) =>
        {
            if (!_loading && combo.SelectedIndex >= 0) onPick(combo.SelectedIndex);
        };
        return ControlRow(left, combo, onClick: () => { if (combo.IsEnabled) combo.OpenDropDown(); });
    }

    /// <summary>
    /// 启动台分类顺序编辑器（用户 2026-12-27 加；2026-12-28 改成拖动排序）：每行一个分类，按住上下拖，
    /// 其他行实时让位，松手后写进 <see cref="DockSettings.LaunchpadCategoryOrder"/>。
    /// 「建议」固定在最上方，不参与这个列表。
    /// </summary>
    FrameworkElement BuildCategoryOrderRow()
    {
        const double rowHeight = 38, rowGap = 2, step = rowHeight + rowGap;
        var stack = new StackPanel { Margin = new Thickness(20, 14, 20, 14) };
        stack.Children.Add(LabelStack(Loc.T("Category order"), Loc.T("Drag to reorder"), _font, _text, _subtle));
        var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Background = Brushes.Transparent };
        stack.Children.Add(list);

        var order = new List<AppCategory>();
        var rows = new List<Grid>();
        int dragIndex = -1, targetIndex = -1;
        double startY = 0;
        bool moved = false;

        void ClearOffsets()
        {
            foreach (var row in rows)
            {
                if (row.RenderTransform is TranslateTransform offset) offset.Y = 0;
                row.Background = Brushes.Transparent;
                row.Opacity = 1;
                Panel.SetZIndex(row, 0);
            }
        }

        void Finish(bool commit)
        {
            if (dragIndex < 0) return;
            int from = dragIndex, to = targetIndex < 0 ? dragIndex : targetIndex;
            bool didMove = moved && commit && to != from;
            dragIndex = -1;
            targetIndex = -1;
            moved = false;
            ClearOffsets();
            if (!didMove) return;
            var item = order[from];
            order.RemoveAt(from);
            order.Insert(Math.Clamp(to, 0, order.Count), item);
            _settings.LaunchpadCategoryOrder = order.Select(AppCategories.Key).ToList();
            ApplyNow();
            Build();
        }

        void Build()
        {
            list.Children.Clear();
            rows.Clear();
            order.Clear();
            order.AddRange(AppCategories.Order(_settings.LaunchpadCategoryOrder));
            for (int i = 0; i < order.Count; i++)
            {
                var row = BuildOrderRow(order[i], i);
                rows.Add(row);
                list.Children.Add(row);
            }
        }

        Grid BuildOrderRow(AppCategory category, int index)
        {
            var offset = new TranslateTransform();
            var row = new Grid
            {
                Height = rowHeight,
                Margin = new Thickness(0, rowGap / 2, 0, rowGap / 2),
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll,
                RenderTransform = offset,
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock
            {
                Text = AppCategories.DisplayName(category),
                FontFamily = _font,
                FontSize = 14,
                Foreground = _text,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Typo.Crisp(name);
            row.Children.Add(name);
            var handle = new TextBlock
            {
                Text = "\uE700", // Segoe Fluent Icons：拖动手柄（三横线）
                FontFamily = Typo.Icons,
                FontSize = 12,
                Foreground = _theme.Text,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.6,
                Margin = new Thickness(8, 0, 6, 0),
            };
            Grid.SetColumn(handle, 1);
            row.Children.Add(handle);
            AutomationProperties.SetName(row, AppCategories.DisplayName(category));
            row.MouseEnter += (_, _) => { if (dragIndex < 0) row.Background = _theme.RowTint; };
            row.MouseLeave += (_, _) => { if (dragIndex < 0) row.Background = Brushes.Transparent; };

            row.MouseLeftButtonDown += (_, e) =>
            {
                if (dragIndex >= 0) return;
                dragIndex = index;
                targetIndex = index;
                startY = e.GetPosition(list).Y;
                moved = false;
                row.CaptureMouse();
                e.Handled = true;
            };
            row.MouseMove += (_, e) =>
            {
                if (dragIndex != index || !row.IsMouseCaptured) return;
                double y = e.GetPosition(list).Y;
                if (!moved && Math.Abs(y - startY) < 4) return;   // 阈值：手抖不算拖动
                moved = true;
                int target = Math.Clamp((int)Math.Floor(y / step), 0, order.Count - 1);
                targetIndex = target;
                // 被拖的行跟着鼠标走；中间的行按拖动方向让出一个位置
                offset.Y = y - startY;
                row.Background = _theme.RowHover;
                row.Opacity = 0.92;
                Panel.SetZIndex(row, 10);
                for (int k = 0; k < rows.Count; k++)
                {
                    if (k == index) continue;
                    var other = (TranslateTransform)rows[k].RenderTransform;
                    if (target > index && k > index && k <= target) other.Y = -step;
                    else if (target < index && k >= target && k < index) other.Y = step;
                    else other.Y = 0;
                }
            };
            row.MouseLeftButtonUp += (_, e) =>
            {
                if (dragIndex != index) return;
                e.Handled = true;
                row.ReleaseMouseCapture();
                Finish(commit: true);
            };
            row.LostMouseCapture += (_, _) =>
            {
                if (dragIndex != index) return;
                Finish(commit: true);
            };
            return row;
        }

        Build();
        return stack;
    }

    UIElement BuildIslandPositionRow()
    {
        string title = Loc.T("Music island position");
        string[] positions = ["auto", "top", "bottom"];
        var labels = new[] { Loc.T("Auto (follow Dock)"), Loc.T("Top"), Loc.T("Bottom") };
        int selected = Math.Max(0, Array.IndexOf(positions, DockSettings.NormalizeIslandPosition(_settings.IslandPosition)));
        return ComboRow(title, null, labels, selected, i =>
        {
            string pos = positions[i];
            if (DockSettings.NormalizeIslandPosition(_settings.IslandPosition) == pos) return;
            _settings.IslandPosition = pos;
            ScheduleApply();
        });
    }

    FrameworkElement BuildDesktopExitStyleRow()
    {
        string title = Loc.T("Desktop exit style");
        string[] styles = ["slide", "instant"];
        var labels = new[] { Loc.T("Slide out"), Loc.T("Instant hide") };
        int selected = Math.Max(0, Array.IndexOf(styles, DockSettings.NormalizeDesktopExitStyle(_settings.DesktopExitStyle)));
        return ComboRow(title, null, labels, selected, i =>
        {
            string style = styles[i];
            if (DockSettings.NormalizeDesktopExitStyle(_settings.DesktopExitStyle) == style) return;
            _settings.DesktopExitStyle = style;
            ScheduleApply();
        });
    }

    FrameworkElement BuildDisplayModeRow(Action onChanged)
    {
        string title = Loc.T("Display mode");
        string[] keys = ["always", "desktop", "auto"];
        var labels = new[] { Loc.T("Always shown"), Loc.T("Desktop only"), Loc.T("Auto hide") };
        string CurrentMode() => _settings.AutoHide ? "auto" : (_settings.ResidentOnMaximized ? "always" : "desktop");
        int selected = Math.Max(0, Array.IndexOf(keys, CurrentMode()));
        // 和其他选项行统一用下拉框（不再用分段按钮），整行可点展开。
        return ComboRow(title, null, labels, selected, i =>
        {
            if (keys[i] == CurrentMode()) return;
            if (keys[i] == "always") { _settings.AutoHide = false; _settings.ResidentOnMaximized = true; }
            else if (keys[i] == "desktop") { _settings.AutoHide = false; _settings.ResidentOnMaximized = false; }
            else { _settings.AutoHide = true; }
            ApplyNow();
            onChanged();
        });
    }

    UIElement BuildDockPositionRow()
    {
        string title = Loc.T("Dock position");
        string[] positions = ["top", "bottom"];
        var labels = new[] { Loc.T("Top"), Loc.T("Bottom") };
        int selected = Math.Max(0, Array.IndexOf(positions, DockSettings.NormalizePosition(_settings.Position)));
        return ComboRow(title, null, labels, selected, i =>
        {
            string pos = positions[i];
            if (DockSettings.NormalizePosition(_settings.Position) == pos) return;
            _settings.Position = pos;
            ScheduleApply();
        });
    }

    UIElement BuildThemeRow()
    {
        string title = Loc.T("Appearance mode");
        string[] modes = ["system", "light", "dark"];
        var labels = new[] { Loc.T("Follow system"), Loc.T("Light"), Loc.T("Dark") };
        int selected = Math.Max(0, Array.IndexOf(modes, DockSettings.NormalizeTheme(_settings.Theme)));
        return ComboRow(title, null, labels, selected, i =>
        {
            string mode = modes[i];
            if (DockSettings.NormalizeTheme(_settings.Theme) == mode) return;
            _settings.Theme = mode;
            _pendingFocus = "theme";
            ApplyNow();
            Dispatcher.BeginInvoke(new Action(_reopen), DispatcherPriority.Background);
        }, combo => _themeCombo = combo);
    }

    UIElement BuildLanguageRow()
    {
        string title = Loc.T("Language");
        var names = Loc.Languages.Select(Loc.LanguageName).ToList();
        int selected = Math.Max(0, Array.IndexOf(Loc.Languages, _settings.Language ?? ""));
        return ComboRow(title, null, names, selected, i =>
        {
            _settings.Language = Loc.Languages[i];
            ApplyNow();
            _pendingFocus = "language";
            Dispatcher.BeginInvoke(new Action(_reopen), DispatcherPriority.Background);
        }, combo => _languageCombo = combo);
    }

    UIElement BuildDisplayRow(List<Display> displays)
    {
        string title = Loc.T("Dock display");
        var choices = new List<(string Label, string Device)> { (Loc.T("Primary"), "") };
        for (int i = 0; i < displays.Count; i++)
        {
            if (displays[i].IsPrimary) continue;
            choices.Add((Displays.FriendlyName(displays[i], i), displays[i].DeviceName));
        }
        if (_settings.Display.Length > 0 && !choices.Any(c => string.Equals(c.Device, _settings.Display, StringComparison.OrdinalIgnoreCase)))
            choices.Add((Loc.T("{0} (disconnected)", _settings.Display), _settings.Display));

        var labels = choices.Select(c => c.Label).ToList();
        int selected = Math.Max(0, choices.FindIndex(c => string.Equals(c.Device, _settings.Display, StringComparison.OrdinalIgnoreCase)));
        return ComboRow(title, null, labels, selected, i =>
        {
            _settings.Display = choices[i].Device;
            ApplyNow();
        });
    }

    UIElement ActionRow(string text, Action action, Brush? foreground = null)
    {
        var label = new TextBlock
        {
            Text = text,
            FontFamily = _font,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = foreground ?? _theme.Text,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Typo.Crisp(label);
        var chevron = new TextBlock
        {
            Text = "\uE76C",
            FontFamily = Typo.Icons,
            FontSize = 12,
            Foreground = foreground ?? _theme.Muted,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Typo.Crisp(chevron);
        var row = ClickableRow(label, action, chevron);
        AutomationProperties.SetName(row, text);
        return row;
    }

    // ── 窗口缩放（无边框透明窗口，手动边缘/角落拖动）────────

    static readonly ControlTemplate TransparentThumbTemplate = CreateTransparentThumbTemplate();

    static ControlTemplate CreateTransparentThumbTemplate()
    {
        var template = new ControlTemplate(typeof(Thumb));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        template.VisualTree = border;
        template.Seal();
        return template;
    }

    void AddResizeGrips(Grid host)
    {
        const double edge = 5, corner = 12;
        Thumb Make(HorizontalAlignment h, VerticalAlignment v, Cursor cursor,
            bool left, bool top, bool right, bool bottom, double width, double height)
        {
            var thumb = new Thumb
            {
                HorizontalAlignment = h,
                VerticalAlignment = v,
                Cursor = cursor,
                Focusable = false,
                IsTabStop = false,
                // 用显式全透明模板替代系统/Fluent 默认 Thumb 模板：默认模板自带浅色底，
                // 即使 Opacity=0.01 也会在四个圆角缺口处露出一个浅色小方块（看着像直角阴影）。
                Template = TransparentThumbTemplate,
            };
            if (!double.IsNaN(width)) thumb.Width = width;
            if (!double.IsNaN(height)) thumb.Height = height;
            Grid.SetRowSpan(thumb, 3);
            Panel.SetZIndex(thumb, 50);
            thumb.DragDelta += (_, e) => ResizeBy(e.HorizontalChange, e.VerticalChange, left, top, right, bottom);
            return thumb;
        }

        host.Children.Add(Make(HorizontalAlignment.Left, VerticalAlignment.Stretch, Cursors.SizeWE, true, false, false, false, edge, double.NaN));
        host.Children.Add(Make(HorizontalAlignment.Right, VerticalAlignment.Stretch, Cursors.SizeWE, false, false, true, false, edge, double.NaN));
        host.Children.Add(Make(HorizontalAlignment.Stretch, VerticalAlignment.Top, Cursors.SizeNS, false, true, false, false, double.NaN, edge));
        host.Children.Add(Make(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, Cursors.SizeNS, false, false, false, true, double.NaN, edge));
        host.Children.Add(Make(HorizontalAlignment.Left, VerticalAlignment.Top, Cursors.SizeNWSE, true, true, false, false, corner, corner));
        host.Children.Add(Make(HorizontalAlignment.Right, VerticalAlignment.Top, Cursors.SizeNESW, false, true, true, false, corner, corner));
        host.Children.Add(Make(HorizontalAlignment.Left, VerticalAlignment.Bottom, Cursors.SizeNESW, true, false, false, true, corner, corner));
        host.Children.Add(Make(HorizontalAlignment.Right, VerticalAlignment.Bottom, Cursors.SizeNWSE, false, false, true, true, corner, corner));
    }

    void ResizeBy(double dx, double dy, bool left, bool top, bool right, bool bottom)
    {
        if (WindowState != WindowState.Normal) return;
        if (right) Width = Math.Max(MinWidth, Width + dx);
        if (bottom) Height = Math.Max(MinHeight, Height + dy);
        if (left)
        {
            double w = Math.Max(MinWidth, Width - dx);
            Left += Width - w;
            Width = w;
        }
        if (top)
        {
            double h = Math.Max(MinHeight, Height - dy);
            Top += Height - h;
            Height = h;
        }
    }

    // ── 应用防抖 ─────────────────────────────────────────────

    void ScheduleApply()
    {
        _pendingApply = true;
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    void FlushApply()
    {
        _applyTimer.Stop();
        if (!_pendingApply) return;
        _pendingApply = false;
        ShowSaveResult(_apply());
    }

    void ApplyNow()
    {
        _applyTimer.Stop();
        _pendingApply = false;
        ShowSaveResult(_apply());
    }

    internal void OnApplyResult(bool ok) => ShowSaveResult(ok);

    void ShowSaveResult(bool ok)
    {
        if (_saveNoticeBox is null) return;
        _saveNoticeBox.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
    }
}
