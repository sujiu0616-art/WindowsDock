using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using WindowsDock.Core;
using WindowsDock.Interop;
using static WindowsDock.Interop.NativeMethods;

namespace WindowsDock.UI;

/// <summary>
/// 启动台 = 对齐 macOS 26/27 的「应用」面板（Spotlight 的 Apps 视图取代了经典启动台）：
/// 一块悬浮在桌面上的近正方形圆角玻璃，桌面、Dock、任务栏都不压暗。顶栏左侧是搜索框（认拼音首字母：
/// 「wx」找得到「微信」）；下面**按分类分段**：最上方是固定的「建议」段（最常用，可在设置里关掉），
/// 其后每个分类一段，分类先后由设置里的顺序决定（默认 社交 → 信息与阅读 → 效率与财务 → 创意 → 开发工具 →
/// 娱乐 → 游戏 → 实用工具 → 其他）；每段内常用的应用排在前面 ——
/// 一行小标题 + 右侧「显示全部」+ 一行 <see cref="AppsPanelLayout.Columns"/>（随屏幕宽度 5–8）个图标 + 一条分隔线，
/// 连续滚动。回车启动，Esc、再按一次热键或点面板外面关闭。
///
/// 整个面板画在一扇透明的分层窗口里：打开前抓一帧面板那块屏幕、模糊成玻璃底（<see cref="ScreenFrost"/>），
/// 上面盖一层 <see cref="GlassStyle.AppsPanelTint"/>，再往上是内容。窗口矩形就是面板的矩形，
/// 四个圆角外是透明像素，系统会直接把那里的点击透给下面的窗口。
/// 投影单独放一扇对鼠标透明的窗口（<see cref="ShadowWindow"/>），所以点在投影带上也等于点在桌面上。
/// 尺寸全部来自 <see cref="AppsPanelLayout"/>（按面板宽度 W 换算，比例取自用户给的参考截图）。
///
/// 不做开合动画（用户要求"不要动画"；原启动台的卡顿来自整屏分层窗每帧重栅格化）。
/// </summary>
internal sealed class LaunchpadWindow : Window
{
    static readonly long _startedAt = Environment.TickCount64;   // 进程启动（类初始化）时刻，用于量"多久看到窗口"

    /// <summary>
    /// 滚轮平滑的时间常数（秒）：每帧把「当前偏移」按 (1 − e^(−dt/τ)) 追向累积目标（指数平滑）。
    /// 用户 2026-12-28："滚动很不丝滑优雅"——固定时长的 ease-out 每来一格就重启一次会顿，改成逐帧指数逼近后
    /// 持续滚动速度自然衔接，停下时收尾柔和，不会突然刹住。
    /// </summary>
    /// <summary>滚轮一格（Delta 120）滚过的距离（DIU）。</summary>
    const double WheelStep = 60;
    static readonly FontFamily Font = Typo.Ui;

    static readonly Brush DarkText = Frozen(0xF5, 0xF5, 0xF7);
    static readonly Brush LightText = Frozen(0x1D, 0x1D, 0x1F);
    static readonly Brush DarkSubtle = Frozen(0xAD, 0xAD, 0xB4);
    static readonly Brush LightSubtle = Frozen(0x6E, 0x6E, 0x73);
    static readonly Brush DarkHover = Frozen(0xFF, 0xFF, 0xFF, 0x0F);
    static readonly Brush LightHover = Frozen(0x00, 0x00, 0x00, 0x16);
    static readonly Brush DarkSelected = Frozen(0xFF, 0xFF, 0xFF, 0x1C);
    static readonly Brush LightSelected = Frozen(0x00, 0x00, 0x00, 0x24);
    static readonly Brush DarkOutline = Frozen(0xFF, 0xFF, 0xFF, 0x24);
    static readonly Brush LightOutline = Frozen(0x00, 0x00, 0x00, 0x1F);
    static readonly Brush DarkDivider = MakeDivider(0xFF, 0xFF, 0xFF, 0x1F);
    static readonly Brush LightDivider = MakeDivider(0x00, 0x00, 0x00, 0x14);

    /// <summary>分隔线：中间实、两端渐隐到透明（用户 2026-12-27："启动台内的横线两边渐变的"）。</summary>
    static Brush MakeDivider(byte r, byte g, byte b, byte a)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, r, g, b), 0),
                new GradientStop(Color.FromArgb(a, r, g, b), 0.12),
                new GradientStop(Color.FromArgb(a, r, g, b), 0.88),
                new GradientStop(Color.FromArgb(0, r, g, b), 1),
            },
        };
        brush.Freeze();
        return brush;
    }
    static readonly Brush DarkRim = Frozen(0xFF, 0xFF, 0xFF, 0x38);
    static readonly Brush LightRim = Frozen(0x00, 0x00, 0x00, 0x1F);
    static readonly Brush DarkThumb = Frozen(0xFF, 0xFF, 0xFF, 0x59);
    static readonly Brush LightThumb = Frozen(0x00, 0x00, 0x00, 0x52);
    // 搜索框的底和描边。要一眼看出是个框：底比面板亮一截（深色 10% 白再压一层黑，浅色近白），描边 1px 实线。
    // 第一版底色只有 8% 白、描边 20%，在深色玻璃上根本看不出来，用户看到的就是"一条线"。
    static readonly Brush DarkSearchField = Frozen(0x2A, 0x2B, 0x31);
    static readonly Brush LightSearchField = Frozen(0xFF, 0xFF, 0xFF);
    static readonly Brush DarkSearchBorder = Frozen(0x59, 0x5A, 0x62);
    static readonly Brush LightSearchBorder = Frozen(0xB8, 0xB9, 0xC2);
    // 格子底色：透明但非 null，空白处才接得住鼠标（滚轮 / 悬停都靠它）
    static readonly Brush PassThrough = Frozen(0, 0, 0, 1);

    static LaunchpadWindow? _open;     // 当前正在显示的面板（隐藏复用时置回 null）
    static LaunchpadWindow? _reuse;    // 隐藏待复用的面板（最多保留 60 秒，期间不持有鼠标钩子；60s 无操作即销毁释放磁贴树）
    static bool _openNotified;         // 保证 OpenChanged(true/false) 成对且只发一次
    static readonly bool Standalone = Environment.GetCommandLineArgs().FirstOrDefault() == "--launchpad";
    // 略短于 Dock 的 45s 延迟内存清理：先销毁隐藏的磁贴树，45s 那次紧凑 GC 才能把视觉效果连同托管对象一起收走。
    static readonly TimeSpan ReuseIdleTimeout = TimeSpan.FromSeconds(40);
    /// <summary>最近一次"点外面关掉"的时刻（TickCount64）：Dock 启动台按钮在鼠标松开时据此防止立刻又打开。</summary>
    static long _outsideDismissAt;

    /// <summary>面板打开 / 关闭时通知 Dock（见 DockWindow.OnLaunchpadOpenChanged）。</summary>
    public static event Action<bool>? OpenChanged;

    readonly ShadowWindow _shadow;
    readonly Display _display;
    readonly AppsPanelLayout _layout;
    readonly Image _frost = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    readonly TextBox _search;
    readonly TextBlock _placeholder;
    readonly SquircleSurface _appsTab, _filesTab;
    readonly TextBlock _appsTabLabel, _filesTabLabel;
    readonly Brush _tabActiveFill, _tabActiveBorder;
    readonly TextBlock _message;
    readonly AppList _list;
    readonly SquircleSurface _thumb;
    readonly Grid _listHost = new();
    CancellationTokenSource _cancel = new();
    readonly Brush _text, _subtle, _tileHover, _tileSelected, _tileOutline, _divider;
    readonly Dictionary<LaunchpadEntry, List<TileView>> _tilesByEntry = new();
    /// <summary>启动台当前页：false = 应用，true = 桌面文件（只读收纳，按类型 + 名称排序）。</summary>
    bool _filesPage;
    bool _filesLoaded;
    List<LaunchpadEntry> _desktopFiles = [];
    // 启动台设置（设置窗口里可改；每次打开窗口时用缓存值先画、后台重读再按需刷新）
    bool _showSuggestions = true;
    List<AppCategory> _categoryOrder = AppCategories.Order(null);
    readonly bool _dark;
    /// <summary>常用排序：键 → 名次（<see cref="LaunchStats.Top"/> 的顺序，越小越常用；没记录的不在表里）。</summary>
    readonly Dictionary<string, int> _usageRank = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>建议段最多放几个（一行，比分类段多一个；2026-12-28 用户"多加一个"）。</summary>
    int SuggestionCount => _layout.SuggestionColumns;

    /// <summary>一段：一个分类（或建议）里这次要显示的那几个应用。</summary>
    sealed record Section(AppCategory? Category, string Title, List<LaunchpadEntry> Entries)
    {
        /// <summary>这一段是全展开（多行）还是只放一行。</summary>
        public bool Expanded { get; set; }

        /// <summary>轻量段（「建议」）：只把图标/行高/字号缩一档，列数和列位与下方分类严格一致（评审：列不能错开）。</summary>
        public bool Compact { get; init; }
    }

    List<LaunchpadEntry> _all = [];
    List<Section> _sections = [];
    /// <summary>当前所有显示着的格子，按显示顺序排（键盘选择按它走）。</summary>
    List<LaunchpadEntry> _results = [];
    int _selected = -1;        // 在 _results 里的序号；-1 = 没选中（打开时不该有一格自己亮着）
    int _hovered = -1;
    /// <summary>展开着的分类（各段的「显示全部 / 收起」改这一份；空 = 每类一行）。</summary>
    readonly HashSet<AppCategory> _expandedCategories = [];
    ScrollViewer? _scroll;
    // 平滑滚动：滚轮/键盘/自动滚进视野都走这里。目标累积，动画只把「当前真实偏移」追向目标。
    readonly SmoothScrollMotion _scrollMotion = new();
    long _scrollLastTick;
    bool _scrollAnimating;
    PopMenu? _menu;
    readonly List<ShellNewMenu> _newMenuSessions = [];
    bool _dialogOpen;          // 选图标的文件对话框开着：焦点在它那里，不算"点到了外面"
    bool _scanning = true;
    bool _shown;
    bool _closing;
    IntPtr _hwnd;
    OutsideClickWatcher? _outsideWatch;
    long _openStartTick = Environment.TickCount64;   // 构造 / 复用打开时刻，量面板多久出来
    bool _forceClose;                                // 真正销毁窗口（区别于关闭时先隐藏复用）
    System.Windows.Threading.DispatcherTimer? _reuseTimer;

    readonly System.Windows.Threading.DispatcherTimer _closeWatchdog = new() { Interval = TimeSpan.FromMilliseconds(700) };

    LaunchpadWindow()
    {
        // 配色跟系统主题走（macOS 的面板也是）：深色 = 暗玻璃 + 白字，浅色 = 白玻璃 + 深字。
        bool dark = Theme.IsDark && !Environment.GetCommandLineArgs().Contains("--light");
        _dark = dark;
        _text = dark ? DarkText : LightText;
        _subtle = dark ? DarkSubtle : LightSubtle;
        _tileHover = dark ? DarkHover : LightHover;
        _tileSelected = dark ? DarkSelected : LightSelected;
        _tileOutline = dark ? DarkOutline : LightOutline;
        _divider = dark ? DarkDivider : LightDivider;
        _tabActiveFill = dark ? Frozen(0xFF, 0xFF, 0xFF, 0x26) : Frozen(0xFF, 0xFF, 0xFF, 0xE6);
        _tabActiveBorder = dark ? DarkOutline : LightSearchBorder;
        var thumb = dark ? DarkThumb : LightThumb;

        // 启动台设置与常用排序先套进程内缓存（避免在 UI 线程同步拿全局配置锁读盘 + EnumWindows 解析应用身份）；
        // 精确的磁盘配置与运行中应用列表在后台读，回来有变化再刷新。
        ApplyCachedPrefs();

        // 面板开在指针所在的那块屏上（mac 也是如此），没有指针就开在主屏；尺寸按那块屏的工作区算。
        _display = GetCursorPos(out var cursor) ? Displays.FromPoint(cursor) : Displays.Primary();
        _layout = AppsPanelLayout.ForWorkArea(_display.Work.Width / _display.Scale, _display.Work.Height / _display.Scale,
            _display.Bounds.Width / _display.Scale);
        LaunchpadModel.SetTargetDisplay(_display);
        _shadow = new ShadowWindow(_layout, dark ? 0.34 : 0.17);

        Typo.Crisp(this);
        Title = "WindowsDock Launchpad";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;                 // 半透明的图标、文字、玻璃
        Background = null;                         // 圆角外是透明像素：点击直接透给下面的窗口
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;                             // 先躲在屏幕外，定位在 SourceInitialized 里做
        Top = -32000;
        Width = _layout.Width;
        Height = _layout.Height;

        // ── 顶栏：左边搜索框（占位文字就是标题"应用"），右边留空 ──
        _search = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = _text,
            CaretBrush = _text,
            SelectionBrush = _tileSelected,
            FontFamily = Font,
            FontSize = _layout.SearchTextSize,
            Padding = new Thickness(0),
            MaxLength = 40,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        TextOptions.SetTextFormattingMode(_search, TextFormattingMode.Display);
        _search.TextChanged += (_, _) => OnSearchChanged();

        _placeholder = new TextBlock
        {
            Text = Loc.T("Apps"),
            Foreground = _subtle,
            FontFamily = Font,
            FontSize = _layout.SearchTextSize,
            Margin = new Thickness(2, 0, 0, 0), // 让开光标，否则插在第一笔上
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        var searchGlyph = new TextBlock
        {
            Text = "\uE721", // Segoe Fluent Icons: 放大镜
            FontFamily = Typo.Icons,
            FontSize = _layout.SearchIconSize,
            Foreground = _subtle,
            Margin = new Thickness(0, 0, _layout.SearchTextSize * 0.5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        // 搜索框是一个**真正的框**（圆角底 + 细描边），不是标题下的一条线（用户 2026-12-27："搜索框不能缺"）
        var field = new Grid();
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(searchGlyph, 0);
        Grid.SetColumn(_placeholder, 1);
        Grid.SetColumn(_search, 1);
        field.Children.Add(searchGlyph);
        field.Children.Add(_placeholder);
        field.Children.Add(_search); // 放在占位文字上面，才点得到、输得进

        var searchBox = new SquircleSurface
        {
            Height = _layout.SearchHeight,
            Radius = _layout.SearchHeight / 2,
            Background = dark ? DarkSearchField : LightSearchField,
            BorderBrush = dark ? DarkSearchBorder : LightSearchBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(_layout.SearchHeight * 0.42, 0, _layout.SearchHeight * 0.42, 0),
            Child = field,
            VerticalAlignment = VerticalAlignment.Center,
        };

        // 行 0 的高度已经含上下留白（HeaderHeight = pad + SearchHeight + pad），这里不能再加 HeaderPad 上边距：
        // 之前重复加了一次，搜索框被往下顶 HeaderPad，底边正好压在下一行的分隔线上（用户："和搜索框重合了"）。
        // 左右用 ContentInset（首/末图标外沿），搜索框两端与分类标题、「显示全部」对齐（评审第 3 条）。
        // 用户 2026-12-28：搜索框**外面**左侧放 WindowsDock 自己的线稿轮廓（无底板）；右侧不再放按钮（展开全部已删）。
        var header = new Grid { Height = _layout.HeaderHeight };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchBox.Margin = new Thickness(_layout.ContentInset, 0, 8, 0);
        header.Children.Add(searchBox);

        double brandSize = _layout.SearchHeight * 1.05;
        if (LoadBrandGlyph(dark) is { } brand)
        {
            // 视觉居中在「面板左边 → 搜索框左边」这块留白里：几何中点再往左让一点，
            // 因为面板最左上角是圆角（curved 掉的那块空着），严格取中点看起来会偏右/偏挤。
            double brandLeft = Math.Max(0, (_layout.ContentInset - brandSize) / 2 - _layout.Radius * 0.12);
            var brandImage = new Image
            {
                Source = brand,
                Width = brandSize,
                Height = brandSize,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(brandLeft, 0, 0, 0),
                IsHitTestVisible = false,
            };
            RenderOptions.SetBitmapScalingMode(brandImage, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(brandImage, AppInfo.Name);
            header.Children.Add(brandImage);
        }

        // ── 顶栏右侧页面切换：应用 / 桌面文件（只读收纳桌面普通文件与文件夹）──
        double tabHeight = _layout.SearchHeight;
        TextBlock MakeTabLabel(string text)
        {
            var label = new TextBlock
            {
                Text = text,
                FontFamily = Font,
                FontSize = _layout.SearchTextSize * 0.92,
                Foreground = _subtle,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            Typo.Crisp(label);
            return label;
        }
        SquircleSurface MakeTab(TextBlock label, bool active, Action onClick)
        {
            var tab = new SquircleSurface
            {
                Height = tabHeight,
                Radius = tabHeight / 2,
                Padding = new Thickness(tabHeight * 0.55, 0, tabHeight * 0.55, 0),
                Margin = new Thickness(6, 0, 0, 0),
                Background = active ? _tabActiveFill : Brushes.Transparent,
                BorderBrush = active ? _tabActiveBorder : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Child = label,
                VerticalAlignment = VerticalAlignment.Center,
            };
            tab.MouseEnter += (_, _) =>
            {
                bool selected = tab == _appsTab ? !_filesPage : _filesPage;
                if (!selected) tab.Background = _tileHover;
            };
            tab.MouseLeave += (_, _) => SyncTabs();
            tab.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
            return tab;
        }
        _appsTabLabel = MakeTabLabel(Loc.T("Apps"));
        _filesTabLabel = MakeTabLabel(Loc.T("Files"));
        _appsTab = MakeTab(_appsTabLabel, true, () => SetPage(false));
        _filesTab = MakeTab(_filesTabLabel, false, () => SetPage(true));
        var tabs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, _layout.ContentInset, 0),
        };
        tabs.Children.Add(_appsTab);
        tabs.Children.Add(_filesTab);
        Grid.SetColumn(tabs, 1);
        header.Children.Add(tabs);
        SyncTabs();

        // ── 列表：按分类分段，只把看得见的那几段放进可视树（虚拟化）──
        // ItemsControl 默认模板里没有 ScrollViewer：要滚动必须自己把它包进一个 ScrollViewer，
        // 并用 VirtualizingStackPanel 当 ItemsPanel（否则所有段一次性全实例化）。
        // 2026-12-27 重写时漏了这两行，结果面板完全滚不动。
        _list = new AppList
        {
            Width = _layout.Columns * _layout.ColumnPitch,
            HorizontalAlignment = HorizontalAlignment.Left,
            // 网格居中（列距撑满窗口宽，两边留白对称 —— 用户 2026-12-27："图标居中 别靠左"）
            Margin = new Thickness(_layout.GridInset, 0, 0, 0),
            Focusable = false,
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel))),
        };
        ScrollViewer.SetCanContentScroll(_list, true);
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Standard);
        VirtualizingPanel.SetScrollUnit(_list, ScrollUnit.Pixel);

        _message = new TextBlock
        {
            Text = Loc.T("Loading…"),
            Foreground = _subtle,
            FontFamily = Font,
            FontSize = _layout.TextSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        // 右侧细滚动条（只指示，不拖动）
        _thumb = new SquircleSurface
        {
            Width = 6,
            Radius = 3,
            Background = thumb,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 6, 0),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        // 列表的滚动容器：系统滚动条藏掉（用上面那条细的），只响应程序设置的偏移
        var scroller = new ScrollViewer
        {
            Content = _list,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Focusable = false,
            Padding = new Thickness(0, _layout.ListTopPad, 0, 0),
        };
        _listHost.Children.Add(scroller);
        _listHost.Children.Add(_message);
        _listHost.Children.Add(_thumb);
        // _scroll 在构造函数就赋值，并在首帧渲染前把底部渐隐 OpacityMask 挂好：
        // 等 OnContentRendered 再挂会先画出一帧无渐隐的列表、下一帧才加上渐隐（用户看到"渐变阴影延迟出现"）。
        _scroll = scroller;
        // 事件订阅只挂一次（窗口复用时 OnContentRendered 可能多次触发，不能在那里 +=）
        _scroll.ScrollChanged += (_, _) => UpdateThumb();
        _listHost.SizeChanged += (_, _) => { UpdateThumb(); UpdateListFade(); };
        _list.SizeChanged += (_, _) => UpdateThumb();
        double initialHostHeight = Math.Max(0, _layout.Height - _layout.HeaderHeight - 1);
        UpdateListFade(initialHostHeight);

        // 顶栏下的分隔线（搜索框在自己的留白里，线在留白之下）
        var headerLine = new Border { Height = 1, Background = _divider, Margin = new Thickness(_layout.ContentInset, 0, _layout.ContentInset, 0) };

        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_layout.HeaderHeight) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(header, 0);
        Grid.SetRow(headerLine, 1);
        Grid.SetRow(_listHost, 2);
        content.Children.Add(header);
        content.Children.Add(headerLine);
        content.Children.Add(_listHost);

        // ── 面板本体：磨砂底 + 着色 + 内容，整块裁成连续圆角；描边最后画 ──
        // 着色层有真实的画刷，所以面板里的空白处都接得住鼠标；四角之外没有像素，点击自然透下去。
        var panel = new Grid
        {
            Width = _layout.Width,
            Height = _layout.Height,
            Clip = Squircle.Create(new Rect(0, 0, _layout.Width, _layout.Height), _layout.Radius),
        };
        panel.Children.Add(_frost);
        panel.Children.Add(new Border { Background = Frozen(GlassStyle.AppsPanelTint(dark)) });
        panel.Children.Add(content);
        panel.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Squircle.Create(new Rect(0.5, 0.5, _layout.Width - 1, _layout.Height - 1), _layout.Radius - 0.5),
            Stroke = dark ? DarkRim : LightRim,
            StrokeThickness = 1,
            IsHitTestVisible = false,
        });
        // 「文件」页在空白处右键：弹出和桌面右键对齐的系统「新建」子菜单（见 Core/ShellNewMenu.cs）。
        // 磁贴自己处理了右键（args.Handled=true），事件不会再冒到这里。
        panel.MouseRightButtonUp += (_, args) =>
        {
            if (!_filesPage || _search.IsMouseOver) return;
            args.Handled = true;
            ShowFilesBackgroundMenu();
        };
        Content = panel;

        // Win+D / 显示桌面 会把面板也最小化：macOS 这种情况下就是直接关掉。
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) Close();
        };

        _closeWatchdog.Tick += (_, _) =>
        {
            _closeWatchdog.Stop();
            if (IsVisible) CloseNow();
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        _prefsTask = RefreshUiPrefsAsync();
    }

    // 启动台设置与常用排序的进程内缓存：后台读一次全局配置（带互斥锁读盘）和运行中窗口身份解析，下次打开直接用。
    static readonly object _prefsGate = new();
    static bool _prefsSuggestions = true;
    static List<AppCategory> _prefsOrder = AppCategories.Order(null);
    static string[] _prefsUsageKeys = [];
    int _prefsVersion;
    /// <summary>当前这次打开对应的偏好加载任务：Start 在首次布局前 await 它，避免首帧用旧偏好画出后又整棵重建。</summary>
    Task _prefsTask = Task.CompletedTask;

    void SyncTabs()
    {
        bool appsActive = !_filesPage;
        _appsTab.Background = appsActive ? _tabActiveFill : Brushes.Transparent;
        _appsTab.BorderBrush = appsActive ? _tabActiveBorder : Brushes.Transparent;
        _filesTab.Background = appsActive ? Brushes.Transparent : _tabActiveFill;
        _filesTab.BorderBrush = appsActive ? Brushes.Transparent : _tabActiveBorder;
        _appsTabLabel.Foreground = appsActive ? _text : _subtle;
        _filesTabLabel.Foreground = appsActive ? _subtle : _text;
        _placeholder.Text = Loc.T(appsActive ? "Apps" : "Files");
    }

    void SetPage(bool files)
    {
        if (_filesPage == files && (!files || _filesLoaded)) return;
        bool needLoad = files && !_filesLoaded;
        _filesPage = files;
        if (needLoad) _scanning = true;  // 压住清空搜索词触发的 ApplyFilter，等桌面扫描完成再一次性分段
        _search.Text = "";
        _placeholder.Visibility = Visibility.Visible;
        _selected = -1;
        _hovered = -1;
        SyncTabs();
        if (needLoad) LoadDesktopFiles();
        else { _scanning = false; ApplyFilter(); }
    }

    /// <summary>切到「文件」页时后台只读扫一次桌面；不碰用户文件的移动、重命名或删除。</summary>
    async void LoadDesktopFiles()
    {
        var token = _cancel.Token;
        _filesLoaded = true;
        _scanning = true;
        _message.Text = Loc.T("Loading…");
        _message.Visibility = Visibility.Visible;
        try
        {
            _desktopFiles = await Task.Run(() => DesktopFiles.Scan(LaunchpadModel.IconSize, token), token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { Log.Error(ex, "Scanning Desktop files"); }
        if (token.IsCancellationRequested || _closing || !_filesPage) return;
        _scanning = false;
        ApplyFilter();
    }

    void ApplyPrefsToFields(bool suggestions, List<AppCategory> order, IEnumerable<string> usageKeys)
    {
        _showSuggestions = suggestions;
        _categoryOrder = order;
        _usageRank.Clear();
        int rank = 0;
        foreach (string key in usageKeys) _usageRank[key] = rank++;
        _prefsSig = suggestions + "|" + string.Join(",", order) + "|" + string.Join(",", _usageRank.Keys);
    }

    // 上次 Rebuild 时的列表构建指纹：复用重开时若搜索为空、全部分类收起、条目引用与显示偏好都没变，
    // 直接保留现有磁贴视觉树（不再 _list.Items.Clear() 整棵销毁重建），把重开耗时压到只剩抓屏 + Show。
    string? _builtQuery, _builtPrefsSig, _prefsSig;
    bool _builtExpandedAny, _builtFilesPage, _lastOpenReusedList;
    List<LaunchpadEntry>? _builtEntries;

    bool TryReuseBuiltList(List<LaunchpadEntry> next)
    {
        var prev = _builtEntries;
        bool ok = _list.Items.Count > 0 && prev is not null
                  && string.IsNullOrEmpty(_builtQuery)
                  && !_builtExpandedAny
                  && string.Equals(_builtPrefsSig, _prefsSig, StringComparison.Ordinal)
                  && _builtFilesPage == _filesPage
                  && prev.Count == next.Count;
        if (ok)
        {
            for (int i = 0; i < next.Count; i++)
                if (!ReferenceEquals(prev![i], next[i])) { ok = false; break; }
        }
        if (!ok)
        {
            _lastOpenReusedList = false;
            return false;
        }
        _selected = -1;
        _hovered = -1;
        // 复用旧视觉树时，45s 清理断开的图标已由 FillCachedIcons 从磁盘填回，同步刷到格子上。
        foreach (var entry in next)
            if (_tilesByEntry.TryGetValue(entry, out var tiles))
                foreach (var tile in tiles) tile.SetIcon(entry.Icon);
        ApplyStates();
        _message.Text = Loc.T("No Results");
        _message.Visibility = _results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ScrollTo(0, smooth: false);
        Dispatcher.BeginInvoke(new Action(UpdateThumb), System.Windows.Threading.DispatcherPriority.Loaded);
        _lastOpenReusedList = true;
        return true;
    }

    void ApplyCachedPrefs()
    {
        lock (_prefsGate)
            ApplyPrefsToFields(_prefsSuggestions, new List<AppCategory>(_prefsOrder), _prefsUsageKeys);
    }

    async Task RefreshUiPrefsAsync()
    {
        int version = ++_prefsVersion;
        try
        {
            var loaded = await Task.Run(() =>
            {
                var settings = DockConfig.LoadOrCreate().Settings;
                var order = AppCategories.Order(settings.LaunchpadCategoryOrder);
                string[] keys = LaunchStats.Top(256, LaunchStats.RunningApps()).ToArray();
                return (Suggestions: settings.LaunchpadSuggestions, Order: order, Keys: keys);
            });
            lock (_prefsGate)
            {
                _prefsSuggestions = loaded.Suggestions;
                _prefsOrder = loaded.Order;
                _prefsUsageKeys = loaded.Keys;
            }
            await Dispatcher.InvokeAsync(() =>
            {
                if (_forceClose || version != _prefsVersion) return;
                bool changed = _showSuggestions != loaded.Suggestions
                               || !_categoryOrder.SequenceEqual(loaded.Order)
                               || !_usageRank.Keys.SequenceEqual(loaded.Keys);
                ApplyPrefsToFields(loaded.Suggestions, loaded.Order, loaded.Keys);
                // 仅在还没输入搜索/键盘选中时重排，避免用户已操作时被列表刷新打断
                if (changed && !_filesPage && !_closing && IsVisible && _search.Text.Length == 0 && _selected < 0)
                    ApplyFilter(preserveScroll: true);
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Loading launchpad display preferences");
        }
    }

    static void SetOpenNotified(bool open)
    {
        if (_openNotified == open) return;
        _openNotified = open;
        OpenChanged?.Invoke(open);
    }

    // ───────────────────────── 打开 / 关闭 ─────────────────────────

    /// <summary>启动台当前是否开着（F4 用来做开关）。</summary>
    public static bool IsOpen => _open is not null;

    /// <summary>关掉当前打开的启动台（没有就什么也不做）。</summary>
    public static void CloseIfOpen() => _open?.Close();

    /// <summary>
    /// 刚才是被"点外面"关掉的吗（600ms 内）？Dock 的启动台按钮在鼠标松开时调：
    /// 按下那一下已经被全局鼠标钩子把启动台关了，松开时不能再 Open() 回来（否则点按钮关不掉）。
    /// </summary>
    public static bool ConsumeOutsideDismiss()
    {
        long at = Interlocked.Read(ref _outsideDismissAt);
        if (at == 0 || Environment.TickCount64 - at > 600) return false;
        Interlocked.Exchange(ref _outsideDismissAt, 0);
        return true;
    }

    /// <summary>启动台当前是不是停在「文件」页（F3 用来做文件页开关）。</summary>
    public static bool IsShowingFiles => _open?._filesPage == true;

    /// <summary>把已经打开的启动台切到「文件」页。</summary>
    public static void ShowFilesPage()
    {
        if (_open is not { } existing) return;
        existing.Activate();
        existing.SetPage(true);
    }

    /// <summary>把已经打开的启动台切回「应用」页（F4 在文件页时先回应用页，再按一次才收起）。</summary>
    public static void ShowAppsPage()
    {
        if (_open is not { } existing) return;
        existing.Activate();
        existing.SetPage(false);
    }

    /// <summary>打开启动台（Dock 以后的入口）：同时只许有一个；优先复用隐藏缓存的实例。</summary>
    public static LaunchpadWindow Open(bool filesPage = false)
    {
        if (_open is { } existing)
        {
            existing.Activate();
            if (filesPage) existing.SetPage(true);
            return existing;
        }
        if (_reuse is { } cached)
        {
            _reuse = null;
            bool dark = Theme.IsDark && !Environment.GetCommandLineArgs().Contains("--light");
            bool sameDisplay = GetCursorPos(out var cursor)
                && Displays.FromPoint(cursor) is var nowDisplay
                && nowDisplay.Bounds.Equals(cached._display.Bounds)
                && Math.Abs(nowDisplay.Scale - cached._display.Scale) < 1e-6;
            if (!Standalone && dark == cached._dark && sameDisplay)
            {
                _open = cached;
                cached.Reopen(filesPage);
                return cached;
            }
            cached.CloseForReal();
        }
        var window = new LaunchpadWindow();
        _open = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_open, window)) _open = null;
            if (ReferenceEquals(_reuse, window)) _reuse = null;
            SetOpenNotified(false);
        };
        window.Start(filesPage);
        return window;
    }

    /// <summary>
    /// <c>--launchpad</c> 的入口：只开启动台，不建 Dock、不动任务栏；窗口关掉进程就退出。
    /// 放在这个文件里，是为了让 Program.cs 里只多一条命令行分支。
    /// </summary>
    public static int RunStandalone()
    {
        using var mutex = new Mutex(true, @"Local\WindowsDock.Launchpad", out bool first);
        if (!first) return 0;
        // WPF 初始化前显式声明 PerMonitorV2：独立进程里 manifest 的 DPI 声明有时没生效，
        // Displays 会读到 96 DPI 的虚拟化工作区，面板比主进程小一半（交接书 §4.4）。已声明过时这次调用返回 false，无害。
        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        WindowsDock.Program.UseSoftwareRendering();
        return new LaunchpadApp().Run();
    }

    // ───────────────────────── 窗口与定位 ─────────────────────────

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        // 只设 TOOLWINDOW（不进 Alt+Tab / 任务栏），不要 NOACTIVATE：启动台要拿键盘。
        long ex = (long)GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)((ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW));
        // 挂在投影窗口下面：投影永远在面板之下，两个窗口一起进任务栏的同一个 z 序位置。
        if (_shadow.Handle != IntPtr.Zero) new WindowInteropHelper(this).Owner = _shadow.Handle;
        Place();
    }

    /// <summary>面板在屏幕上的矩形（物理像素）：在指针那块屏的工作区里水平、垂直都居中。</summary>
    RECT PanelRect()
    {
        double scale = _display.Scale;
        var work = _display.Work;
        var (x, y) = _layout.Place(work.Left / scale, work.Top / scale, work.Width / scale, work.Height / scale);
        int left = (int)Math.Round(x * scale), top = (int)Math.Round(y * scale);
        return new RECT
        {
            Left = left,
            Top = top,
            Right = left + (int)Math.Round(_layout.Width * scale),
            Bottom = top + (int)Math.Round(_layout.Height * scale),
        };
    }

    void Place()
    {
        if (_hwnd == IntPtr.Zero) return;
        // 尺寸用物理像素给，免得跟着启动时的 DPI 走偏。
        var rect = PanelRect();
        _shadow.Place(rect, AppsPanelLayout.ShadowMargin * _display.Scale);
        SetWindowPos(_hwnd, IntPtr.Zero, rect.Left, rect.Top, rect.Width, rect.Height, SWP_NOACTIVATE);
    }

    /// <summary>
    /// 把投影和面板都钉回置顶带最上面：启动台只靠这一下固定在最上层，
    /// 不改 Dock 的置顶状态（Dock 留在下面、不隐藏）。
    /// </summary>
    void PinTopmost()
    {
        if (_hwnd == IntPtr.Zero) return;
        _shadow.PinTopmost();
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_closing || _forceClose || !IsVisible) return;
        _shown = true;
        PinTopmost();
        // 点面板外任意位置都关：失焦管不到不抢焦点的窗口（Dock 板、透明投影层），再挂一个全局鼠标钩子兜底
        if (_hwnd != IntPtr.Zero) _outsideWatch ??= new OutsideClickWatcher(_hwnd, OnOutsideClick);
        Dispatcher.BeginInvoke(new Action(UpdateThumb), System.Windows.Threading.DispatcherPriority.Loaded);
        Dispatcher.BeginInvoke(new Action(UpdateThumb), System.Windows.Threading.DispatcherPriority.ContextIdle);
        UpdateThumb();
        UpdateListFade();
        FocusSearch();
    }

    /// <summary>
    /// 列表底部渐隐（评审第 7 条）：OpacityMask 把滚动内容在底边约 1.15I 内淡出，提示还能往下滚
    /// （用户 2026-12-28："可以加大一点程度"，原 0.7I）。
    /// 只蒙滚动内容（不盖右侧滚动条 thumb）；不用色块遮罩（玻璃半透明，色块会像贴上去）。
    /// </summary>
    LinearGradientBrush? _fadeMask;
    double _fadeMaskHeight, _fadeMaskFade;

    void UpdateListFade(double? knownHeight = null)
    {
        if (_scroll is null) return;
        double height = knownHeight ?? _listHost.ActualHeight;
        double fade = Math.Min(AppsPanelLayout.ListFadeRatio * _layout.Icon, height * 0.35);
        if (height <= 1 || fade <= 1)
        {
            _scroll.OpacityMask = null;
            return;
        }
        if (_fadeMask is not null && Math.Abs(height - _fadeMaskHeight) < 0.5 && Math.Abs(fade - _fadeMaskFade) < 0.5)
        {
            if (!ReferenceEquals(_scroll.OpacityMask, _fadeMask)) _scroll.OpacityMask = _fadeMask;
            return;
        }
        _fadeMaskHeight = height;
        _fadeMaskFade = fade;
        double edge = 1 - fade / height;
        var mask = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Colors.White, 0),
                new GradientStop(Colors.White, edge),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 1),
            },
        };
        mask.Freeze();
        _fadeMask = mask;
        _scroll.OpacityMask = mask;
    }

    static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer found) return found;
            if (FindScrollViewer(child) is { } nested) return nested;
        }
        return null;
    }

    /// <summary>面板矩形外按下了鼠标（全局钩子回调，在 UI 线程）：标记后异步关闭。</summary>
    void OnOutsideClick()
    {
        if (_closing || _menu is not null || _dialogOpen) return;
        Interlocked.Exchange(ref _outsideDismissAt, Environment.TickCount64);
        // 不在钩子回调里直接关（释放窗口/菜单会阻塞输入链），排到 Dispatcher
        Dispatcher.BeginInvoke(new Action(Close), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>
    /// 焦点被别的程序拿走 = 点到了面板外面，关掉（macOS 也是点外面就收）。
    /// 弹出菜单、选图标的文件对话框开着的时候焦点本来就在它们那里，不算。
    /// </summary>
    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_menu is not null || _dialogOpen || _closing || !_shown) return;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        // 启动台一关，挂在它上面的右键菜单也要跟着走，
        // 否则桌面上会留一个点不掉的浮层（用户报的"启动台关了菜单还在"）。
        // 走 CloseAllOpen 而不是 _menu.Close()：它会把整棵树关掉并释放窗口（Close 只隐藏）。
        _reuseTimer?.Stop();
        if (ReferenceEquals(_reuse, this)) _reuse = null;
        PopMenu.CloseAllOpen();
        _menu = null;
        foreach (var s in _newMenuSessions) s.Dispose();
        _newMenuSessions.Clear();
        try { _cancel.Cancel(); } catch (ObjectDisposedException) { }
        _cancel.Dispose();
        _list.Items.Clear();
        _tilesByEntry.Clear();
        _outsideWatch?.Dispose();
        _outsideWatch = null;
        _frost.Source = null;   // 关掉窗口立刻松开抓屏磨砂位图，不等 GC
        _shadow.Close(); // 投影必须一起收走，否则桌面上留一圈灰边
        SetOpenNotified(false);
        base.OnClosed(e);
    }

    /// <summary>Esc、启动、点外面、Alt+F4 都走这里：主程序内先隐藏留作复用，闲置 60 秒再真正销毁。</summary>
    public new void Close()
    {
        if (_forceClose || (_closing && !IsVisible)) return;
        _closing = true;
        _closeWatchdog.Stop();
        _cancel.Cancel();
        StopScrollAnimation();

        // --launchpad 独立进程关窗即退出；窗口还没建出来时不缓存直接关。
        if (Standalone || _hwnd == IntPtr.Zero || !IsLoaded)
        {
            CloseNow();
            return;
        }
        HideAndCache();
    }

    /// <summary>复用隐藏中的窗口：不重建 HWND/视觉树，重置搜索、选中与展开态后走原来的 Start 流程。</summary>
    void Reopen(bool filesPage = false)
    {
        _reuseTimer?.Stop();
        _forceClose = false;
        _closing = false;
        _cancel = new CancellationTokenSource();
        _openStartTick = Environment.TickCount64;
        LaunchpadModel.SetTargetDisplay(_display);
        _expandedCategories.Clear();
        _selected = -1;
        _hovered = -1;
        _scanning = true; // 清空上次搜索词时先压住 OnSearchChanged 的 ApplyFilter，由 Start 统一分段
        _dialogOpen = false;
        _search.Text = "";
        // 每次重新打开默认回「应用」页；下次切「文件」页时重扫桌面，看到最新的文件。
        _filesPage = false;
        _filesLoaded = false;
        _desktopFiles = [];
        SyncTabs();
        ApplyCachedPrefs();
        _prefsTask = RefreshUiPrefsAsync();
        Start(filesPage);
    }

    void HideAndCache()
    {
        PopMenu.CloseAllOpen();
        _menu = null;
        _shown = false;
        _outsideWatch?.Dispose();
        _outsideWatch = null;
        _frost.Source = null;   // 立刻松开抓屏磨砂位图，不等 GC
        _shadow.Hide();         // 投影跟面板一起藏（句柄保留，下次 Show 直接复用）
        Hide();                 // 保留 HWND 和已建好的磁贴视觉树，下次 F4 直接 Show
        if (ReferenceEquals(_open, this)) _open = null;
        if (!_forceClose) _reuse = this;
        SetOpenNotified(false);
        EnsureReuseTimer().Start();
        Log.Info("Launchpad: hidden for reuse");
    }

    void CloseForReal()
    {
        if (_forceClose) return;
        _closing = true;
        try { _cancel.Cancel(); } catch (ObjectDisposedException) { }
        if (ReferenceEquals(_reuse, this)) _reuse = null;
        if (ReferenceEquals(_open, this)) _open = null;
        CloseNow();
    }

    System.Windows.Threading.DispatcherTimer EnsureReuseTimer()
    {
        if (_reuseTimer is null)
        {
            _reuseTimer = new System.Windows.Threading.DispatcherTimer { Interval = ReuseIdleTimeout };
            _reuseTimer.Tick += (_, _) =>
            {
                _reuseTimer.Stop();
                if (!IsVisible && !_forceClose)
                {
                    Log.Info("Launchpad: closing cached window after idle");
                    CloseForReal();
                }
            };
        }
        return _reuseTimer;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClose)
        {
            e.Cancel = true; // 外部发来的关闭（Alt+F4 / WM_CLOSE）也走隐藏复用这一套收尾
            Close();
            return;
        }
        base.OnClosing(e);
    }

    void CloseNow()
    {
        _forceClose = true;
        _closing = true;
        _closeWatchdog.Stop();
        _reuseTimer?.Stop();
        StopScrollAnimation();
        base.Close();
    }

    // ───────────────────────── 扫描与加载 ─────────────────────────

    /// <summary>开始菜单只在后台线程读：一百多条快捷方式加上图标，放 UI 线程会白屏好几秒。</summary>
    async void Start(bool filesPage = false)
    {
        var token = _cancel.Token;
        _lastOpenReusedList = false;
        ApplyCachedPrefs();

        // F3 直接开「文件」页：跳过应用列表预热，先把面板弹出来（Loading…），桌面文件扫完一次画好。
        if (filesPage)
        {
            _filesPage = true;
            _filesLoaded = false;
            _desktopFiles = [];
            _scanning = true;
            SyncTabs();
            ShowLaunchpad();
            LoadDesktopFiles();
            _ = LoadAppsBehindFilesAsync(token);
            return;
        }

        // 45s 内存清理只断开非首屏图标的内存引用，磁盘 PNG 仍在；显示前并行读回，首帧就摆满。
        async Task RestoreCachedIcons(IReadOnlyList<LaunchpadEntry> entries)
        {
            bool needsCategories = entries.Any(entry => !entry.HasCategory);
            try { await Task.Run(() => LaunchpadModel.FillCachedIcons(entries, token)); }
            catch (Exception ex) { Log.Error(ex, "Restoring cached launchpad icons"); }
            if (token.IsCancellationRequested || _closing) return;
            // Older caches may lack categories. Refresh once they have been assigned,
            // without interrupting a search or a keyboard selection in progress.
            if (needsCategories && !_filesPage && _search.Text.Length == 0 && _selected < 0)
                ApplyFilter(preserveScroll: true);
            foreach (var entry in entries)
                if (_tilesByEntry.TryGetValue(entry, out var tiles))
                    foreach (var tile in tiles) tile.SetIcon(entry.Icon);
        }

        // Show the panel with available entries while missing icons and preferences load.
        var warm = LaunchpadModel.LoadWarm();
        if (warm is { Count: > 0 } && !token.IsCancellationRequested)
        {
            Log.Info($"Launchpad: showing {warm.Count} warm apps");
            _all = warm;
            _scanning = false;
            if (!TryReuseBuiltList(warm)) ApplyFilter();
            ShowLaunchpad();
            await Task.WhenAll(RestoreCachedIcons(warm), _prefsTask);
            if (token.IsCancellationRequested || _closing) return;
            LoadIcons(token);
            _ = RefreshFromScanAsync(token);
            return;
        }

        // 没有热条目时退回上次的扫描结果（只有名字/快捷方式，图标随后后台补），再在后台重新扫一遍。
        var cached = LaunchpadModel.LoadCached();
        if (cached is not null && !token.IsCancellationRequested)
        {
            Log.Info($"Launchpad: showing {cached.Count} cached apps");
            _all = cached;
            _scanning = false;
            if (!TryReuseBuiltList(cached)) ApplyFilter();
            ShowLaunchpad();
            await Task.WhenAll(RestoreCachedIcons(cached), _prefsTask);
            if (token.IsCancellationRequested || _closing) return;
            LoadIcons(token);
            _ = RefreshFromScanAsync(token);
            return;
        }

        // 没有缓存：先把窗口弹出来（显示"正在载入"），扫描在后台完成后再填列表，
        // 别让首次打开按 F4 后几秒钟屏幕上毫无反应。
        ShowLaunchpad();

        try
        {
            _all = await Task.Run(() =>
            {
                var scanned = LaunchpadModel.Scan(token);
                LaunchpadModel.Classify(scanned);
                return scanned;
            }, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Reading the Start menu for the Launchpad");
        }
        if (token.IsCancellationRequested) return;

        _scanning = false;
        ApplyFilter();
        LoadIcons(token);
        var scannedOnce = _all;
        _ = Task.Run(() => LaunchpadModel.SaveCache(scannedOnce), CancellationToken.None);
    }

    /// <summary>F3 直接开文件页时，后台把应用列表也准备好；切回「应用」页不用再等扫描。</summary>
    async Task LoadAppsBehindFilesAsync(CancellationToken token)
    {
        try
        {
            var warm = LaunchpadModel.LoadWarm();
            if (warm is not { Count: > 0 }) warm = LaunchpadModel.LoadCached();
            if (warm is { Count: > 0 })
            {
                await Task.Run(() => LaunchpadModel.FillCachedIcons(warm, token), token);
                if (token.IsCancellationRequested || _closing) return;
                _all = warm;
                if (!_filesPage) { ApplyFilter(preserveScroll: true); LoadIcons(token); }
                _ = RefreshFromScanAsync(token);
                return;
            }
            var scanned = await Task.Run(() =>
            {
                var s = LaunchpadModel.Scan(token);
                LaunchpadModel.Classify(s);
                return s;
            }, token);
            if (token.IsCancellationRequested || _closing) return;
            _all = scanned;
            if (!_filesPage) { ApplyFilter(preserveScroll: true); LoadIcons(token); }
            _ = Task.Run(() => LaunchpadModel.SaveCache(scanned), CancellationToken.None);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error(ex, "Loading apps in the background of the Files page"); }
    }

    /// <summary>抓屏 → 投影窗 → 面板窗，然后钉回置顶带最上面。</summary>
    async void ShowLaunchpad()
    {
        using var timing = PerfTrace.Measure("launchpad.show");
        var token = _cancel.Token;
        SetOpenNotified(true);

        try
        {
            var rect = PanelRect();
            // 抓屏必须在窗口显示之前：窗口一上屏，抓到的就是面板自己的玻璃底。
            var capture = System.Diagnostics.Stopwatch.StartNew();
            System.Windows.Media.Imaging.BitmapSource? raw = null;
            try { raw = await CaptureFrost(rect, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception ex) { Log.Error(ex, "Preparing the launchpad backdrop"); }
            if (token.IsCancellationRequested || _closing) return;
            SetFrost(null);
            capture.Stop();
            _shadow.Show();   // 投影窗先出句柄，面板要挂在它上面（复用时也是重新 Show）
            Show();
            _shown = true;
            Place();          // 复用实例再次 Show 时确保位置仍贴合面板矩形
            PinTopmost();
            if (_hwnd != IntPtr.Zero) _outsideWatch ??= new OutsideClickWatcher(_hwnd, OnOutsideClick);
            UpdateThumb();
            UpdateListFade();
            FocusSearch();
            if (raw is not null) _ = FinishFrostAsync(raw, token);
            Log.Info($"Launchpad: window shown in {Environment.TickCount64 - _openStartTick}ms (backdrop {capture.ElapsedMilliseconds}ms, list {(_lastOpenReusedList ? "reused" : "rebuilt")}, process {Environment.TickCount64 - _startedAt}ms)");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Showing the Launchpad");
            CloseForReal();
        }
    }

    /// <summary>
    /// 抓面板那块屏幕模糊成玻璃底。BitBlt 偶尔会直接失败（实测在杀软弹提示的同一瞬间出现过一次，
    /// 1 毫秒就返回 null），没有玻璃底面板会变成一层透明色片、后面的字看得一清二楚，所以失败了隔一拍再试。
    /// </summary>
    static async Task<System.Windows.Media.Imaging.BitmapSource?> CaptureFrost(RECT rect, CancellationToken token)
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            if (attempt > 1) await Task.Delay(40, token);
            if (token.IsCancellationRequested) return null;
            if (ScreenFrost.Capture(rect, divisor: 6) is { } frost) return frost;
            Log.Info($"Launchpad: screen capture returned nothing (attempt {attempt})");
        }
        return null;
    }

    async Task FinishFrostAsync(System.Windows.Media.Imaging.BitmapSource raw, CancellationToken token)
    {
        try
        {
            var blurred = await Task.Run(() => ScreenFrost.Blur(raw, 46), token);
            if (!token.IsCancellationRequested && !_closing && IsVisible) SetFrost(blurred);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error(ex, "Preparing the launchpad blur"); }
    }

    void SetFrost(ImageSource? blurred)
    {
        _frost.Source = blurred;
        _frost.Visibility = blurred is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // 全量扫描节流与单飞：热启动台已经有 warm/磁盘缓存列表可显示，不必每次按 F4 都重扫一遍 UWP/快捷方式。
    static int _fullScanInFlight;
    static long _lastFullScanCompletedUtcTicks;
    static readonly TimeSpan FullScanMinInterval = TimeSpan.FromMinutes(5);

    /// <summary>后台重扫开始菜单：结果和缓存不同就替换并重绘；同时刷新缓存文件。单飞 + 5 分钟节流 + 关窗即取消。</summary>
    async Task RefreshFromScanAsync(CancellationToken token)
    {
        if (Interlocked.CompareExchange(ref _fullScanInFlight, 1, 0) != 0)
        {
            Log.Info("Launchpad: full scan skipped (another scan is already running)");
            return;
        }
        try
        {
            var lastTicks = Interlocked.Read(ref _lastFullScanCompletedUtcTicks);
            if (lastTicks != 0 && DateTime.UtcNow - new DateTime(lastTicks, DateTimeKind.Utc) < FullScanMinInterval)
            {
                Log.Info("Launchpad: full scan skipped (refreshed less than 5 minutes ago)");
                return;
            }

            var scanned = await Task.Run(() => LaunchpadModel.Scan(token), token);
            Interlocked.Exchange(ref _lastFullScanCompletedUtcTicks, DateTime.UtcNow.Ticks);
            if (token.IsCancellationRequested || _closing) return;

            bool changed = scanned.Count != _all.Count
                           || scanned.Where((e, i) => i < _all.Count && (e.Name != _all[i].Name || e.Shortcut != _all[i].Shortcut)).Any();
            if (changed)
            {
                Log.Info($"Launchpad: refreshed from scan ({_all.Count} -> {scanned.Count})");
                // 先把已有图标/目标/分类按 Shortcut 带过去：列表变了也不用先空一帧再补图，
                // 也不用为老应用重新跑磁盘图标解码和分类（只补新出现的应用）。
                var previous = new Dictionary<string, LaunchpadEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var old in _all) previous[old.Shortcut] = old;
                foreach (var entry in scanned)
                {
                    if (previous.TryGetValue(entry.Shortcut, out var old))
                    {
                        entry.Icon ??= old.Icon;
                        entry.Target ??= old.Target;
                        if (old.HasCategory) { entry.Category = old.Category; entry.HasCategory = true; }
                    }
                }
                await Task.Run(() => LaunchpadModel.FillCachedIcons(scanned, token));
                if (token.IsCancellationRequested || _closing) return;
                _all = scanned;
                ApplyFilter(preserveScroll: true);
                LoadIcons(token);
            }
            // 扫描结果没变时不要把没有分类/图标的 scanned 覆盖回缓存（会把已缓存的分类冲掉）；
            // 写回当前列表（warm/cached 已带图标与分类），分类结果才能跨进程复用。
            var toSave = changed ? scanned : _all;
            _ = Task.Run(() => LaunchpadModel.SaveCache(toSave), CancellationToken.None);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Error(ex, "Refreshing the Launchpad from a fresh scan");
        }
        finally
        {
            Interlocked.Exchange(ref _fullScanInFlight, 0);
        }
    }

    void FocusSearch()
    {
        if (_closing || _forceClose || !IsVisible) return;
        Activate();
        _search.Focus();
        Keyboard.Focus(_search);
    }

    async void LoadIcons(CancellationToken token)
    {
        var entries = _all;
        try
        {
            // 回调把值类型的 token 一起带进去：窗口关掉后 _cancel 会被 Dispose，
            // 后台线程再去读它就有 ObjectDisposedException 的风险（Token 属性会抛）。
            // 分类已在显示前同步/并行完成（FillCachedIcons / Classify），这里不再回调重建列表，
            // 否则缺一张图就会在窗口显示之后整棵 Rebuild，用户看到图标闪一下。
            await Task.Run(() => LaunchpadModel.LoadIcons(entries, entry => IconReady(entry, token), token), token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Loading the Launchpad's icons");
        }
    }

    /// <summary>后台线程解出一个图标：只刷新它自己的格子，不重建列表。</summary>
    void IconReady(LaunchpadEntry entry, CancellationToken token)
    {
        if (token.IsCancellationRequested || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_tilesByEntry.TryGetValue(entry, out var tiles))
                foreach (var tile in tiles) tile.SetIcon(entry.Icon);
        }));
    }

    // ───────────────────────── 分段 ─────────────────────────

    void OnSearchChanged()
    {
        _placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_scanning || _closing || _forceClose) return;
        ApplyFilter();
    }

    static string UsageKey(LaunchpadEntry entry) =>
        LaunchStats.Key(entry.IsWebApp ? entry.WebUrl ?? entry.Shortcut : entry.Shortcut);

    /// <summary>建议段 = 最常用的几个（本地启动计数 + 当前运行中兜底），固定在最上方。</summary>
    List<LaunchpadEntry> Suggestions()
    {
        var byKey = new Dictionary<string, LaunchpadEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _all)
        {
            string key = UsageKey(entry);
            if (key.Length > 0 && !byKey.ContainsKey(key)) byKey[key] = entry;
        }
        var list = new List<LaunchpadEntry>();
        foreach (string key in _usageRank.Keys.OrderBy(k => _usageRank[k]))
            if (byKey.TryGetValue(key, out var entry) && !list.Contains(entry) && list.Count < SuggestionCount) list.Add(entry);
        return list;
    }

    /// <summary>分类内常用优先：按启动记录的名次排（运行中的按最近用加分），没记录的保持原来的名称顺序。</summary>
    List<LaunchpadEntry> CommonFirst(IEnumerable<LaunchpadEntry> entries) =>
        entries.OrderBy(e => _usageRank.TryGetValue(UsageKey(e), out int rank) ? rank : int.MaxValue).ToList();

    /// <summary>
    /// 按搜索词和分类排分段：没搜索时 = 建议（可在设置里关）+ 按设置顺序排列的每个分类一段
    /// （各一行，或展开的那个分类全展开；段内常用优先）；搜索时 = 所有命中项排成一段（多行）。
    /// 重建列表并滚回顶部。
    /// </summary>
    void ApplyFilter(Section? keepAt = null, double anchorY = double.NaN, bool preserveScroll = false)
    {
        var query = _search.Text.Trim();
        _sections.Clear();
        var source = _filesPage ? _desktopFiles : _all;

        if (query.Length > 0)
        {
            var hits = source.Where(entry => entry.Matches(query)).ToList();
            _sections.Add(new Section(null, Loc.T("Results"), hits) { Expanded = true });
        }
        else if (_filesPage)
        {
            // 桌面文件：按文件类型分段（顺序固定），段内按名称排序；整段展开，连续滚动查看。
            foreach (var kind in DesktopFiles.KindOrder)
            {
                var entries = source.Where(e => e.FileKind == kind).ToList();
                if (entries.Count == 0) continue;
                _sections.Add(new Section(null, DesktopFiles.DisplayName(kind), entries) { Expanded = true });
            }
        }
        else
        {
            var suggestedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_showSuggestions)
            {
                var suggestions = Suggestions();
                if (suggestions.Count > 0)
                {
                    _sections.Add(new Section(null, Loc.T("Suggestions"), suggestions) { Expanded = false, Compact = true });
                    foreach (var entry in suggestions) suggestedKeys.Add(UsageKey(entry));
                }
            }

            // 首屏去重（评审第 2 条：Chrome/微信在「建议」和分组里各出现一次，浪费半屏）：进了建议的应用不再占分类首行的位置，
            // 分类段里只留其余常用项；关掉「建议」开关或搜索时不受影响，应用也不会从面板里丢（搜索能搜到全部）。
            foreach (var category in _categoryOrder)
            {
                var entries = CommonFirst(_all.Where(entry => entry.Category == category && !suggestedKeys.Contains(UsageKey(entry))));
                if (entries.Count == 0) continue;
                _sections.Add(new Section(category, AppCategories.DisplayName(category), entries) { Expanded = _expandedCategories.Contains(category) });
            }
        }

        // 展开的分类已经没有应用了（卸载 / 改了分类）：从展开集合里清掉；搜索时不动，清空搜索后仍保持
        if (query.Length == 0 && !_filesPage)
        {
            int removed = _expandedCategories.RemoveWhere(c => !_sections.Any(s => s.Category == c));
            if (removed > 0 && keepAt is not null && _sections.All(s => s.Category != keepAt.Category)) keepAt = null;
        }

        _selected = -1;
        _hovered = -1;
        if (double.IsNaN(anchorY)) Rebuild(preserveOffset: preserveScroll);
        else Rebuild(new Anchor(keepAt, anchorY));
        _builtQuery = query;
        _builtExpandedAny = _expandedCategories.Count > 0;
        _builtPrefsSig = _prefsSig;
        _builtFilesPage = _filesPage;
        _builtEntries = source.ToList();
    }

    /// <summary>重建列表时要钉住的那一段（见 <see cref="Rebuild"/>）。</summary>
    readonly record struct Anchor(Section? Section, double Y);

    /// <summary>
    /// 按当前分段重建列表：每段一个 <see cref="SectionView"/>。给了 <paramref name="keepAt"/> 就不回顶部，
    /// 而是让那一段的标题在重建后还停在同一屏幕位置（点「显示全部」/「收起」时用 —— 之前一律回顶，
    /// 用户 2026-12-27 点名是 bug）。
    /// </summary>
    /// <summary>
    /// 这一段这次实际显示的应用（收起时只取一行 <see cref="AppsPanelLayout.Columns"/> 个，建议段与分类段同宽同列）。
    /// <see cref="Rebuild"/> 填 <see cref="_results"/> 和 <see cref="SectionView"/> 画图标必须用同一份口径，
    /// 否则格子的 ResultIndex 会和下一段错位、出现两处同时高亮。
    /// </summary>
    static List<LaunchpadEntry> ShownEntries(Section section, AppsPanelLayout layout)
    {
        int perRow = layout.Columns;
        return section.Expanded ? section.Entries : section.Entries.Take(perRow).ToList();
    }

    void Rebuild(Anchor? keep = null, bool preserveOffset = false)
    {
        Section? keepAt = keep?.Section;
        // 重建前记下锚点段的标题在屏幕上的位置（相对滚动容器）
        double anchorY = double.NaN;
        if (keepAt is not null && _scroll is not null)
            anchorY = SectionTitleOnScreen(keepAt);
        // 后台刷新（分类算完 / 重扫开始菜单 / 改分类 / 删条目）会重建列表：用户可能已经往下滚了，
        // 不能借机滚回顶部（用户 2026-12-28："刚打开往下滚动会出现被拉回的现象"）。
        double keptOffset = preserveOffset && _scroll is not null ? _scroll.VerticalOffset : double.NaN;
        _list.Items.Clear();
        _tilesByEntry.Clear();
        _results.Clear();
        foreach (var section in _sections)
        {
            int first = _results.Count;
            _list.Items.Add(new SectionView(this, section, first));
            var shown = ShownEntries(section, _layout);
            _results.AddRange(shown);
        }

        _message.Text = _scanning ? Loc.T("Loading…") : Loc.T("No Results");
        _message.Visibility = _results.Count == 0 && !_scanning ? Visibility.Visible : Visibility.Collapsed;
        if (keep is not null && !double.IsNaN(anchorY)) RestoreSectionAt(keepAt!, keep.Value.Y);
        else if (!double.IsNaN(keptOffset)) RestoreOffset(keptOffset);
        else ScrollTo(0, smooth: false);
        // 新行还没排进可视树，范围（ExtentHeight）要等一轮排版才对
        Dispatcher.BeginInvoke(new Action(UpdateThumb), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void ApplyStates()
    {
        // 按**具体格子**（_results 里的序号）高亮，不是按应用：同一个应用会同时出现在「建议」和它的分类段里，
        // 按 Entry 比对会让两个格子一起亮（用户 2026-12-28："悬停建议上的图标，下方同样图标也显示悬停阴影"）。
        foreach (var tiles in _tilesByEntry.Values)
            foreach (var tile in tiles) tile.Apply(tile.ResultIndex == _selected, tile.ResultIndex == _hovered);
    }

    LaunchpadEntry? SelectedEntry => _selected >= 0 && _selected < _results.Count ? _results[_selected] : null;

    /// <summary>选中第 index 项（_results 里的序号），并把它滚进视野。</summary>
    void Select(int index)
    {
        if (_results.Count == 0) return;
        _selected = Math.Clamp(index, 0, _results.Count - 1);
        ApplyStates();
        EnsureVisible(_selected);
    }

    void Move(int delta) => Select(_selected < 0 ? 0 : _selected + delta);   // 未选中时任何方向键都落在第一格

    void EnsureVisible(int index)
    {
        if (_scroll is null) return;
        var entry = _results[index];
        if (!_tilesByEntry.TryGetValue(entry, out var tiles) || tiles.Count == 0) return;
        var tile = tiles.FirstOrDefault(t => t.ResultIndex == index) ?? tiles[0];
        // 格子在滚动坐标里的顶边 = 格子相对列表的偏移 + 列表当前的滚动偏移
        double top = tile.Root.TranslatePoint(new Point(0, 0), _list).Y + _scroll.VerticalOffset;
        double height = tile.Root.ActualHeight;
        double target = top < _scroll.VerticalOffset ? top
            : top + height > _scroll.VerticalOffset + _scroll.ViewportHeight ? top + height - _scroll.ViewportHeight
            : _scroll.VerticalOffset;
        ScrollTo(target, smooth: true);
    }

    void SetHover(int index)
    {
        if (_hovered == index) return;
        _hovered = index;
        ApplyStates();
    }

    /// <summary>
    /// 取消高亮：右键那一下会把这一格标成"选中"当菜单上下文，而菜单是独立的分层窗口 ——
    /// 它盖在格子上时面板收不到 MouseLeave，悬停底色也会留着。菜单一关就把两个都清掉，
    /// 否则屏幕上留下那块灰底（用户："阴影还是有问题"，2026-12-01）。
    /// </summary>
    void ClearHighlight()
    {
        if (_selected < 0 && _hovered < 0) return;
        _selected = -1;
        _hovered = -1;
        ApplyStates();
    }

    /// <summary>某段标题此刻在滚动容器视口里的 Y（没实例化/不可见就是 NaN）。</summary>
    double SectionTitleOnScreen(Section section)
    {
        foreach (var view in _list.Items.OfType<SectionView>())
            if (ReferenceEquals(view.Section, section) && view.IsLoaded)
                return view.TranslatePoint(new Point(0, 0), _listHost).Y;
        return double.NaN;
    }

    /// <summary>重建后让锚点段的标题回到原来的屏幕位置（布局排完再对，否则量到的是旧布局）。</summary>
    void RestoreSectionAt(Section section, double anchorY)
    {
        void Step()
        {
            if (_scroll is null || _closing) return;
            double now = SectionTitleOnScreen(_sections.FirstOrDefault(s => s.Category == section.Category && s.Title == section.Title)
                                              ?? section);
            if (!double.IsNaN(now))
                ScrollTo(AppsPanelLayout.RestoreScrollOffset(_scroll.VerticalOffset, now, anchorY), smooth: false);
            UpdateThumb();
        }
        Dispatcher.BeginInvoke(new Action(Step), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>重建后把滚动位置放回原来的偏移；虚拟化列表范围要等排版后才准，先放一次再补一次。</summary>
    void RestoreOffset(double offset)
    {
        if (_scroll is null) return;
        _scroll.ScrollToVerticalOffset(Math.Clamp(offset, 0, Math.Max(0, _scroll.ScrollableHeight)));
        void Step()
        {
            if (_scroll is null || _closing) return;
            ScrollTo(offset, smooth: false);
            UpdateThumb();
        }
        Dispatcher.BeginInvoke(new Action(Step), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>点了某段的「显示全部 / 收起」：展开或收起这个分类（可以多个同时展开）。</summary>
    void ToggleExpanded(AppCategory? category)
    {
        if (category is not { } value) return;
        var anchor = _sections.FirstOrDefault(s => s.Category == value);
        double anchorY = _scroll is null ? double.NaN : (anchor is null ? double.NaN : SectionTitleOnScreen(anchor));
        if (!_expandedCategories.Remove(value)) _expandedCategories.Add(value);
        ApplyFilter(keepAt: anchor, anchorY);
        FocusSearch();
    }

    /// <summary>
    /// 搜索框左侧的 WindowsDock 品牌图标：线稿轮廓版（`app/art/icon-brand.svg`，只有窗口 + 程序坞的描边，
    /// 无底板/无填色），用次级文字灰而不是纯黑白：深色主题 #ADADB4、浅色主题 #6E6E73
    /// （用户 2026-12-28：纯黑太抢视觉中心；和「显示全部」的灰一致，退到背景里）。
    /// </summary>
    static ImageSource? LoadBrandGlyph(bool dark)
    {
        try
        {
            string resource = "WindowsDock.Icons.app-brand." + (dark ? "dark" : "light") + ".png";
            using var stream = typeof(LaunchpadWindow).Assembly.GetManifestResourceStream(resource);
            if (stream is null) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = stream;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    // ───────────────────────── 滚动 ─────────────────────────

    /// <summary>
    /// 滚到 <paramref name="target"/>（夹在可滚范围内）；平滑位置独立于 ScrollViewer 的布局更新。
    /// 连续滚动只调整目标，已在运行的动画从当前计算位置衔接。
    /// 瞬时定位（重建后回顶、恢复位置）走非平滑路径一步到位。
    /// </summary>
    void ScrollTo(double target, bool smooth)
    {
        if (_scroll is null) return;
        target = Math.Clamp(target, 0, Math.Max(0, _scroll.ScrollableHeight));
        double current = _scroll.VerticalOffset;
        double position = _scrollAnimating ? _scrollMotion.Position : current;
        if (!smooth || Math.Abs(target - position) < 0.35)
        {
            StopScrollAnimation();
            _scrollMotion.Reset(target);
            _scroll.ScrollToVerticalOffset(target);
            return;
        }
        _scrollMotion.SetTarget(current, target, _scroll.ScrollableHeight);
        if (_scrollAnimating) return;
        _scrollLastTick = System.Diagnostics.Stopwatch.GetTimestamp();
        _scrollAnimating = true;
        SetScrolling(true);
        // 挂在 CompositionTarget.Rendering（每帧渲染前）而不是计时器：步进和屏幕刷新对齐，不抖
        CompositionTarget.Rendering += OnScrollFrame;
    }

    void StopScrollAnimation(bool resetPosition = true)
    {
        if (!_scrollAnimating) return;
        CompositionTarget.Rendering -= OnScrollFrame;
        _scrollAnimating = false;
        if (resetPosition) _scrollMotion.Reset(_scroll?.VerticalOffset ?? _scrollMotion.Position);
        SetScrolling(false);
    }

    void OnScrollFrame(object? sender, EventArgs e)
    {
        if (_scroll is null) { StopScrollAnimation(); return; }
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double dt = System.Diagnostics.Stopwatch.GetElapsedTime(_scrollLastTick, now).TotalSeconds;
        _scrollLastTick = now;
        double position = _scrollMotion.Step(dt, _scroll.ScrollableHeight);
        _scroll.ScrollToVerticalOffset(position);
        if (!_scrollMotion.Active) StopScrollAnimation(resetPosition: false);
    }

    /// <summary>滚动中图标用线性插值（Fant 重采样在软件渲染下每帧要多花十几毫秒），停下再换回高质量。</summary>
    void SetScrolling(bool scrolling) =>
        RenderOptions.SetBitmapScalingMode(_list, scrolling ? BitmapScalingMode.Linear : BitmapScalingMode.HighQuality);

    void UpdateThumb()
    {
        if (_scroll is null) return;
        double viewport = _scroll.ViewportHeight, extent = _scroll.ExtentHeight, track = _listHost.ActualHeight;
        if (extent <= viewport + 0.5 || track <= 0)
        {
            _thumb.Visibility = Visibility.Collapsed;
            return;
        }
        double height = Math.Min(Math.Max(28, track * viewport / extent), track);
        double ratio = _scroll.ScrollableHeight > 0 ? Math.Clamp(_scroll.VerticalOffset / _scroll.ScrollableHeight, 0, 1) : 0;
        _thumb.Height = height;
        _thumb.Margin = new Thickness(0, (track - height) * ratio, 6, 0);
        _thumb.Visibility = Visibility.Visible;
    }

    // ───────────────────────── 右键菜单 ─────────────────────────

    void Launch(LaunchpadEntry entry)
    {
        if (_closing) return;
        LaunchpadModel.Launch(entry, _hwnd);
        Close(); // 启动后自动收起，和 mac 一样
    }

    /// <summary>
    /// 启动台里右键一个应用。
    ///
    /// 三件事分开：**在不在 Dock 里**（「在程序坞中保留」/「添加到拓展坞」）、**应用自己的设置**
    /// （图标样式、选择图标、登录时启动、以管理员运行，都存在 <see cref="DockConfig.AppOverrides"/>）、
    /// 和**分类**（同一份 AppOverrides 的 <see cref="AppOverride.Category"/>，自动分不准的在这里手动定）。
    /// 改这些不会把应用固定进 Dock（用户："不是改变图标之后就必须保留在拓展坞"）。
    /// </summary>
    void ShowMenu(LaunchpadEntry entry)
    {
        if (entry.IsDesktopFile)
        {
            var fileMenu = new PopMenu();
            fileMenu.Add(Loc.T("Open"), () => Launch(entry));
            fileMenu.Add(Loc.T("Show in File Explorer"), () =>
            {
                LaunchpadModel.Reveal(entry);
                Close();
            });
            fileMenu.AddSeparator();
            AddNewSubmenu(fileMenu);
            fileMenu.AddSeparator();
            fileMenu.Add(Loc.T("Delete"), () => DeleteDesktopFile(entry));
            _menu = fileMenu;
            fileMenu.Closed += AfterMenuClosed;
            if (GetCursorPos(out var wp)) fileMenu.Show(wp.X, wp.Y);
            return;
        }
        var menu = new PopMenu();
        menu.Add(Loc.T("Open"), () => Launch(entry));
        AddCategoryMenu(menu, entry);

        if (entry.IsWebApp)
        {
            string webUrl = entry.WebUrl ?? entry.Shortcut;
            if (LaunchpadPins.IsWebAppInDock(webUrl))
                menu.Add(Loc.T("Remove from Dock"), () => { LaunchpadPins.UnpinWebAppFromDock(webUrl); FocusSearch(); });
            else
                menu.Add(Loc.T("Add to Dock"), () => { LaunchpadPins.PinWebAppToDock(entry); FocusSearch(); });
            menu.Add("从启动台移除", () => RemoveFromLaunchpad(entry));
            _menu = menu;
            menu.Closed += AfterMenuClosed;
            if (GetCursorPos(out var wp)) menu.Show(wp.X, wp.Y);
            return;
        }

        var config = DockConfig.LoadOrCreate();
        var pinned = PinnedEntries.Find(config, entry.Shortcut);
        var app = config.AppOverrideFor(entry.Shortcut);
        var options = menu.AddSubmenu(Loc.T("Options"));

        // 在不在 Dock 里：只有这一条管
        options.Add(Loc.T("Keep in Dock"), () =>
        {
            if (pinned is null) PinnedEntries.Pin([entry.Shortcut]);
            else PinnedEntries.Unpin(entry.Shortcut);
            RefreshIcon(entry);
        }, isChecked: pinned is not null);

        // 应用级的两个开关：跟固定没固定无关
        bool atStart = app?.OpenAtStart ?? pinned?.OpenAtStart ?? false;
        options.Add(Loc.T("Open at Login"), () =>
            AppOverrides.SetOpenAtStart(entry.Shortcut, !atStart), isChecked: atStart);
        bool admin = app?.RunAsAdmin ?? pinned?.RunAsAdmin ?? false;
        options.Add(Loc.T("Run as Administrator"), () =>
            AppOverrides.SetRunAsAdmin(entry.Shortcut, !admin),
            isChecked: admin, enabled: CanRunAsAdmin(entry));

        // 图标：也只写应用设置，只影响外观，不往 Dock 里塞条目
        options.Add(Loc.T("Choose icon…"), () => PickIcon(entry));
        if (!string.IsNullOrWhiteSpace(app?.IconPath ?? pinned?.IconPath))
            options.Add(Loc.T("Restore default icon"), () => SetIcon(entry, () => AppOverrides.SetPath(entry.Shortcut, null)));
        var style = options.AddSubmenu(Loc.T("Icon style"));
        string? current = (app?.IconStyle ?? pinned?.IconStyle)?.Trim().ToLowerInvariant();
        style.Add(Loc.T("Use default"), () => SetIcon(entry, () => AppOverrides.SetStyle(entry.Shortcut, null)),
            isChecked: string.IsNullOrEmpty(current) || current == "auto");
        style.Add(Loc.T("White plate"), () => SetIcon(entry, () => AppOverrides.SetStyle(entry.Shortcut, "white")),
            isChecked: current == "white");
        style.Add(Loc.T("Dark plate"), () => SetIcon(entry, () => AppOverrides.SetStyle(entry.Shortcut, "dark")),
            isChecked: current is "dark" or "black");
        style.Add(Loc.T("Fill"), () => SetIcon(entry, () => AppOverrides.SetStyle(entry.Shortcut, "fill")),
            isChecked: current == "fill");
        style.Add(Loc.T("Original"), () => SetIcon(entry, () => AppOverrides.SetStyle(entry.Shortcut, "raw")),
            isChecked: current == "raw");

        // 已经在 Dock 里就不再重复给"添加"入口（同一条加两次没有意义）
        if (pinned is null) menu.Add(Loc.T("Add to Dock"), () =>
        {
            PinnedEntries.Pin([entry.Shortcut]);
            FocusSearch();
        });
        // 手动加入启动台的条目可以移除（开始菜单扫描出来的不提供，免得删了快捷方式才知道）
        if (entry.IsCustom) menu.Add("从启动台移除", () => RemoveFromLaunchpad(entry));
        // 打包应用没有磁盘上的文件可选中，这一条对它没有意义
        if (!entry.IsShellItem) menu.Add(Loc.T("Show in File Explorer"), () => LaunchpadModel.Reveal(entry));

        _menu = menu;
        menu.Closed += AfterMenuClosed;
        if (GetCursorPos(out var p)) menu.Show(p.X, p.Y);
    }

    /// <summary>「文件」页空白处右键：只给一个系统同款的「新建」子菜单。</summary>
    void ShowFilesBackgroundMenu()
    {
        if (!_filesPage) return;
        var menu = new PopMenu();
        if (!AddNewSubmenu(menu)) return;
        _menu = menu;
        menu.Closed += AfterMenuClosed;
        if (GetCursorPos(out var wp)) menu.Show(wp.X, wp.Y);
    }

    /// <summary>
    /// 把系统桌面右键「新建」子菜单搬进 PopMenu（文案/顺序/创建行为都来自 Shell）；
    /// 失败时只记日志（比如受限环境拿不到 Shell 菜单），不让右键动作崩掉。
    /// </summary>
    bool AddNewSubmenu(PopMenu parent)
    {
        foreach (var old in _newMenuSessions) old.Dispose();
        _newMenuSessions.Clear();
        var session = ShellNewMenu.TryCreate(_hwnd, out string error);
        if (session is null)
        {
            Log.Info($"Launchpad: Shell New menu unavailable: {error}");
            return false;
        }
        _newMenuSessions.Add(session);
        var sub = parent.AddSubmenu(session.CommandText);
        FillShellMenu(sub, session, session.Items);
        return true;
    }

    void FillShellMenu(PopMenu menu, ShellNewMenu session, List<ShellNewMenu.Node> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.IsSeparator) { menu.AddSeparator(); continue; }
            string label = ShellNewMenu.DisplayLabel(node.Text);
            if (string.IsNullOrWhiteSpace(label)) continue;
            if (node.IsSubmenu)
            {
                var child = menu.AddSubmenu(label);
                FillShellMenu(child, session, node.Children);
            }
            else if (node.Offset != uint.MaxValue)
            {
                uint offset = node.Offset;
                menu.Add(label, () =>
                {
                    session.Invoke(offset);
                    RefreshDesktopFilesSoon();
                });
            }
        }
    }

    /// <summary>删除桌面文件/文件夹：移到回收站（可恢复），然后立刻从列表里移除并静默重扫。</summary>
    void DeleteDesktopFile(LaunchpadEntry entry)
    {
        if (!entry.IsDesktopFile) return;
        string path = entry.Shortcut;
        if (!DesktopFiles.Delete(path)) return;
        _desktopFiles.RemoveAll(e => string.Equals(e.Shortcut, path, StringComparison.OrdinalIgnoreCase));
        _selected = -1;
        _hovered = -1;
        ApplyFilter(preserveScroll: true);
        RefreshDesktopFilesSoon();
    }

    /// <summary>系统「新建」是异步落盘的（快捷方式向导/Office 模板更慢），稍等再静默重扫桌面。</summary>
    void RefreshDesktopFilesSoon()
    {
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(550),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_closing && _filesPage && IsVisible) RefreshDesktopFiles();
        };
        timer.Start();
    }

    async void RefreshDesktopFiles()
    {
        var token = _cancel.Token;
        try
        {
            var files = await Task.Run(() => DesktopFiles.Scan(LaunchpadModel.IconSize, token), token);
            if (token.IsCancellationRequested || _closing || !_filesPage) return;
            _desktopFiles = files;
            ApplyFilter(preserveScroll: true);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error(ex, "Refreshing Desktop files"); }
    }

    /// <summary>「分类 ▸」：自动（规则 + 系统值）或手动指定一类。</summary>
    void AddCategoryMenu(PopMenu menu, LaunchpadEntry entry)
    {
        string? manualKey = null;
        try { manualKey = DockConfig.LoadOrCreate().AppOverrideFor(entry.Shortcut)?.Category; } catch { /* 配置读不了就当没手动设过 */ }
        AppCategory? manual = AppCategories.TryParse(manualKey, out var parsed) ? parsed : null;
        var categoryMenu = menu.AddSubmenu(Loc.T("Category"));
        categoryMenu.Add(Loc.T("Automatic"), () => SetCategory(entry, null), isChecked: manual is null);
        foreach (var category in Enum.GetValues<AppCategory>())
            categoryMenu.Add(AppCategories.DisplayName(category), () => SetCategory(entry, category), isChecked: manual == category);
    }

    void SetCategory(LaunchpadEntry entry, AppCategory? category)
    {
        AppOverrides.SetCategory(entry.Shortcut, category.HasValue ? AppCategories.Key(category.Value) : null);
        try { AppCategories.Assign([entry], DockConfig.LoadOrCreate()); }
        catch (Exception ex) { Log.Error(ex, "Classifying an app after a manual change"); }
        var snapshot = _all;
        _ = Task.Run(() => LaunchpadModel.SaveCache(snapshot));   // 手动分类也要写回缓存，否则下次冷启动先读到旧分类
        ApplyFilter(preserveScroll: true);   // 换了类就换段，但不要把用户滚到的位置打回顶部
    }

    /// <summary>
    /// 这个应用能不能以管理员身份启动 —— 和 <see cref="Launcher.CanRunAsAdmin"/> 同一套判据：
    /// 只有落到磁盘上的程序/快捷方式能走 runas，Store / MSIX 打包应用（shell:AppsFolder…）不行。
    /// </summary>
    static bool CanRunAsAdmin(LaunchpadEntry entry)
    {
        var target = Environment.ExpandEnvironmentVariables(entry.Target ?? entry.Shortcut);
        return System.IO.File.Exists(target)
               || entry.Shortcut.Contains("Microsoft.WindowsTerminal", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>菜单关掉后：高亮跟着走，键盘回到搜索框；但焦点已经被别的程序拿走就关面板，别抢回来。</summary>
    void AfterMenuClosed()
    {
        _menu = null;
        ClearHighlight();
        if (_closing || _dialogOpen) return;
        var foreground = GetForegroundWindow();
        GetWindowThreadProcessId(foreground, out uint pid);
        if (foreground == _hwnd || pid == (uint)Environment.ProcessId) FocusSearch();
        else Close();
    }

    /// <summary>移除手动加入启动台的一条（只删配置里的手动条目，不碰开始菜单、不碰 Dock 固定项）。</summary>
    void RemoveFromLaunchpad(LaunchpadEntry entry)
    {
        if (entry.IsWebApp)
        {
            string url = entry.WebUrl ?? entry.Shortcut;
            if (!LaunchpadPins.RemoveWebApp(url)) return;
            _all.RemoveAll(e => e.IsWebApp && WebApps.SameUrl(e.WebUrl, url));
            ApplyFilter(preserveScroll: true);
            return;
        }
        if (!LaunchpadPins.Unpin(entry.Shortcut)) return;
        _all.RemoveAll(e => e.IsCustom && LaunchpadPins.SameEntry(e, entry.Shortcut));
        ApplyFilter(preserveScroll: true);
    }

    /// <summary>改图标：先落配置，再把启动台自己的这一格重画（不重画的话菜单关掉后图标纹丝不动）。</summary>
    void SetIcon(LaunchpadEntry entry, Action apply)
    {
        apply();
        RefreshIcon(entry);
    }

    /// <summary>后台重解这一条的图标，解完在 UI 线程替换格子里的图。</summary>
    void RefreshIcon(LaunchpadEntry entry)
    {
        var token = _cancel.Token;
        // 留一条日志：用户报"点了图标没变"时，先看这行有没有出现
        Log.Info($"Launchpad: refreshing the icon of {entry.Name}");
        _ = Task.Run(() =>
        {
            LaunchpadModel.ReloadIcon(entry);   // 内部已 try/catch，失败只记日志
            IconReady(entry, token);
        });
    }

    /// <summary>给这条应用换个自定义图标文件（只改图标，不把它固定进 Dock）。</summary>
    void PickIcon(LaunchpadEntry entry)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择图标",
            Filter = "图标文件|*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.exe;*.dll|所有文件|*.*",
            CheckFileExists = true,
        };
        _dialogOpen = true;   // 对话框开着时面板会失去焦点，那不是"点到了外面"
        bool? picked;
        try { picked = dlg.ShowDialog(this); }
        finally { _dialogOpen = false; }
        if (picked != true) return;
        SetIcon(entry, () => AppOverrides.SetPath(entry.Shortcut, dlg.FileName));
    }

    /// <summary>
    /// 启动台里点任何地方（空白处、别的图标、右键）都先收掉右键菜单。
    ///
    /// 菜单是独立的分层窗口，点启动台不会经过它 —— 以前只有守护线程发现"指针离开菜单树"（3 拍 ≈120 ms）
    /// 才收，指针停在空白处时更像"点了没反应"（用户："右键菜单消失不及时"）。
    /// 点菜单自己的条目时事件不会到这里，所以不会误关刚点的那一层。
    /// </summary>
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (_menu is not null) PopMenu.CloseAllOpen();
    }

    // ───────────────────────── 输入 ─────────────────────────

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Left:
                Move(-1);
                break;
            case Key.Right:
                Move(1);
                break;
            case Key.Up:
                Move(-_layout.Columns);
                break;
            case Key.Down:
                Move(_layout.Columns);
                break;
            case Key.Home:
                Select(0);
                break;
            case Key.End:
                Select(_results.Count - 1);
                break;
            case Key.Enter:
                if (SelectedEntry is { } chosen) Launch(chosen);
                break;
            case Key.Delete:
                // Delete 键删除选中的桌面文件（移到回收站）。
                if (!_filesPage || SelectedEntry is not { IsDesktopFile: true } doomed) return;
                DeleteDesktopFile(doomed);
                break;
            default:
                return; // 其余按键（包括退格）留给搜索框
        }
        e.Handled = true;
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (e.Delta == 0 || _scroll is null) return;
        // 不用 ScrollViewer 自己的滚轮（一下跳 48px，触控板会一格一格顿）：按滚量连续滚，带一小段过渡。
        // 正在平滑滚动时在「累积目标」上继续加，而不是在中途位置上加 —— 否则快速滚会丢格（2026-12-28）。
        double baseOffset = _scrollAnimating ? _scrollMotion.Target : _scroll.VerticalOffset;
        ScrollTo(baseOffset - e.Delta / 120.0 * WheelStep, smooth: true);
        e.Handled = true;
    }

    static SolidColorBrush Frozen(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    // ───────────────────────── 列表、分段、格子 ─────────────────────────

    /// <summary>分段元素自己就是容器（<see cref="SectionView"/>），ItemsControl 只负责按视野惰性地把它们放进可视树。</summary>
    sealed class AppList : ItemsControl
    {
        protected override bool IsItemItsOwnContainerOverride(object item) => item is SectionView;
    }

    /// <summary>
    /// 一段：顶部一行小标题（左：分类名 + 紧跟的「显示全部」）+ 图标行（只放一行，或展开时多行）+ 底部分隔线。
    /// 高度按内容算：标题行 + N × 行高。
    /// </summary>
    sealed class SectionView : Grid
    {
        public Section Section { get; }

        public SectionView(LaunchpadWindow owner, Section section, int firstResultIndex)
        {
            Section = section;
            var layout = owner._layout;
            int columns = layout.Columns;
            // 「建议」段只把图标 / 行高 / 字号做小一档，列数和列格子与下方分类完全共用同一套 ColumnPitch 网格，
            // 同一列的建议图标与分类图标中心严格上下对齐（评审第 1 条；用户拍板建议改回与列数一致的 6 个）。
            bool compact = section.Compact;
            double iconSize = layout.Icon * (compact ? AppsPanelLayout.SuggestionIconRatio : 1);
            double rowHeight = layout.SectionHeight * (compact ? AppsPanelLayout.SuggestionRowRatio : 1);
            double labelSize = layout.TextSize * (compact ? AppsPanelLayout.SuggestionTextRatio : 1);
            double textInset = layout.ContentInset - layout.GridInset;   // 标题贴齐首图标外沿（评审第 3 条）

            var shown = ShownEntries(section, layout);
            int rows = Math.Max(1, (shown.Count + columns - 1) / columns);

            Width = columns * layout.ColumnPitch;
            Height = layout.SectionHeader + rows * rowHeight + (rows - 1) * layout.RowGap;
            for (int column = 0; column < columns; column++)
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.ColumnPitch) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(layout.SectionHeader) });
            for (int row = 0; row < rows; row++)
                RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });

            // 标题行：分类名 + 紧跟其后的「显示全部 / 收起」（评审第 4 条：放整行最右端视线要横跨一整行，挪到标题旁边）
            var header = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(textInset, 0, 0, 0),
            };
            header.Children.Add(new TextBlock
            {
                Text = section.Title,
                Foreground = owner._text,
                FontFamily = Font,
                FontSize = layout.SectionTextSize,
                FontWeight = FontWeights.SemiBold,
                Opacity = 0.82,
                VerticalAlignment = VerticalAlignment.Center,
            });
            if (section.Category is { } category)
            {
                var toggle = new TextBlock
                {
                    Text = section.Expanded ? Loc.T("Show Less") : Loc.T("Show All"),
                    Foreground = owner._subtle,
                    FontFamily = Font,
                    FontSize = layout.SectionTextSize,
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.Hand,
                    // 命中区域大一点：小字不好点；左留白兼作与标题的间距
                    Padding = new Thickness(0, 4, 8, 4),
                    Margin = new Thickness(10, 0, 0, 0),
                };
                toggle.MouseLeftButtonUp += (_, args) =>
                {
                    args.Handled = true;
                    owner.ToggleExpanded(category);
                };
                header.Children.Add(toggle);
            }
            SetColumnSpan(header, columns);
            SetRow(header, 0);
            Children.Add(header);

            // 图标：建议段与分类段共用同一套列格子（i % columns 列、ColumnPitch 宽），列中心一一对齐
            for (int i = 0; i < shown.Count; i++)
            {
                var tile = new TileView(owner, shown[i], firstResultIndex + i, iconSize, labelSize);
                SetColumn(tile.Root, i % columns);
                SetRow(tile.Root, 1 + i / columns);
                Children.Add(tile.Root);
            }

            // 段底分隔线，横贯整行
            var divider = new Border { Height = 1, Background = owner._divider, VerticalAlignment = VerticalAlignment.Bottom };
            SetColumnSpan(divider, columns);
            SetRowSpan(divider, rows + 1);
            Children.Add(divider);
        }
    }

    /// <summary>一个应用：图标、名称、悬停/选中高亮，以及左键启动、右键菜单。</summary>
    sealed class TileView
    {
        readonly Image _icon;
        readonly SquircleSurface _hoverLayer, _selectLayer;

        public TileView(LaunchpadWindow owner, LaunchpadEntry entry, int resultIndex, double iconSize, double labelSize)
        {
            Entry = entry;
            ResultIndex = resultIndex;
            var layout = owner._layout;
            Color baseHover = (owner._tileHover as SolidColorBrush)?.Color ?? Color.FromArgb(0x0F, 255, 255, 255);
            bool dark = baseHover.R > 128;   // 深色主题叠白、浅色主题叠黑
            double radius = iconSize * 0.34;

            // 注意：SquircleSurface.OnRender 用 DrawGeometry 画背景，WPF 会把传进去的画刷自动 Freeze！
            // 所以不能去动画 Brush.Color（上次就因此抛 InvalidOperationException 导致悬停整个失效）。
            // 这里预置两层固定画刷的背景板，只对它们各自的 Opacity（普通 UIElement 属性，不会冻结）做淡入淡出。
            _hoverLayer = new SquircleSurface
            {
                Radius = radius,
                Background = Frozen(dark ? (byte)255 : (byte)0, dark ? (byte)255 : (byte)0, dark ? (byte)255 : (byte)0, dark ? (byte)0x14 : (byte)0x18),
                BorderBrush = Frozen(dark ? (byte)255 : (byte)0, dark ? (byte)255 : (byte)0, dark ? (byte)255 : (byte)0, dark ? (byte)0x20 : (byte)0x1A),
                BorderThickness = new Thickness(1),
                Opacity = 0,
                IsHitTestVisible = false,   // 鼠标事件全部落给外层 Root，移入移出干净不抖
            };
            _selectLayer = new SquircleSurface
            {
                Radius = radius,
                Background = owner._tileSelected,
                BorderBrush = owner._tileOutline,
                BorderThickness = new Thickness(1),
                Opacity = 0,
                IsHitTestVisible = false,
            };

            // 高亮胶囊包住「图标 + 名称」本身，不再拉伸铺满整格（旧版高 114 DIU、内容只有约 71 DIU，又大又方）：
            // 宽 ~8 个字宽（列距 134 时左右各留 ~15 DIU，相邻两格高亮之间隔 ~30 DIU），高按内容自适应并垂直居中。
            double padH = iconSize * 0.16, padV = iconSize * 0.18;
            double pillWidth = Math.Max(iconSize * 2.1, labelSize * 8.0);
            double labelWidth = pillWidth - padH * 2;

            _icon = new Image
            {
                Source = entry.Icon,
                Width = iconSize,
                Height = iconSize,
                Stretch = Stretch.Uniform,
            };
            RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);

            var label = new TextBlock
            {
                Text = entry.Name,
                Foreground = owner._text,
                FontFamily = Font,
                FontSize = labelSize,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Width = labelWidth,
                Margin = new Thickness(0, layout.LabelGap, 0, 0),
            };
            TextOptions.SetTextFormattingMode(label, TextFormattingMode.Display);

            // 图标 + 名称在胶囊里水平、垂直都居中
            var stack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(padH, padV, padH, padV),
            };
            stack.Children.Add(_icon);
            stack.Children.Add(label);

            Root = new Grid
            {
                Width = pillWidth,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Background = PassThrough,   // 非 null 透明刷：胶囊区域始终可命中鼠标
            };
            Root.Children.Add(_hoverLayer);
            Root.Children.Add(_selectLayer);
            Root.Children.Add(stack);
            Root.MouseEnter += (_, _) => owner.SetHover(ResultIndex);
            Root.MouseLeave += (_, _) => owner.SetHover(-1);
            // 文件磁贴在松开时打开，移动超过系统阈值则开始向外拖放。
            Root.MouseLeftButtonDown += (_, args) =>
            {
                args.Handled = true;
                if (!entry.IsDesktopFile) { owner.Launch(entry); return; }
                _filePress = args.GetPosition(Root);
                Root.CaptureMouse();
            };
            Root.MouseMove += (_, args) =>
            {
                if (_filePress is not { } start || args.LeftButton != MouseButtonState.Pressed) return;
                if (!DesktopFileDrag.ExceedsThreshold(start, args.GetPosition(Root),
                    SystemParameters.MinimumHorizontalDragDistance, SystemParameters.MinimumVerticalDragDistance)) return;
                _filePress = null;
                Root.ReleaseMouseCapture();
                var data = DesktopFileDrag.CreateData(entry);
                if (data is null) return;
                try { DragDrop.DoDragDrop(Root, data, DragDropEffects.Copy); }
                catch (Exception ex) { Log.Error(ex, "Dragging a desktop file"); }
            };
            Root.MouseLeftButtonUp += (_, args) =>
            {
                if (_filePress is null) return;
                _filePress = null;
                var point = args.GetPosition(Root);
                bool inside = point.X >= 0 && point.Y >= 0 && point.X < Root.ActualWidth && point.Y < Root.ActualHeight;
                Root.ReleaseMouseCapture();
                args.Handled = true;
                if (inside) owner.Launch(entry);
            };
            Root.LostMouseCapture += (_, _) => _filePress = null;
            Root.MouseRightButtonUp += (_, args) =>
            {
                args.Handled = true;
                owner._selected = ResultIndex;
                owner.ApplyStates();
                owner.ShowMenu(entry);
            };

            if (owner._tilesByEntry.TryGetValue(entry, out var tiles)) tiles.Add(this);
            else owner._tilesByEntry[entry] = [this];
        }

        public LaunchpadEntry Entry { get; }

        Point? _filePress;

        /// <summary>这个格子在 <see cref="_results"/> 里的序号（同一应用出现在多段时，每格一个序号）。</summary>
        public int ResultIndex { get; }

        public Grid Root { get; }

        public void SetIcon(ImageSource? icon)
        {
            if (icon is not null) _icon.Source = icon;
        }

        public void Apply(bool selected, bool hovered)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            double hoverTo = hovered && !selected ? 1 : 0;
            double selectTo = selected ? 1 : 0;
            var hoverDur = TimeSpan.FromMilliseconds(hoverTo > 0 ? 150 : 190);
            var selectDur = TimeSpan.FromMilliseconds(selectTo > 0 ? 150 : 190);
            _hoverLayer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(hoverTo, hoverDur) { EasingFunction = ease });
            _selectLayer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(selectTo, selectDur) { EasingFunction = ease });
        }
    }

    // ───────────────────────── 投影窗口 ─────────────────────────

    /// <summary>
    /// 面板底下那圈柔和投影。单独一扇分层窗并设 <see cref="WS_EX_TRANSPARENT"/>：整扇窗对鼠标透明，
    /// 点在投影带上等于点在桌面上。（不能靠 WM_NCHITTEST 回 HTTRANSPARENT —— 那只在本进程的窗口之间生效，
    /// 透不到别的程序。）
    /// </summary>
    sealed class ShadowWindow : Window
    {
        public ShadowWindow(AppsPanelLayout layout, double peak)
        {
            Title = "WindowsDock Launchpad Shadow";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = null;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -32000;
            Top = -32000;
            Width = layout.Width + AppsPanelLayout.ShadowMargin * 2;
            Height = layout.Height + AppsPanelLayout.ShadowMargin * 2;
            Content = new SquircleShadow(AppsPanelLayout.ShadowMargin, layout.Radius,
                AppsPanelLayout.ShadowExtent, AppsPanelLayout.ShadowDrop, peak);
        }

        public IntPtr Handle { get; private set; }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Handle = new WindowInteropHelper(this).Handle;
            long ex = (long)GetWindowLongPtr(Handle, GWL_EXSTYLE);
            SetWindowLongPtr(Handle, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        }

        /// <summary>贴着面板矩形放大一圈。</summary>
        public void Place(RECT panel, double marginPx)
        {
            if (Handle == IntPtr.Zero) return;
            int m = (int)Math.Round(marginPx);
            SetWindowPos(Handle, IntPtr.Zero, panel.Left - m, panel.Top - m, panel.Width + 2 * m, panel.Height + 2 * m,
                SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER);
        }

        public void PinTopmost()
        {
            if (Handle == IntPtr.Zero) return;
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }
}

/// <summary>
/// <c>--launchpad</c> 的进程外壳：只为一个窗口起一个 Application，窗口关掉进程就退出；
/// 语言跟配置走，启动台里的文字才会和别人做好的中文表一致。
/// </summary>
internal sealed class LaunchpadApp : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error(args.Exception, "Unhandled exception");
            args.Handled = true;
        };
        Theme.Refresh();
        Theme.SetMode(DockConfig.LoadOrCreate().Settings.Theme);
        Loc.Init(DockConfig.LoadOrCreate().Settings.Language);
        Log.Info("Launchpad opened from the command line");
        MainWindow = LaunchpadWindow.Open();
    }
}
