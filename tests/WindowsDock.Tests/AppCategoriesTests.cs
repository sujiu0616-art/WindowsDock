using System.IO;
using WindowsDock.Core;

namespace WindowsDock.Tests;

/// <summary>应用面板的自动分类：关键词的边界判定、规则的优先顺序、系统分类值的映射、手动覆盖最优先。</summary>
public class AppCategoriesTests
{
    [Theory]
    [InlineData("password", "word", false)]
    [InlineData("microsoft word", "word", true)]
    [InlineData("chatgpt", "chat", false)]
    [InlineData("qq音乐", "qq", true)]            // 紧挨汉字算词边界
    [InlineData("腾讯qq", "qq", true)]
    [InlineData("visual studio code", "code", true)]
    [InlineData("barcode generator", "code", false)]
    [InlineData("网易云音乐", "音乐", true)]
    [InlineData("微信开发者工具", "微信", true)]     // 中文按包含比
    public void Latin_keywords_need_word_boundaries_but_cjk_counts_as_one(string haystack, string keyword, bool expected) =>
        Assert.Equal(expected, AppCategories.Hit(haystack, keyword));

    // 期望值用 int 写：测试类是 public，而 AppCategory 是 internal，不能出现在 public 方法的签名里
    [Theory]
    [InlineData("Google Chrome", null, null, (int)AppCategory.Utilities)]      // 浏览器是上网工具，不混进信息与阅读
    [InlineData("Microsoft Edge", null, null, (int)AppCategory.Utilities)]
    [InlineData("Firefox", null, null, (int)AppCategory.Utilities)]
    [InlineData("QQ浏览器", null, null, (int)AppCategory.Utilities)]           // 浏览器组先于社交，不被「qq」抢走
    [InlineData("Mozilla Thunderbird", null, null, (int)AppCategory.Productivity)] // 不被浏览器厂商词误伤
    [InlineData("网易有道翻译", null, null, (int)AppCategory.Utilities)]         // 翻译/词典也是工具
    [InlineData("DeepL", null, null, (int)AppCategory.Utilities)]
    [InlineData("有道云笔记", null, null, (int)AppCategory.Productivity)]        // 效率组在前，不受「有道」影响
    [InlineData("天气", null, null, (int)AppCategory.Information)]
    [InlineData("LibreTV", null, "127.0.0.1-F4CF6DF2_e5bwe3jy28wa4!App", (int)AppCategory.Entertainment)]
    [InlineData("QQ音乐", null, null, (int)AppCategory.Entertainment)]          // 娱乐先于社交收走
    [InlineData("腾讯QQ", null, null, (int)AppCategory.Social)]
    [InlineData("微信", null, null, (int)AppCategory.Social)]
    [InlineData("微信开发者工具", null, null, (int)AppCategory.Developer)]       // 开发先于社交收走
    [InlineData("Adobe Acrobat", null, null, (int)AppCategory.Information)]      // 信息先于创意收走
    [InlineData("Adobe Photoshop", null, null, (int)AppCategory.Creativity)]
    [InlineData("FL Studio", null, null, (int)AppCategory.Creativity)]
    [InlineData("Android Studio", null, null, (int)AppCategory.Developer)]
    [InlineData("OBS Studio", null, null, (int)AppCategory.Creativity)]
    [InlineData("Steam", null, null, (int)AppCategory.Games)]
    [InlineData("Xbox", null, null, (int)AppCategory.Games)]
    [InlineData("Visual Studio Code", null, null, (int)AppCategory.Developer)]
    [InlineData("Trae CN", null, null, (int)AppCategory.Developer)]
    [InlineData("ChatGPT", null, null, (int)AppCategory.Productivity)]
    [InlineData("微信读书", null, null, (int)AppCategory.Information)]          // 必须抢在社交的「微信」前面
    [InlineData("WeRead", null, "Tencent.WeRead_abc123", (int)AppCategory.Information)]
    [InlineData("抖音", null, null, (int)AppCategory.Social)]                   // 微软本机给 8=社交，从娱乐挪过来
    [InlineData("抖音直播伴侣", null, null, (int)AppCategory.Social)]
    [InlineData("快手", null, null, (int)AppCategory.Social)]
    [InlineData("TikTok", null, null, (int)AppCategory.Social)]
    [InlineData("企业微信", null, null, (int)AppCategory.Social)]
    [InlineData("LibreOffice", null, null, (int)AppCategory.Productivity)]
    [InlineData("Obsidian", null, null, (int)AppCategory.Productivity)]
    [InlineData("Clash Verge", null, null, (int)AppCategory.Utilities)]
    [InlineData("7-Zip", null, null, (int)AppCategory.Utilities)]
    [InlineData("NVIDIA 控制面板", null, null, (int)AppCategory.Utilities)]
    [InlineData("PowerToys", null, null, (int)AppCategory.Utilities)]
    [InlineData("AutoHotkey", null, null, (int)AppCategory.Utilities)]
    [InlineData("Everything", null, null, (int)AppCategory.Utilities)]
    [InlineData("截图工具", null, null, (int)AppCategory.Utilities)]
    [InlineData("Snipaste", null, null, (int)AppCategory.Utilities)]
    [InlineData("scrcpy", null, null, (int)AppCategory.Utilities)]
    [InlineData("escrcpy", null, null, (int)AppCategory.Utilities)]
    [InlineData("IntelliJ IDEA", null, null, (int)AppCategory.Developer)]       // intel 不抢 IntelliJ
    [InlineData("Bandicam", null, null, (int)AppCategory.Creativity)]           // 录屏仍归创意
    [InlineData("燕云十六声", null, null, (int)AppCategory.Games)]
    [InlineData("网易大神", null, null, (int)AppCategory.Games)]
    [InlineData("Nahimic", null, null, (int)AppCategory.Utilities)]
    [InlineData("Windows 安全中心", null, null, (int)AppCategory.Utilities)]
    [InlineData("WorkBuddy", null, null, (int)AppCategory.Productivity)]
    [InlineData("Kdenlive", null, null, (int)AppCategory.Creativity)]
    [InlineData("Notepad", null, null, null)]                              // 没命中：交给系统值 / 其他
    [InlineData("Zebra Widget", null, null, null)]
    public void Rules_pick_the_first_matching_group(string name, string? aumid, string? exe, int? expected) =>
        Assert.Equal(expected, (int?)AppCategories.ByRules(name, exe, aumid));

    [Theory]
    [InlineData("com.github.marktext", "git", false)]        // GitHub 托管应用的 AUMID 不再误伤开发组
    [InlineData("openai.codex_2p2nqsd0c76g0!app", "code", false)]
    [InlineData("spotifyab.spotifymusic_z7nekbletc8y", "spotify", true)]
    [InlineData("chrome._crx_fmgjjmmmlfcabfkddbjimcfncm", "chrome", true)]
    public void Aumid_matching_splits_tokens_and_needs_six_chars_for_prefixes(string aumid, string keyword, bool expected) =>
        Assert.Equal(expected, AppCategories.HitAumid(aumid, keyword));

    [Fact]
    public void The_display_name_wins_over_what_the_aumid_or_path_suggests()
    {
        // ChatGPT 的打包 AUMID 是 OpenAI.Codex…，不能被 code/codex 抢去开发组
        Assert.Equal(AppCategory.Productivity,
            AppCategories.ByRules("ChatGPT", null, "OpenAI.Codex_2p2nqsd0c76g0!App", company: "OpenAI"));
        // marktext / Clash Verge 的 AUMID 里带 com.github.*，不再被 git 抢去开发组
        Assert.Equal(AppCategory.Productivity, AppCategories.ByRules("marktext", null, "com.github.marktext"));
        Assert.Equal(AppCategory.Utilities, AppCategories.ByRules("Clash Verge", null, "com.github.clash-verge-rev"));
    }

    [Fact]
    public void Browser_hosted_web_apps_are_not_classified_as_the_browser()
    {
        // Chrome 的 --app 快捷方式：exe 是 chrome_proxy.exe、AUMID 是 Chrome._crx_…，但它是独立网页应用
        Assert.Equal(AppCategory.Productivity,
            AppCategories.ByRules("Gmail", @"C:\Program Files\Google\Chrome\Application\chrome_proxy.exe", "Chrome._crx_fmgj"));
        Assert.Null(AppCategories.ByRules("Muse", @"C:\Program Files\Google\Chrome\Application\chrome_proxy.exe", "Chrome._crx_xxx"));
    }

    [Fact]
    public void Vendor_metadata_and_description_cover_apps_that_are_not_in_the_keyword_list()
    {
        // 公司名定性：任意机器上同一厂商的冷门产品也归对
        Assert.Equal(AppCategory.Creativity, AppCategories.ByRules("Creative Cloud Installer", null, null, company: "Adobe Inc."));
        Assert.Equal(AppCategory.Utilities, AppCategories.ByRules("Mystery Tool", null, null, company: "Kaspersky Lab"));
        Assert.Equal(AppCategory.Developer, AppCategories.ByRules("Toolbox", null, null, company: "JetBrains s.r.o."));
        Assert.Equal(AppCategory.Games, AppCategories.ByRules("EA Installer", null, null, company: "Electronic Arts Inc."));
        // 版本信息里的产品名 / 描述兜住名字看不出来的程序
        Assert.Equal(AppCategory.Information, AppCategories.ByRules("PdfCraft", null, null, description: "PdfCraft PDF workbench"));
        Assert.Equal(AppCategory.Utilities, AppCategories.ByRules("UTC", null, null, product: "Bulk Crap Uninstaller"));
        Assert.Equal(AppCategory.Utilities, AppCategories.ByRules("HuionTablet", null, null, company: "ShenZhen Huion Animation Technology Co.Ltd."));
    }

    [Fact]
    public void Rules_also_look_at_the_program_path_the_aumid_and_the_game_list()
    {
        Assert.Equal(AppCategory.Games, AppCategories.ByRules("Launcher", @"D:\Steam\steam.exe", null));
        Assert.Equal(AppCategory.Entertainment, AppCategories.ByRules("Listen", null, "SpotifyAB.SpotifyMusic_z7nekbletc8y"));
        Assert.Equal(AppCategory.Games, AppCategories.ByRules("Foo", null, null, game: true));
        Assert.Equal(AppCategory.Entertainment, AppCategories.ByRules("YouTube", null, null, url: "https://www.youtube.com/"));
    }

    [Theory]
    [InlineData(3, (int)AppCategory.Games)]
    [InlineData(8, (int)AppCategory.Social)]                 // 本机实测：QQ、抖音
    [InlineData(5, (int)AppCategory.Productivity)]
    [InlineData(13, (int)AppCategory.Productivity)]
    [InlineData(6, (int)AppCategory.Creativity)]
    [InlineData(23, (int)AppCategory.Creativity)]
    [InlineData(16, (int)AppCategory.Entertainment)]
    [InlineData(26, (int)AppCategory.Entertainment)]
    [InlineData(14, (int)AppCategory.Information)]
    [InlineData(25, (int)AppCategory.Information)]
    [InlineData(15, (int)AppCategory.Developer)]
    [InlineData(9, (int)AppCategory.Utilities)]                // 本机实测：计算器 / 便笺 / PowerToys / 显卡面板
    public void Known_system_values_map_to_our_categories(int value, int expected) =>
        Assert.Equal((int?)expected, (int?)AppCategories.FromSystemValue(value));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]    // 辅助功能
    [InlineData(2)]    // 其他
    [InlineData(10)]
    [InlineData(20)]   // 不认识的值
    public void Other_and_unknown_values_give_no_information(int value) =>
        Assert.Null(AppCategories.FromSystemValue(value));

    [Fact]
    public void Default_category_order_matches_the_users_list()
    {
        // 用户 2026-12-27 指定：社交、信息与阅读、效率与财务、创意、开发工具、娱乐、游戏、实用工具、其他
        Assert.Equal(
            new[]
            {
                AppCategory.Social, AppCategory.Information, AppCategory.Productivity, AppCategory.Creativity,
                AppCategory.Developer, AppCategory.Entertainment, AppCategory.Games, AppCategory.Utilities, AppCategory.Other,
            },
            AppCategories.DefaultOrder);
        Assert.Equal(AppCategories.DefaultOrder, AppCategories.Order(null));
        Assert.Equal(AppCategories.DefaultOrder, AppCategories.Order([]));
    }

    [Fact]
    public void Category_order_follows_the_saved_keys_and_appends_the_rest()
    {
        // 用户自定义顺序只管认识的键：去的重、忽略不认识的，没提到的按默认顺序补在后面
        var order = AppCategories.Order(["games", "  OTHER ", "bogus", "games"]);
        Assert.Equal(AppCategory.Games, order[0]);
        Assert.Equal(AppCategory.Other, order[1]);
        Assert.Equal(AppCategory.Social, order[2]);                    // 默认顺序的第一个
        Assert.Equal(order.Count, order.Distinct().Count());
        Assert.Equal(Enum.GetValues<AppCategory>().Length, order.Count);
        foreach (var category in Enum.GetValues<AppCategory>())
            Assert.Contains(category, order);
    }

    [Fact]
    public void Launchpad_settings_default_to_suggestions_on_and_the_default_order()
    {
        var settings = new DockSettings();
        Assert.True(settings.LaunchpadSuggestions);
        Assert.Empty(settings.LaunchpadCategoryOrder);

        settings.LaunchpadSuggestions = false;
        settings.LaunchpadCategoryOrder = ["games", "social"];
        var copy = new DockSettings();
        copy.CopyFrom(settings);
        Assert.False(copy.LaunchpadSuggestions);
        Assert.Equal(["games", "social"], copy.LaunchpadCategoryOrder);
    }

    [Fact]
    public void Config_keys_round_trip()
    {
        foreach (var category in Enum.GetValues<AppCategory>())
        {
            Assert.True(AppCategories.TryParse(AppCategories.Key(category), out var parsed));
            Assert.Equal(category, parsed);
        }
        Assert.False(AppCategories.TryParse(null, out _));
        Assert.False(AppCategories.TryParse("", out _));
        Assert.False(AppCategories.TryParse("automatic", out _));
        Assert.Equal("other", AppCategories.Key(AppCategory.Other));
        Assert.Equal("developer tools", AppCategories.Key(AppCategory.Developer));
    }

    [Fact]
    public void The_manual_category_beats_the_rules()
    {
        string dir = Path.Combine(Path.GetTempPath(), "windowsdock-cats-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var exe = Path.Combine(dir, "chrome.exe");
            File.WriteAllText(exe, "");
            var entry = new LaunchpadEntry("Chrome", exe, exe);
            var config = new DockConfig();
            config.AppOverrides.Add(new AppOverride { Target = exe, Category = "games" });

            AppCategories.Assign([entry], config, new Dictionary<string, int>());

            Assert.Equal(AppCategory.Games, entry.Category);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch { } }
    }

    [Fact]
    public void Rules_beat_the_system_value_and_the_system_value_beats_otherwise()
    {
        var chrome = new LaunchpadEntry("Chrome", @"C:\apps\chrome.exe", @"C:\apps\chrome.exe");
        var zebra = new LaunchpadEntry("Zebra Widget", ShellItems.AppsFolder + "Zebra.Widgets_abc123!App");
        var system = new Dictionary<string, int> { ["W~chrome.exe"] = 15, ["P~Zebra.Widgets_abc123!App"] = 5 };
        var config = new DockConfig();

        AppCategories.Assign([chrome, zebra], config, system);

        Assert.Equal(AppCategory.Utilities, chrome.Category);      // 规则说浏览器 → 实用工具，不听系统的 15
        Assert.Equal(AppCategory.Productivity, zebra.Category);    // 规则没命中 → 用系统值 5
    }

    [Theory]
    [InlineData("LibreTV - 免费在线视频搜索与观看平台", "LibreTV")]
    [InlineData("Visual Studio Code - Insiders", "Visual Studio Code - Insiders")]   // 版本名不是宣传语，保留
    [InlineData("Bitdefender - Total Security", "Bitdefender - Total Security")]     // 尾巴不够长，保留
    [InlineData("LibreOffice (64-bit)", "LibreOffice")]
    public void Taglines_are_stripped_without_cutting_real_edition_names(string raw, string expected) =>
        Assert.Equal(expected, LaunchpadModel.Clean(raw));

    [Fact]
    public void Apps_marked_as_games_in_the_settings_and_web_apps_are_classified_too()
    {
        var exe = @"C:\apps\foo launcher.exe";
        var game = new LaunchpadEntry("Foo Launcher", exe, exe);
        var web = new LaunchpadEntry("Bilibili", "https://www.bilibili.com/", "https://www.bilibili.com/", true,
            "https://www.bilibili.com/");
        var config = new DockConfig();
        config.Settings.GameApps.Add(exe);

        AppCategories.Assign([game, web], config, new Dictionary<string, int>());

        Assert.Equal(AppCategory.Games, game.Category);
        Assert.Equal(AppCategory.Entertainment, web.Category);
    }
}
