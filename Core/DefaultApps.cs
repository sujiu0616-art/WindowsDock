namespace WindowsDock.Core;

/// <summary>
/// Builds the first-run Dock. The icon library remains available for all apps.
/// 本机没有注册的应用会跳过，已有配置不会重新生成。
/// </summary>
internal static class DefaultApps
{
    internal const string ComputerTarget = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";

    internal static IReadOnlyList<string> Targets { get; } =
    [
        LibraryTarget("settings"),
        LibraryTarget("edge"),
        ComputerTarget,
        LibraryTarget("notepad")
    ];

    static string LibraryTarget(string key) => IconLibrary.Entries.First(e => e.Key == key).Target;

    public static List<DockItemConfig> Discover()
    {
        var result = new List<DockItemConfig> { StartMenu.CreateConfig() };
        foreach (string target in Targets)
        {
            string? name = ShellItems.DisplayName(target);
            if (string.IsNullOrWhiteSpace(name) && target == ComputerTarget) name = Loc.T("This PC");
            if (!string.IsNullOrWhiteSpace(name))
                result.Add(new DockItemConfig { Name = name, Target = target, IconStyle = "white" });
        }
        return result;
    }
}
