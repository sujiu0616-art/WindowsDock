using System.Runtime.InteropServices;
using System.Text;

namespace WindowsDock.Core;

/// <summary>
/// 启动台「文件」页右键「新建」：直接用系统桌面背景的 Shell 上下文菜单（IShellFolder::CreateViewObject → IContextMenu），
/// 把系统自己的「新建」子菜单原样搬到 PopMenu 里显示，点击时调回 Shell 的命令 —— 菜单项（文件夹/快捷方式/文本文档/
/// Office/第三方 ShellNew）和实际创建行为都与桌面右键新建对齐，不自己拼 ShellNew 注册表模板。
/// </summary>
internal sealed class ShellNewMenu : IDisposable
{
    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string name,
            out uint eaten, out IntPtr pidl, ref uint attrs);
        [PreserveSig] int EnumObjects(IntPtr hwnd, uint flags, out IntPtr enumIdl);
        [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid iid, out IntPtr ppv);
        [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid iid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr idl1, IntPtr idl2);
        [PreserveSig] int CreateViewObject(IntPtr hwndOwner, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFO pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
    }

    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFO pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFO pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
        [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CMINVOKECOMMANDINFO
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        public IntPtr lpParameters;
        public IntPtr lpDirectory;
        public int nShow;
        public int cbReserved2;
        public IntPtr lpReserved2;
    }

    [DllImport("shell32.dll")]
    static extern int SHGetDesktopFolder(out IShellFolder desktop);

    [DllImport("user32.dll")]
    static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    static extern int GetMenuItemCount(IntPtr menu);

    [DllImport("user32.dll")]
    static extern IntPtr GetSubMenu(IntPtr menu, int pos);

    [DllImport("user32.dll")]
    static extern int GetMenuItemID(IntPtr menu, int pos);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetMenuStringW(IntPtr menu, uint item, StringBuilder text, int maxCount, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    struct MENUITEMINFO
    {
        public int cbSize;
        public uint fMask;
        public uint fType;
        public uint fState;
        public uint wID;
        public IntPtr hSubMenu;
        public IntPtr hbmpChecked;
        public IntPtr hbmpUnchecked;
        public IntPtr dwItemData;
        public IntPtr dwTypeData;
        public uint cch;
        public IntPtr hbmpItem;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMenuItemInfoW(IntPtr menu, uint item, bool byPosition, ref MENUITEMINFO info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(IntPtr hwnd);

    static void DumpItems(List<string> lines, IntPtr menu, string indent, int depth)
    {
        int count = GetMenuItemCount(menu);
        lines.Add($"{indent}menu {menu:X} count={count}");
        for (int i = 0; i < Math.Min(count, 40); i++)
        {
            IntPtr buf = Marshal.AllocHGlobal(512);
            try
            {
                var info = new MENUITEMINFO { cbSize = Marshal.SizeOf<MENUITEMINFO>(), fMask = 0x40 | 0x1 | 0x2 | 0x4 | 0x8 | 0x10, cch = 256, dwTypeData = buf };
                bool ok = GetMenuItemInfoW(menu, (uint)i, true, ref info);
                string text = ok && buf != IntPtr.Zero ? Marshal.PtrToStringUni(buf) ?? "" : "";
                IntPtr sub = GetSubMenu(menu, i);
                lines.Add($"{indent}[{i}] ok={ok} text='{text}' id={GetMenuItemID(menu, i)} wID={info.wID} type=0x{info.fType:X} state=0x{info.fState:X} sub={sub:X} data={info.dwItemData:X}");
                if (sub != IntPtr.Zero && depth < 3) DumpItems(lines, sub, indent + "    ", depth + 1);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
    }

    const uint MF_BYPOSITION = 0x400;
    const uint CMF_NORMAL = 0x0;
    const uint WM_INITMENUPOPUP = 0x0117;

    /// <summary>一个菜单节点：文本、对应的 Shell 命令偏移（分隔/子菜单为 -1）、子节点。</summary>
    public sealed class Node
    {
        public string Text = "";
        public uint Offset = uint.MaxValue;
        public bool IsSeparator;
        public List<Node> Children = [];
        public bool IsSubmenu => Children.Count > 0;
    }

    readonly IContextMenu _cm;
    readonly IntPtr _hwnd;
    readonly uint _idFirst;
    IntPtr _menu;   // 保留到 Dispose：部分 Shell 上下文菜单在 InvokeCommand 时还会用自己建的 HMENU

    public string CommandText { get; private set; } = "";
    public List<Node> Items { get; private set; } = [];

    ShellNewMenu(IContextMenu cm, IntPtr hwnd, uint idFirst, IntPtr menu)
    {
        _cm = cm;
        _hwnd = hwnd;
        _idFirst = idFirst;
        _menu = menu;
    }

    public static ShellNewMenu? TryCreate(IntPtr hwnd, out string error)
    {
        error = "";
        try
        {
            int hr = SHGetDesktopFolder(out var desktop);
            if (hr < 0 || desktop is null) { error = $"SHGetDesktopFolder 0x{hr:X8}"; return null; }
            object? obj;
            try
            {
                var iid = typeof(IContextMenu).GUID;
                hr = desktop.CreateViewObject(hwnd, ref iid, out obj);
            }
            finally { Marshal.ReleaseComObject(desktop); }
            if (hr < 0 || obj is not IContextMenu cm) { error = $"CreateViewObject(IContextMenu) 0x{hr:X8}"; return null; }

            IntPtr menu = CreatePopupMenu();
            if (menu == IntPtr.Zero) { Marshal.ReleaseComObject(cm); error = "CreatePopupMenu failed"; return null; }
            uint idFirst = 1;
            try
            {
                hr = cm.QueryContextMenu(menu, 0, idFirst, 0x7FFE, CMF_NORMAL);
                if (hr < 0) { error = $"QueryContextMenu 0x{hr:X8}"; Marshal.ReleaseComObject(cm); return null; }
                var top = ReadLevel(menu, idFirst);
                // Windows 桌面背景菜单里「新建」是一个带子菜单的顶层项；按系统菜单当前语言的名字找，
                // 兼容系统语言变化，找不到时退回第一个有子项的候选（调试探针会打印完整结构）。
                Node? newNode = FindNewNode(top);
                if (newNode is null) { error = "no New submenu in desktop context menu"; Marshal.ReleaseComObject(cm); return null; }
                if (obj is IContextMenu3 cm3)
                {
                    // Windows 11 的桌面背景菜单把「新建」子菜单做成懒加载：QueryContextMenu 后里面只有一个占位项，
                    // 必须先对那个子菜单发一次 WM_INITMENUPOPUP（交给 IContextMenu3.HandleMenuMsg2），Shell 才会
                    // 按注册表把文件夹/快捷方式/ShellNew 扩展项填进来。
                    string wanted = CleanLabel(newNode.Text);
                    for (int i = 0; i < GetMenuItemCount(menu); i++)
                    {
                        IntPtr sub = GetSubMenu(menu, i);
                        if (sub == IntPtr.Zero || CleanLabel(MenuText(menu, i)) != wanted) continue;
                        cm3.HandleMenuMsg2(WM_INITMENUPOPUP, sub, IntPtr.Zero, out _);
                        newNode.Children = ReadLevel(sub, idFirst);
                        break;
                    }
                }
                if (newNode.Children.Count == 0)
                {
                    error = "New submenu is empty";
                    Marshal.ReleaseComObject(cm);
                    return null;
                }
                var result = new ShellNewMenu(cm, hwnd, idFirst, menu)
                {
                    CommandText = CleanLabel(newNode.Text),
                    Items = newNode.Children,
                };
                menu = IntPtr.Zero;   // ownership moved to ShellNewMenu
                return result;
            }
            finally { if (menu != IntPtr.Zero) DestroyMenu(menu); }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Log.Error(ex, "ShellNewMenu create");
            return null;
        }
    }

    /// <summary>把系统菜单文本的助记符（&amp;）和括号快捷键（如 新建(W)）去掉，给自绘 PopMenu 显示。</summary>
    public static string DisplayLabel(string s) => CleanLabel(s);

    static string CleanLabel(string s)
    {
        s = s.Replace("&", "").Trim();
        int p = s.LastIndexOfAny(['(', '（']);
        if (p > 0 && (s.EndsWith(')') || s.EndsWith('）'))) s = s[..p].Trim();
        return s;
    }

    static Node? FindNewNode(List<Node> top)
    {
        // 优先匹配系统菜单文本；Windows 各语言「新建」：New / 新建 / 新規作成 / Neu / Nuevo / Nouveau / Nuovo / Novo ...
        string[] names = ["新建", "New", "新規", "Neu", "Nuevo", "Nouveau", "Nuovo", "Novo", "Nieuw", "Nowy", "Новый", "Yeni", "새로"];
        foreach (var n in top)
        {
            if (!n.IsSubmenu || n.IsSeparator) continue;
            string label = CleanLabel(n.Text);
            foreach (var name in names)
                if (string.Equals(label, name, StringComparison.OrdinalIgnoreCase)) return n;
        }
        // 没匹配到就找包含 ShellNew 特征项（文件夹/Folder/文件夹）的顶层子菜单
        foreach (var n in top)
        {
            if (!n.IsSubmenu || n.IsSeparator) continue;
            foreach (var c in n.Children)
            {
                string t = CleanLabel(c.Text);
                if (t is "文件夹" or "Folder" or "New folder" || t.StartsWith("Folder", StringComparison.OrdinalIgnoreCase))
                    return n;
            }
        }
        return null;
    }

    static List<Node> ReadLevel(IntPtr menu, uint idFirst)
    {
        var list = new List<Node>();
        int count = Math.Min(GetMenuItemCount(menu), 300);
        for (int i = 0; i < count; i++)
        {
            string text = MenuText(menu, i);
            IntPtr sub = GetSubMenu(menu, i);
            int id = GetMenuItemID(menu, i);
            var node = new Node
            {
                Text = text,
                Offset = id > 0 && (uint)id >= idFirst ? (uint)id - idFirst : uint.MaxValue,
                IsSeparator = text.Length == 0 && sub == IntPtr.Zero,
            };
            if (sub != IntPtr.Zero) node.Children = ReadLevel(sub, idFirst);
            list.Add(node);
        }
        return list;
    }

    static string MenuText(IntPtr menu, int pos)
    {
        var sb = new StringBuilder(256);
        int n = GetMenuStringW(menu, (uint)pos, sb, sb.Capacity, MF_BYPOSITION);
        return n > 0 ? sb.ToString().Replace("&", "") : "";
    }

    /// <summary>触发系统 New 子菜单里的某一条（offset 是相对 idCmdFirst 的命令号）。</summary>
    public bool Invoke(uint offset)
    {
        try
        {
            var pici = new CMINVOKECOMMANDINFO
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFO>(),
                fMask = 0,
                hwnd = _hwnd,
                lpVerb = (IntPtr)offset,   // MAKEINTRESOURCE 命令号
                nShow = 1,                 // SW_SHOWNORMAL
            };
            int hr = _cm.InvokeCommand(ref pici);
            if (hr < 0) { Log.Info($"ShellNewMenu: InvokeCommand({offset}) failed 0x{hr:X8}"); return false; }
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "ShellNewMenu invoke");
            return false;
        }
    }

    public void Dispose()
    {
        if (_menu != IntPtr.Zero) { DestroyMenu(_menu); _menu = IntPtr.Zero; }
        try { Marshal.ReleaseComObject(_cm); } catch (Exception) { }
    }

    /// <summary>诊断命令 <c>--probe-new-menu</c>：验证 TryCreate 能拿到系统 New 子菜单（可选测试新建文件夹）。</summary>
    public static int Probe(bool invokeFolder = false)
    {
        string path = Path.Combine(Path.GetTempPath(), "wd-new-menu-probe.txt");
        var lines = new List<string>();
        try
        {
            IntPtr hwnd = CreateWindowExW(0, "STATIC", "ShellNewProbe", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            var session = TryCreate(hwnd, out string error);
            lines.Add($"TryCreate={(session is not null)} error={error}");
            if (session is not null)
            {
                using (session)
                {
                    lines.Add($"CommandText={session.CommandText} items={session.Items.Count}");
                    foreach (var n in session.Items)
                        lines.Add($"  [{(n.IsSeparator ? "---" : n.Text)}] off={(n.Offset == uint.MaxValue ? "-" : n.Offset.ToString())} children={n.Children.Count}");
                    if (invokeFolder)
                    {
                        var folder = session.Items.FirstOrDefault(n => !n.IsSeparator && n.Offset != uint.MaxValue
                            && DisplayLabel(n.Text).Contains("文件夹", StringComparison.Ordinal));
                        if (folder is not null)
                        {
                            bool ok = session.Invoke(folder.Offset);
                            lines.Add($"invoke folder [{folder.Text}] off={folder.Offset} -> {ok}");
                        }
                        else lines.Add("no folder item found");
                    }
                }
            }
            if (hwnd != IntPtr.Zero) DestroyWindow(hwnd);
        }
        catch (Exception ex) { lines.Add("error: " + ex); }
        File.WriteAllLines(path, lines);
        return 0;
    }
}
