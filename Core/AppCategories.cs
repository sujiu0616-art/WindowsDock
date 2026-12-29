using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Win32;

namespace WindowsDock.Core;

/// <summary>
/// 应用面板的自动分类。枚举顺序就是胶囊的顺序，照 macOS 26.1 的排法
/// （其他在最前，其后 效率与财务 / 社交 / 创意 / 娱乐 / 信息与阅读 / 游戏）；
/// 「开发工具」是我们照 Windows 开始菜单的分类补的，排在最后。
/// </summary>
internal enum AppCategory
{
    Other = 0,
    Productivity,
    Social,
    Creativity,
    Entertainment,
    Information,
    Games,
    Developer,
    Utilities,
}

/// <summary>
/// 一条应用属于哪一类。优先级：**右键里手动改的 → 内置关键词规则 → 系统开始菜单的分类 → 其他**。
///
/// 为什么规则排在系统值前面：Windows 把分类写在注册表
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Start\TileProperties\&lt;键名&gt;\Category</c>，
/// 本机实测 239 个带值的应用里只有 40% 有真实分类（第三方开发工具几乎全是 0），而且同一个应用的
/// 开始菜单条目和打包条目未必一致。规则表是我们自己定的，知名应用落在哪一类是确定的；
/// 系统值只用来给规则没覆盖到的应用（尤其商店 / 系统应用）补一个比"其他"更准的答案。
///
/// 键名是 <c>W~&lt;AUMID&gt;</c>（Win32 快捷方式）或 <c>P~&lt;PFN&gt;!App</c>（打包应用），
/// <see cref="AppIdentity.FromTarget"/> 给出的正是这个 AUMID，所以能直接对上。
/// </summary>
internal static class AppCategories
{
    // ── 名字与配置键 ─────────────────────────────────────────────────────

    /// <summary>英文源文本（走 <see cref="Loc.T"/> 翻译）；也是写进配置的键（转小写）。</summary>
    public static string EnglishName(AppCategory category) => category switch
    {
        AppCategory.Productivity => "Productivity & Finance",
        AppCategory.Social => "Social",
        AppCategory.Creativity => "Creativity",
        AppCategory.Entertainment => "Entertainment",
        AppCategory.Information => "Information & Reading",
        AppCategory.Games => "Games",
        AppCategory.Developer => "Developer Tools",
        AppCategory.Utilities => "Utilities",
        _ => "Other",
    };

    public static string DisplayName(AppCategory category) => Loc.T(EnglishName(category));

    /// <summary>写进 <see cref="AppOverride.Category"/> 的键（小写英文，和界面语言无关）。</summary>
    public static string Key(AppCategory category) => EnglishName(category).ToLowerInvariant();

    public static bool TryParse(string? key, out AppCategory category)
    {
        category = AppCategory.Other;
        if (string.IsNullOrWhiteSpace(key)) return false;
        string text = key.Trim().ToLowerInvariant();
        foreach (AppCategory value in Enum.GetValues(typeof(AppCategory)))
            if (Key(value) == text) { category = value; return true; }
        return false;
    }

    /// <summary>
    /// 启动台里分类分段的默认顺序（用户 2026-12-27 给定）：
    /// 社交 → 信息与阅读 → 效率与财务 → 创意 → 开发工具 → 娱乐 → 游戏 → 实用工具 → 其他。
    /// 「建议」固定在最上方，不参与排序、不在这个表里。
    /// </summary>
    public static readonly AppCategory[] DefaultOrder =
    [
        AppCategory.Social,
        AppCategory.Information,
        AppCategory.Productivity,
        AppCategory.Creativity,
        AppCategory.Developer,
        AppCategory.Entertainment,
        AppCategory.Games,
        AppCategory.Utilities,
        AppCategory.Other,
    ];

    /// <summary>
    /// 把配置里保存的分类键列表（<see cref="DockSettings.LaunchpadCategoryOrder"/>）规整成完整、无重复的顺序：
    /// 认识的分类按配置的顺序排在前面，没提到的（新版本加的分类、写错的键）按默认顺序补在后面。
    /// </summary>
    public static List<AppCategory> Order(IEnumerable<string>? keys)
    {
        var result = new List<AppCategory>();
        if (keys is not null)
            foreach (string key in keys)
                if (TryParse(key, out var category) && !result.Contains(category)) result.Add(category);
        foreach (var category in DefaultOrder)
            if (!result.Contains(category)) result.Add(category);
        foreach (var category in Enum.GetValues<AppCategory>())
            if (!result.Contains(category)) result.Add(category);
        return result;
    }

    // ── 系统开始菜单的分类值 ─────────────────────────────────────────────

    /// <summary>
    /// 注册表里的 Category 值 → 我们的分类。数值来自 Windows 11 新版开始菜单（对照表见
    /// windowsloop / ElevenForum 的整理）；本机实测 8 是 QQ 和抖音，所以按「社交」处理 ——
    /// 网上那张表把它归在"其他"，但这两个明显是社交应用，以本机证据为准。
    /// 9 在 Windows 开始菜单里是「工具」（计算器 / 便笺 / PowerToys / NVIDIA 控制面板等一大堆），
    /// 对应我们的「实用工具」—— 以前它被当成无信息吞进「其他」，是"其他"段过大的主因。
    /// 返回 null 表示"系统没给有用的信息"（0、其他类、不认识的值），交给规则和"其他"兜底。
    /// </summary>
    public static AppCategory? FromSystemValue(int value) => value switch
    {
        3 => AppCategory.Games,               // Solitaire 等在这一个值上
        5 or 13 => AppCategory.Productivity,
        8 => AppCategory.Social,
        9 => AppCategory.Utilities,           // 工具：计算器 / 便笺 / PowerToys / 显卡控制面板…
        6 or 7 or 22 or 23 => AppCategory.Creativity,
        16 or 17 or 26 => AppCategory.Entertainment,
        14 or 21 or 24 or 25 => AppCategory.Information,
        15 => AppCategory.Developer,
        _ => null,                            // 1 辅助功能 / 2、4、10 其他：都归"其他"
    };

    const string SystemPath = @"Software\Microsoft\Windows\CurrentVersion\Start\TileProperties";
    static readonly TimeSpan SystemTtl = TimeSpan.FromMinutes(5);
    static Dictionary<string, int>? _system;
    static long _systemReadAt;

    /// <summary>
    /// 系统开始菜单给每个应用的分类值（键 = 注册表子键全名，值 = Category），缓存 5 分钟。
    /// 在后台线程读：244 个子键一次几十毫秒，别放到 UI 线程。
    /// </summary>
    public static IReadOnlyDictionary<string, int> ReadSystem()
    {
        var cached = _system;
        long now = Environment.TickCount64;
        if (cached is not null && now - _systemReadAt < SystemTtl.TotalMilliseconds) return cached;
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(SystemPath);
            if (root is not null)
                foreach (string name in root.GetSubKeyNames())
                {
                    using var sub = root.OpenSubKey(name);
                    if (sub?.GetValue("Category") is int value && value != 0) map[name] = value;
                }
        }
        catch (Exception ex)
        {
            // 读不到只是少了系统给的提示，应用照样进"其他"，不影响使用
            Log.Error(ex, "Reading the Start menu categories");
        }
        _system = map;
        _systemReadAt = now;
        return map;
    }

    internal static void InvalidateForTests()
    {
        _system = null;
        _systemReadAt = 0;
    }

    // ── 关键词规则 ───────────────────────────────────────────────────────

    /// <summary>
    /// 规则组按顺序判，先命中的组说了算：游戏 → 开发 → 微信读书特例 → 浏览器（实用工具）→ 娱乐 → 社交 → 效率 → 信息 → 创意 → 实用工具。
    /// 顺序是为了解决跨组冲突：「QQ音乐」先被娱乐收走，剩下的「QQ」才是社交；
    /// 「微信开发者工具」先被开发收走；「微信读书」必须在社交的「微信」前面被信息收走；
    /// 「Adobe Acrobat」先被信息收走，「Adobe Photoshop」才轮到创意；
    /// 浏览器组放在社交前面：否则「QQ浏览器」会先命中社交的「qq」（评审第 3 条：浏览器是工具，不混进信息与阅读）。
    /// 实用工具主组放最后：它的词（NVIDIA / AMD / 7-Zip / 截图 / 翻译词典…）不抢前面的知名应用。
    /// </summary>
    static readonly (AppCategory Category, string[] Keywords)[] Rules =
    [
        (AppCategory.Games, new[]
        {
            "steam", "epic games", "battle.net", "battlenet", "ubisoft", "uplay", "ea app", "eaapp", "gog galaxy",
            "xbox", "wegame", "riot", "game", "games", "minecraft", "mojang", "curseforge", "modrinth", "playnite",
            "gameloop", "gamebar", "solitaire", "纸牌", "原神", "mihoyo", "hoyoplay", "米哈游", "崩坏", "星穹铁道",
            "鸣潮", "王者", "和平精英", "无畏契约", "valorant", "genshin", "黑神话", "wukong", "palworld",
            "cs2", "csgo", "yuzu", "ryujinx", "pcsx2", "rpcs3", "cemu", "xenia", "emulator", "模拟器", "游戏",
            "rockstar", "blizzard", "暴雪", "itch", "netease game", "uu booster", "leigod", "dnf", "地下城",
            "逆水寒", "蛋仔派对", "第五人格", "\\steamapps\\", "\\wegame\\",
            "\\epic games\\", "\\battle.net\\", "\\ubisoft\\", "\\riot games\\", "\\gog galaxy\\", "\\steam\\",
            "网易大神", "燕云十六声", "异人之下", "永劫无间", "绝区零", "英雄联盟", "league of legends", "穿越火线",
            "qq飞车", "天涯明月刀", "剑网", "梦幻西游", "大话西游", "率土之滨", "阴阳师", "光遇", "泰拉瑞亚", "gta",
            "grand theft auto", "red dead", "cyberpunk", "elden ring", "baldur", "apex legends", "fortnite", "pubg",
            "dota", "overwatch", "守望先锋", "roblox", "fifa", "文明", "stellaris", "hearts of iron",
            "europa universalis", "crusader kings", "total war", "全面战争", "刺客信条", "assassin", "far cry",
            "看门狗", "watch dogs", "resident evil", "生化危机", "monster hunter", "怪物猎人", "final fantasy",
            "最终幻想", "nier", "只狼", "sekiro", "dark souls", "hollow knight", "dead cells", "terraria", "stardew",
            "星露谷", "among us", "糖豆人", "fall guys", "taptap", "4399", "7k7k", "uu加速器", "雷神加速", "奇游",
            "迅游", "biubiu",
        }),
        (AppCategory.Developer, new[]
        {
            "visual studio", "vscode", "code", "pycharm", "intellij", "idea", "webstorm", "rider", "clion", "goland",
            "phpstorm", "rubymine", "datagrip", "rstudio", "cursor", "trae", "zcode", "windsurf", "qoder",
            "antigravity", "kiro", "codex", "opencode", "claude code", "dsh", "devenv", "eclipse", "netbeans",
            "hbuilder", "sublime", "notepad++", "vim", "neovim", "emacs", "terminal", "powershell", "wt", "wsl",
            "git", "github", "gitlab", "sourcetree", "tortoisegit", "docker", "podman", "postman", "insomnia",
            "hoppscotch", "dbeaver", "navicat", "heidisql", "mysql", "mongodb", "redis", "putty", "winscp",
            "filezilla", "mobaxterm", "xshell", "finalshell", "termius", "python", "jupyter", "anaconda", "conda",
            "node", "nodejs", "jdk", "dotnet", "sdk", "cmake", "mingw", "msys", "llvm", "unity", "unreal", "godot",
            "android studio", "开发者工具", "devtools", "fiddler", "wireshark", "charles", "vmware", "virtualbox",
            "jetbrains", "vagrant", "terraform", "minikube", "cuda", "nsight", "matlab", "wolfram", "mathematica",
            "maple", "comsol", "ansys", "hfss", "xcode",
            "codebuddy", "zed", "tabby", "wezterm", "kubernetes", "k8s", "parallels", "hyper-v", "gcc", "gdb",
            "gradle", "maven",
            "inno setup", "nsis", "qt creator", "qtcreator", "delphi", "lazarus", "ssms", "sql server management",
            "pgadmin", "gitkraken", "apifox", "apipost", "swagger", "mitmproxy", "alacritty", "cmder", "conemu",
            "qemu", "rustrover", "fleet", "dataspell", "arduino", "platformio", "keil", "stm32", "proteus",
            "multisim", "ltspice", "quartus", "vivado", "modelsim", "altium", "easyeda", "立创eda", "nmap", "burp",
            "ghidra", "x64dbg", "ollydbg", "sysinternals", "procmon", "procexp", "ilspy", "dnspy", "resharper",
        }),
        // 特例：微信读书必须在社交组前面收走（否则名字里的「微信」先命中社交）
        (AppCategory.Information, new[] { "weread", "微信读书" }),
        // 浏览器 = 上网工具，归实用工具（评审第 3 条：信息与阅读只留天气/地图/资讯/阅读这类内容消费）。
        // 放社交前，避免「QQ浏览器」被「qq」收走。
        (AppCategory.Utilities, new[]
        {
            "browser", "浏览器", "chrome", "chromium", "edge", "firefox", "brave", "opera", "vivaldi", "arc",
            "360se", "360chrome", "qqbrowser", "ucbrowser", "sogou explorer", "夸克浏览器", "360安全浏览器",
            "360 安全浏览器", "waterfox", "librewolf", "tor browser", "yandex browser", "safari",
        }),
        (AppCategory.Entertainment, new[]
        {
            "netflix", "disney", "hulu", "prime video", "youtube", "bilibili", "哔哩哔哩", "b站", "iqiyi", "爱奇艺",
            "youku", "优酷", "腾讯视频", "mango", "芒果", "migu", "咪咕", "spotify", "cloudmusic", "网易云",
            "kugou", "酷狗", "kuwo", "酷我", "qqmusic", "apple music", "itunes", "soundcloud", "tidal", "music",
            "音乐", "vlc", "mpv", "potplayer", "kmplayer", "media player", "player", "movies", "tv", "video",
            "视频", "电影", "播客", "podcast", "radio", "收音机",
            "mpc-be", "mpc-hc", "foobar2000", "foobar", "aimp", "winamp", "媒体播放器", "电影和电视", "播放器",
            "影视", "影院", "twitch", "hbo", "paramount", "peacock", "crunchyroll", "央视频", "西瓜视频", "斗鱼",
            "虎牙", "汽水音乐", "动漫", "anime", "plex", "jellyfin", "emby", "kodi", "deezer", "bandcamp",
            "audible", "喜马拉雅", "蜻蜓fm", "荔枝",
        }),
        (AppCategory.Social, new[]
        {
            "wechat", "weixin", "微信", "qq", "discord", "telegram", "whatsapp", "slack", "mastodon", "weibo",
            "微博", "dingtalk", "钉钉", "feishu", "飞书", "lark", "teams", "wemeet", "tencent meeting", "腾讯会议",
            "zoom", "messenger", "instagram", "reddit", "twitter", "kakao", "viber", "skype", "mattermost",
            "rocket.chat", "signal", "snapchat", "小红书", "xiaohongshu", "rednote", "知乎", "zhihu", "豆瓣",
            "douban", "贴吧", "tieba", "mastodon",
            "wxwork", "企业微信", "tim", "line", "陌陌", "momo", "soul", "即刻",
            // 抖音 / 快手：微软本机开始菜单给的值是 8（社交），从娱乐组挪过来
            "douyin", "抖音", "tiktok", "kuaishou", "快手",
            "threads", "kakaotalk", "google meet", "webex", "探探", "tantan", "积目", "blued", "酷安", "coolapk",
            "虎扑", "hupu", "nga", "linkedin", "领英", "facebook", "bluesky", "最右", "皮皮虾",
        }),
        (AppCategory.Productivity, new[]
        {
            "office", "word", "excel", "powerpoint", "ppt", "wps", "onenote", "outlook", "notion", "obsidian",
            "typora", "marktext", "joplin", "logseq", "anki", "note", "notes", "sticky", "便笺", "便签", "笔记",
            "todo", "todoist", "to do", "to-do", "ticktick", "滴答", "tasks", "任务", "reminders", "提醒",
            "calendar", "日历", "mail", "邮件", "thunderbird", "foxmail", "onedrive", "dropbox", "网盘", "阿里云盘",
            "bank", "银行", "alipay", "支付宝", "paypal", "wallet", "钱包", "finance", "财务", "trading", "交易",
            "证券", "股票", "基金", "同花顺", "东方财富", "雪球", "京东", "taobao", "淘宝", "pinduoduo",
            "拼多多", "amazon", "shopping", "购物", "chatgpt", "claude", "kimi", "chatglm", "智谱", "豆包",
            "doubao", "文心", "通义", "qwen", "copilot", "gemini", "deepseek", "xmind", "teamviewer", "anydesk",
            "todesk", "sunlogin", "向日葵", "remote desktop", "远程桌面",
            "libreoffice", "openoffice", "flomo", "网易邮箱大师", "aliyundrive", "坚果云", "nutstore", "icloud",
            "google drive", "迅雷", "thunder", "idm", "free download manager", "fdm", "motrix", "qbittorrent",
            "utorrent", "aria2", "云闪付", "rustdesk", "parsec", "grok", "perplexity", "poe", "le chat", "mistral",
            "腾讯元宝", "秘塔", "metaso", "夸克网盘",
            "onlyoffice", "softmaker", "evernote", "印象笔记", "有道云笔记", "语雀", "yuque", "roam", "remnote",
            "notability", "goodnotes", "xournal", "drawboard", "omnifocus", "mailbird", "em client", "emclient",
            "mega", "pcloud", "bitcomet", "比特彗星", "115网盘", "天翼云盘", "微云", "weiyun", "pikpak", "eagleget",
            "xdown", "美团", "饿了么", "招商银行", "工商银行", "建设银行", "农业银行", "中国银行", "交通银行",
            "平安银行", "中信银行", "浦发银行", "民生银行", "光大银行", "兴业银行", "华夏银行", "广发银行",
            "邮储银行", "大智慧", "通达信", "腾讯文档", "金山文档", "石墨文档", "shimo", "workbuddy", "hermes agent",
            "云电脑", "gmail",
        }),
        (AppCategory.Information, new[]
        {
            "acrobat", "pdf", "sumatra", "foxit", "reader", "kindle", "book", "books", "阅读", "读书", "漫画",
            "comic", "news", "新闻", "资讯", "weather", "天气", "map", "maps", "地图", "高德", "amap",
            "wiki", "wikipedia", "zotero", "mendeley", "endnote", "calibre",
            "epub", "rss", "feedly", "inoreader", "百度地图", "腾讯地图", "墨迹天气",
            "readest", "夸克", "掌阅", "ireader", "京东读书", "mupdf", "okular", "evince",
            "google earth", "12306", "携程", "ctrip", "飞猪", "去哪儿", "qunar",
            "booking", "airbnb", "航旅纵横", "今日头条", "toutiao", "腾讯新闻", "网易新闻", "新浪新闻", "澎湃",
            "flipboard", "reeder", "wiktionary", "百度百科", "baike",
        }),
        (AppCategory.Creativity, new[]
        {
            "photoshop", "illustrator", "lightroom", "premiere", "after effects", "audition", "adobe", "figma",
            "canva", "davinci", "blender", "cinema 4d", "c4d", "3ds max", "3dsmax", "maya", "zbrush", "substance",
            "sketchup", "rhino", "autocad", "coreldraw", "corel", "gimp", "krita", "inkscape", "affinity", "paint",
            "画图", "vectorcraft", "obs", "bandicam", "audacity", "reaper", "fl studio", "flstudio", "ableton",
            "cubase", "protools", "studio one", "lmms", "cakewalk", "logic", "剪映", "capcut", "final cut",
            "motion", "handbrake", "format factory", "格式工厂", "ffmpeg", "mkvtoolnix", "xmedia", "picsart",
            "meitu", "美图", "醒图", "snapseed", "camera", "相机", "照片", "photos", "相册", "gallery", "sketch",
            "pixelmator", "procreate", "freeform", "无线稿", "solidworks", "catia", "creo", "autodesk", "fusion",
            "inventor", "revit", "archicad", "tekla", "keyshot", "lumion", "v-ray", "enscape", "twinmotion",
            "clipchamp", "cad",
            "即时设计", "pixso", "mastergo", "会声会影", "爱剪辑", "必剪", "honeyview", "irfanview", "acdsee",
            "eagle", "billfish", "稿定设计",
            "darktable", "rawtherapee", "capture one", "dxo", "luminar", "topaz", "fotor", "photoscape",
            "faststone image", "axure", "墨刀", "modao", "蓝湖", "lanhu", "jsdesign", "创客贴", "花瓣", "huaban",
            "站酷", "zcool", "vegas", "filmora", "万兴", "喵影", "shotcut", "kdenlive", "openshot", "avid",
            "mediacomposer", "powerdirector", "shanaencoder", "megui", "staxrip", "avidemux", "garageband",
            "reason", "bitwig", "renoise", "izotope", "waves", "native instruments", "kontakt", "suno", "udio",
            "houdini", "marvelous designer", "bambu studio", "bambu", "prusaslicer", "cura", "orcaslicer",
            "streamlabs", "xsplit", "xnview", "jpegview", "nomacs", "imageglass", "qview", "freecad", "librecad",
            "qcad", "draftsight", "中望", "zwcad", "浩辰", "gstarcad", "天正", "civil 3d", "navisworks",
        }),
        // 实用工具：系统工具 / 驱动 / 压缩 / 安全 / 截图 / 代理 / 手机助手（放最后，不抢前面组）
        (AppCategory.Utilities, new[]
        {
            "powertoys", "translucenttb", "autohotkey", "ahk", "listary", "everything", "ditto", "utools", "quicker",
            "wox", "kaspersky", "卡巴斯基", "huorong", "火绒", "安全卫士", "电脑管家", "mcafee", "norton",
            "nvidia", "geforce", "nvapp", "amd", "intel", "鲁大师", "hwinfo", "aida64", "cpu-z", "cpuz", "gpu-z",
            "gpuz", "crystaldiskinfo", "crystaldiskmark", "diskgenius", "7-zip", "7zip", "winrar", "bandizip",
            "360压缩", "rufus", "ventoy", "ultraiso", "daemon tools", "clash", "v2ray", "shadowsocks", "vpn",
            "scrcpy", "escrcpy", "爱思助手", "i4tools", "华为手机助手", "小米助手", "snipping tool", "截图工具",
            "截图", "snipaste", "pixpin", "greenshot", "sharex", "flameshot", "faststone capture", "geek uninstaller",
            "uninstall tool", "revo uninstaller", "驱动精灵", "驱动人生",
            "rainmeter", "start11", "startallback", "startisback", "explorerpatcher", "windhawk", "winaero",
            "dism++", "ccleaner", "cleanmgr", "process explorer", "process monitor", "autoruns", "sysinternals",
            "balenaetcher", "etcher", "win32diskimager", "picpick", "lightshot", "copyq", "anytxt", "eset", "nod32",
            "avast", "avg", "bitdefender", "malwarebytes", "trend micro", "毒霸", "金山毒霸", "avira", "小红伞",
            "comodo", "adwcleaner", "windows defender", "windows 安全中心", "安全中心", "sechealthui", "windows 防火墙", "firewall", "haozip", "好压", "peazip",
            "nanazip", "winzip", "unrar", "驱动总裁", "hwmonitor", "hd tune", "hd sentinel", "分区助手", "acronis",
            "true image", "傲梅", "aomei", "easeus", "msi afterburner", "afterburner", "rivatuner", "furmark", "occt",
            "prime95", "memtest", "throttlestop", "icue", "ghub", "logitech g hub", "synapse", "lenovo vantage",
            "lenovo utility", "lenovoutility", "lenovo hotkeys", "lenovo pc manager", "联想电脑管家", "myasus",
            "armoury crate", "dolby", "nahimic", "sound blaster", "realtek", "wacom", "huion", "uninstaller",
            "bulk crap uninstaller", "bcuninstaller", "windows memory cleaner", "memory cleaner", "wiztree",
            "treesize", "spacesniffer", "windirstat", "openhardwaremonitor", "flclash", "显卡", "控制面板",
            // 翻译 / 词典也是工具，归实用工具（不混进信息与阅读）；「有道云笔记」在效率组更靠前，不受影响
            "translate", "翻译", "有道", "deepl", "dictionary", "词典", "eudic", "欧路词典",
            "goldendict", "lingoes", "海词", "iciba", "youdao",
        }),
    ];

    /// <summary>
    /// 关键词命中判定。中文关键词直接按包含比；拉丁关键词要求命中处两侧是词边界 ——
    /// 左右相邻不能还是 ASCII 字母数字（「password」里没有「word」，「chatgpt」里没有「chat」），
    /// 但紧挨汉字算边界（「QQ音乐」里的「qq」算命中）。
    /// </summary>
    internal static bool Hit(string haystack, string keyword)
    {
        if (keyword.Length == 0) return false;
        bool latin = keyword.All(c => c < 0x80);
        int at = haystack.IndexOf(keyword, StringComparison.Ordinal);
        while (at >= 0)
        {
            if (!latin) return true;
            bool leftOk = at == 0 || !IsAsciiWord(haystack[at - 1]);
            int end = at + keyword.Length;
            bool rightOk = end == haystack.Length || !IsAsciiWord(haystack[end]);
            if (leftOk && rightOk) return true;
            at = haystack.IndexOf(keyword, at + 1, StringComparison.Ordinal);
        }
        return false;
    }

    static bool IsAsciiWord(char c) => c < 0x80 && char.IsLetterOrDigit(c);

    /// <summary>
    /// AUMID / 网址里的命中：按非字母数字拆词，**整词等于关键词**，或**关键词 ≥ 6 个字符且是该词的前缀**。
    /// 打包应用的 AUMID 常把名字连写（<c>SpotifyAB.SpotifyMusic_…</c> → 词 <c>spotifymusic</c>），前缀匹配才对得上；
    /// 但不能像「只要起点是边界」那样松：那样 <c>code</c> 会命中 <c>OpenAI.Codex</c> 里的 <c>codex</c>、
    /// <c>git</c> 会命中 GitHub 托管应用 AUMID 的 <c>com.github.*</c>，把 ChatGPT 判成开发工具、
    /// marktext / Clash Verge 也全进了开发组（2026-12-27 本机实测）。
    /// </summary>
    internal static bool HitAumid(string haystack, string keyword)
    {
        if (keyword.Length == 0) return false;
        if (!keyword.All(c => c < 0x80)) return haystack.Contains(keyword, StringComparison.Ordinal);
        int i = 0;
        while (i < haystack.Length)
        {
            if (!IsAsciiWord(haystack[i])) { i++; continue; }
            int start = i;
            while (i < haystack.Length && IsAsciiWord(haystack[i])) i++;
            var token = haystack.AsSpan(start, i - start);
            if (token.SequenceEqual(keyword)) return true;
            if (keyword.Length >= 6 && token.StartsWith(keyword, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    // ── 厂商规则（公司名 → 分类）────────────────────────────────────────

    /// <summary>
    /// 公司名能唯一决定分类的厂商：硬件/OEM/外设/安全厂商 → 实用工具，JetBrains/GitHub 等 → 开发，
    /// Adobe/Corel 等 → 创意，游戏发行商 → 游戏。这样**任意机器**上同一厂商的任何产品（包括冷门工具）
    /// 都能归对类，不靠逐个应用写关键词。腾讯 / 微软 / 网易 / Google 这种产品线横跨多类的厂商不放进来。
    /// </summary>
    static readonly (AppCategory Category, string[] Vendors)[] Vendors =
    [
        (AppCategory.Utilities, new[]
        {
            "nvidia", "advanced micro devices", "intel", "realtek", "dolby", "a-volute", "huion", "wacom", "logitech",
            "razer", "corsair", "steelseries", "lenovo", "dell", "hewlett-packard", "hp inc", "asustek", "asus",
            "micro-star", "gigabyte", "acer", "samsung", "synaptics", "kaspersky", "eset", "avast", "avg",
            "bitdefender", "malwarebytes", "mcafee", "norton", "symantec", "trend micro", "avira", "iobit", "piriform",
            "qihoo", "huorong",
        }),
        (AppCategory.Developer, new[]
        {
            "jetbrains", "github", "docker", "postman", "unity technologies", "gitkraken", "sublime", "anaconda",
        }),
        (AppCategory.Creativity, new[]
        {
            "adobe", "corel", "serif", "autodesk", "maxon", "blackmagic design", "foundry", "sidefx",
            "blender foundation", "inkscape", "krita", "techsmith", "wondershare", "cyberlink", "magix", "steinberg",
            "image-line", "ableton", "avid",
        }),
        (AppCategory.Games, new[]
        {
            "valve", "electronic arts", "ubisoft", "rockstar games", "cd projekt", "bethesda", "square enix", "capcom",
            "sega", "bandai namco", "mihoyo", "hoyoverse", "krafton", "riot games", "blizzard", "activision",
            "take-two", "fromsoftware", "koei tecmo", "konami", "nexon",
        }),
    ];

    static AppCategory? ByVendor(string company)
    {
        string text = company.Trim().ToLowerInvariant();
        foreach (var (category, vendors) in Vendors)
            foreach (string vendor in vendors)
                if (Hit(text, vendor)) return category;
        return null;
    }

    // ── exe 版本信息（任意 Win32 软件都有：公司 / 产品名 / 描述）────────────

    readonly record struct AppMeta(string? Company, string? Product, string? Description);

    static readonly ConcurrentDictionary<string, AppMeta> MetaCache = new(StringComparer.OrdinalIgnoreCase);

    static AppMeta Metadata(string? exe)
    {
        if (string.IsNullOrWhiteSpace(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return default;
        return MetaCache.GetOrAdd(exe, static path =>
        {
            try
            {
                if (!File.Exists(path)) return default;
                var info = FileVersionInfo.GetVersionInfo(path);
                return new AppMeta(Clean(info.CompanyName), Clean(info.ProductName), Clean(info.FileDescription));
            }
            catch (Exception)
            {
                return default;   // 没权限 / 不是 PE 文件：不影响分类，继续用名字和路径
            }
            static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        });
    }

    /// <summary>
    /// 只按规则判一条应用（不看系统值、不看手动覆盖）；没有命中返回 null。
    /// 分四层，先命中的层说了算：① 显示名（用户看到的名字最可信）→ ② 厂商（公司名）
    /// → ③ exe 路径 / 文件名 / 产品名 / 描述（严格词边界）→ ④ AUMID、网址（<see cref="HitAumid"/> 拆词）。
    /// 浏览器装的网页应用（Chrome/Edge 的 --app 快捷方式）只认显示名：它的 exe 和 AUMID 都属于浏览器本身，
    /// 不能把浏览器的分类（实用工具）套到 Gmail / 任意网页应用上。
    /// </summary>
    public static AppCategory? ByRules(string name, string? exePath, string? aumid, string? url = null, bool game = false,
        string? company = null, string? product = null, string? description = null)
    {
        if (game) return AppCategory.Games;

        var nameWords = new List<string>(1);
        if (!string.IsNullOrWhiteSpace(name))
        {
            string lower = name.Trim().ToLowerInvariant();
            // LibreTV / AppleTV 这类连写的电视应用：中间没有空格，"tv" 的整词边界规则匹配不到，按结尾判娱乐
            if (lower.Length >= 3 && lower.EndsWith("tv", StringComparison.Ordinal) && char.IsLetter(lower[^3]))
                return AppCategory.Entertainment;
            nameWords.Add(lower);
        }
        if (Find(nameWords, Hit) is { } byName) return byName;

        if (IsBrowserHosted(exePath, aumid)) return null;

        if (!string.IsNullOrWhiteSpace(company) && ByVendor(company) is { } byVendor) return byVendor;

        var words = new List<string>(6);
        Add(words, exePath);
        if (!string.IsNullOrWhiteSpace(exePath)) Add(words, Path.GetFileNameWithoutExtension(exePath));
        Add(words, company);
        Add(words, product);
        Add(words, description);
        if (Find(words, Hit) is { } byWords) return byWords;

        var identifiers = new List<string>(2);
        Add(identifiers, aumid);
        Add(identifiers, url);
        return Find(identifiers, HitAumid);
    }

    static void Add(List<string> into, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text)) into.Add(text.Trim().ToLowerInvariant());
    }

    static AppCategory? Find(List<string> haystacks, Func<string, string, bool> match)
    {
        if (haystacks.Count == 0) return null;
        foreach (var (category, keywords) in Rules)
            foreach (string keyword in keywords)
                foreach (string text in haystacks)
                    if (match(text, keyword)) return category;
        return null;
    }

    /// <summary>
    /// 浏览器托管的网页应用快捷方式：exe 是 chrome_proxy.exe / msedge_proxy.exe / brave_proxy.exe，
    /// 或 AUMID 带 <c>_crx_</c>（Chrome / Edge 的 --app 快捷方式）。
    /// </summary>
    static bool IsBrowserHosted(string? exePath, string? aumid)
    {
        if (!string.IsNullOrEmpty(aumid) && aumid.Contains("_crx_", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrEmpty(exePath)) return false;
        string file = Path.GetFileName(exePath);
        return file.Equals("chrome_proxy.exe", StringComparison.OrdinalIgnoreCase)
            || file.Equals("msedge_proxy.exe", StringComparison.OrdinalIgnoreCase)
            || file.Equals("brave_proxy.exe", StringComparison.OrdinalIgnoreCase);
    }

    // ── 给条目定类 ───────────────────────────────────────────────────────

    /// <summary>规则表有变化（新增/调整关键字、优先级）时 +1，让 launchpad-cache.json 里旧分类失效重算。</summary>
    public const int RulesVersion = 1;

    /// <summary>给一批条目定类并写回 <see cref="LaunchpadEntry.Category"/>（后台线程调用）。</summary>
    public static void Assign(IReadOnlyList<LaunchpadEntry> entries, DockConfig? config = null) =>
        Assign(entries, config ?? DockConfig.LoadOrCreate(), ReadSystem());

    internal static void Assign(IReadOnlyList<LaunchpadEntry> entries, DockConfig config, IReadOnlyDictionary<string, int> system)
    {
        var games = config.Settings.GameApps;
        foreach (var entry in entries)
        {
            var manual = config.AppOverrideFor(entry.Shortcut)?.Category;
            entry.Category = TryParse(manual, out var chosen) ? chosen : Classify(entry, system, games);
            entry.HasCategory = true;
        }
    }

    /// <summary>一条条目的自动分类：规则 → 系统值 → 其他。</summary>
    internal static AppCategory Classify(LaunchpadEntry entry, IReadOnlyDictionary<string, int> system, IReadOnlyList<string> games)
    {
        string? exe = null, aumid = null, url = null;
        if (entry.IsWebApp)
        {
            url = entry.WebUrl ?? entry.Shortcut;
        }
        else
        {
            var identity = AppIdentity.FromTarget(entry.Shortcut);
            aumid = identity.Aumid;
            exe = identity.ExePath;
            // 登记回退条目的 Shortcut 就是 exe 本身；解析不出身份时直接拿目标路径比
            if (exe is null && entry.Target is { } target && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                exe = Environment.ExpandEnvironmentVariables(target);
        }
        bool game = exe is not null && GameLibrary.IsGame(exe, games);
        var meta = Metadata(exe);
        if (ByRules(entry.Name, exe, aumid, url, game, meta.Company, meta.Product, meta.Description) is { } ruled) return ruled;
        if (aumid is not null)
        {
            if (system.TryGetValue("W~" + aumid, out int value) || system.TryGetValue("P~" + aumid, out value))
                if (FromSystemValue(value) is { } fromSystem) return fromSystem;
        }
        return AppCategory.Other;
    }
}
