param([switch]$Apply)
$ErrorActionPreference = 'Stop'
if (-not $Apply) {
    Write-Output 'Preview only. Fixed 1680x1050, 1920x1080, 1600x900 layout from left to right. Use -Apply after checking screen geometry.'
    return
}

# Build target-path map for .lnk/.url files so newly installed games/AI apps auto-classify cleanly
$ws = New-Object -ComObject WScript.Shell
$targetMap = @{}
foreach ($deskDir in @([Environment]::GetFolderPath('DesktopDirectory'), [Environment]::GetFolderPath('CommonDesktopDirectory'))) {
    Get-ChildItem -LiteralPath $deskDir -Force -ErrorAction SilentlyContinue | ForEach-Object {
        $ext = $_.Extension.ToLowerInvariant()
        if ($ext -eq '.lnk') {
            try {
                $sc = $ws.CreateShortcut($_.FullName)
                $targetMap[$_.FullName.ToLowerInvariant()] = ($sc.TargetPath + ' ' + $sc.Arguments).Trim()
            } catch {}
        } elseif ($ext -eq '.url') {
            try {
                $urlLine = (Get-Content -LiteralPath $_.FullName -ErrorAction SilentlyContinue | Where-Object { $_ -like 'URL=*' } | Select-Object -First 1)
                if ($urlLine) { $targetMap[$_.FullName.ToLowerInvariant()] = $urlLine.Substring(4).Trim() }
            } catch {}
        }
    }
}



Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public static class DesktopOrganizerV2 {
    [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    private class ShellWindowsClass {}

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsDual), Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
    private interface IShellWindows {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)] object Item(object index);
        [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
        void Register([MarshalAs(UnmanagedType.IDispatch)] object pid, int hwnd, int swClass, out int plCookie);
        void RegisterPending(int lThreadId, ref object pvarloc, ref object pvarlocRoot, int swClass, out int plCookie);
        void Revoke(int lCookie);
        void OnNavigate(int lCookie, ref object pvarloc);
        void OnActivated(int lCookie, bool fActive);
        [return: MarshalAs(UnmanagedType.IDispatch)] object FindWindowSW(ref object pvarloc, ref object pvarlocRoot, int swClass, out int pHWND, int swfwOptions);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    private interface IServiceProvider {
        void QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppvObject);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E2-0000-0000-C000-000000000046")]
    private interface IShellBrowser {
        void GetWindow(out IntPtr phwnd);
        void ContextSensitiveHelp(bool fEnterMode);
        void InsertMenusSB(IntPtr hmenuShared, IntPtr lpMenuWidths);
        void SetMenuSB(IntPtr hmenuShared, IntPtr holemenuRes, IntPtr hwndActiveObject);
        void RemoveMenusSB(IntPtr hmenuShared);
        void SetStatusTextSB(string pszStatusText);
        void EnableModelessSB(bool fEnable);
        void TranslateAcceleratorSB(IntPtr pmsg, ushort wID);
        void BrowseObject(IntPtr pidl, uint wFlags);
        void GetViewStateStream(uint grfMode, out IntPtr ppStrm);
        void GetControlWindow(uint id, out IntPtr lphwnd);
        void SendControlMsg(uint id, uint uMsg, IntPtr wParam, IntPtr lParam, out IntPtr pret);
        void QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object ppshv);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E3-0000-0000-C000-000000000046")]
    private interface IShellView {
        void GetWindow(out IntPtr phwnd);
        void ContextSensitiveHelp(bool fEnterMode);
        void TranslateAccelerator(IntPtr pmsg);
        void EnableModeless(bool fEnable);
        void UIActivate(uint uState);
        void Refresh();
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE")]
    private interface IFolderView {
        void GetCurrentViewMode(out uint pViewMode);
        void SetCurrentViewMode(uint ViewMode);
        void GetFolder(ref Guid riid, out IntPtr ppv);
        void Item(int iItemIndex, out IntPtr ppidl);
        void ItemCount(uint uFlags, out int pcItems);
        void Items(uint uFlags, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        void GetSelectionMarkedItem(out int piItem);
        void GetFocusedItem(out int piItem);
        void GetItemPosition(IntPtr pidl, out POINT ppt);
        void GetSpacing(ref POINT ppt);
        void GetDefaultSpacing(out POINT ppt);
        [PreserveSig] int GetAutoArrange();
        void SelectItem(int iItem, uint dwFlags);
        void SelectAndPositionItems(uint cidl, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex=0)] IntPtr[] apidl, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex=0)] POINT[] apt, uint dwFlags);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E6-0000-0000-C000-000000000046")]
    private interface IShellFolder {
        void ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, ref uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
        void EnumObjects(IntPtr hwnd, uint grfFlags, out IntPtr ppenumIDList);
        void BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        void BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        void CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
        void GetAttributesOf(uint cidl, IntPtr apidl, ref uint rgfInOut);
        void GetUIObjectOf(IntPtr hwndOwner, uint cidl, IntPtr apidl, ref Guid riid, ref uint rgfReserved, out IntPtr ppv);
        void GetDisplayNameOf(IntPtr pidl, uint uFlags, IntPtr pName);
        void SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string pszName, uint uFlags, out IntPtr ppidlOut);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [DllImport("shell32.dll")]
    private static extern int SHGetDesktopFolder(out IShellFolder ppshf);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrRetToBufW(IntPtr pstr, IntPtr pidl, StringBuilder pszBuf, uint cchBuf);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);

    private class DeskItem {
        public IntPtr Pidl;
        public string Name;
        public string ParseName;
        public string Target;
    }

    public static void Arrange(System.Collections.Hashtable targetHash) {
        SHChangeNotify(0x08000000 /*SHCNE_ASSOCCHANGED*/, 0x0000 /*SHCNF_IDLIST*/, IntPtr.Zero, IntPtr.Zero);

        var sw = (IShellWindows)new ShellWindowsClass();
        object loc = 0, root = Type.Missing;
        int hwnd;
        object disp = sw.FindWindowSW(ref loc, ref root, 8, out hwnd, 1);
        var sp = (IServiceProvider)disp;
        Guid sidTop = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
        Guid iidSB = new Guid("000214E2-0000-0000-C000-000000000046");
        object sbObj;
        sp.QueryService(ref sidTop, ref iidSB, out sbObj);
        var sb = (IShellBrowser)sbObj;
        object svObj;
        sb.QueryActiveShellView(out svObj);
        var sv = (IShellView)svObj;
        sv.Refresh();
        Thread.Sleep(1200);
        var fv = (IFolderView)svObj;

        IShellFolder sf;
        SHGetDesktopFolder(out sf);

        int count;
        fv.ItemCount(0, out count);
        Console.WriteLine("Refreshed Desktop ItemCount=" + count);

        var items = new List<DeskItem>();
        IntPtr srBuf = Marshal.AllocHGlobal(512);
        try {
            for (int i = 0; i < count; i++) {
                IntPtr pidl;
                fv.Item(i, out pidl);
                sf.GetDisplayNameOf(pidl, 0, srBuf);
                var sbName = new StringBuilder(512);
                StrRetToBufW(srBuf, pidl, sbName, 512);
                sf.GetDisplayNameOf(pidl, 0x8000, srBuf);
                var sbParse = new StringBuilder(512);
                StrRetToBufW(srBuf, pidl, sbParse, 512);
                string parse = sbParse.ToString();
                string tgt = "";
                if (targetHash != null && targetHash.ContainsKey(parse.ToLowerInvariant())) {
                    tgt = (string)targetHash[parse.ToLowerInvariant()] ?? "";
                }
                items.Add(new DeskItem { Pidl = pidl, Name = sbName.ToString(), ParseName = parse, Target = tgt });
            }

            // === LEFT SCREEN: Classic Win98/XP System Top-Left + Utilities + Documents ===
            var leftSystemOrder = new List<string> {
                "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", // This PC (My Computer)
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),                             // PC (User's Files / Documents)
                "::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", // Network
                "::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", // Control Panel
                "Downloads - Shortcut"
            };
            var leftUtilities = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "Google Chrome", "Discord", "VLC media player"
            };
            var middleLaunchers = new List<string> {
                "Steam", "GOG GALAXY", "Minecraft Launcher", "Epic Games Launcher"
            };
            var middleGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "Minecraft", "Stardew Valley"
            };
            var rightAiDevOrder = new List<string> {
                "T3 Code", "Antigravity", "ChatGPT", "GitHub Desktop"
            };

            var rxAiDev = new Regex(@"(chatgpt|claude|gemini|codex|antigravity|t3 code|cursor|visual studio|vs code|github|git bash|lm studio|ollama|prompt|refactor|report_)", RegexOptions.IgnoreCase);
            var rxGameTarget = new Regex(@"^(steam://|com\.epicgames|roblox|uplay://)|\\(Steam|GOG Games|EA Games|Grinding Gear Games|XboxGames|Games & Assets|Minecraft|Roblox|Riot Games|Epic Games)\\", RegexOptions.IgnoreCase);

            DeskItem binLeft = null, binMid = null, binRight = null;
            var leftSysList = new List<DeskItem>();
            var leftUtilList = new List<DeskItem>();
            var leftDocList = new List<DeskItem>();
            var midLaunchList = new List<DeskItem>();
            var midGameList = new List<DeskItem>();
            var rightList = new List<DeskItem>();

            foreach (var it in items) {
                if (it.ParseName.Equals("::{645FF040-5081-101B-9F08-00AA002F954E}", StringComparison.OrdinalIgnoreCase)) {
                    binLeft = it; continue;
                }
                if (it.Name.Equals("Recycle Bin - Centre", StringComparison.OrdinalIgnoreCase)) {
                    binMid = it; continue;
                }
                if (it.Name.Equals("Recycle Bin - Right", StringComparison.OrdinalIgnoreCase)) {
                    binRight = it; continue;
                }
                if (leftSystemOrder.Exists(x => x.Equals(it.ParseName, StringComparison.OrdinalIgnoreCase) || x.Equals(it.Name, StringComparison.OrdinalIgnoreCase))) {
                    leftSysList.Add(it); continue;
                }
                if (rightAiDevOrder.Exists(x => x.Equals(it.Name, StringComparison.OrdinalIgnoreCase))) {
                    rightList.Add(it); continue;
                }
                if (middleLaunchers.Exists(x => x.Equals(it.Name, StringComparison.OrdinalIgnoreCase))) {
                    midLaunchList.Add(it); continue;
                }
                if (middleGames.Contains(it.Name)) {
                    midGameList.Add(it); continue;
                }
                if (leftUtilities.Contains(it.Name)) {
                    leftUtilList.Add(it); continue;
                }
                // Smart auto-classification for any new icons added later
                if (rxAiDev.IsMatch(it.Name) || (!string.IsNullOrEmpty(it.Target) && rxAiDev.IsMatch(it.Target))) {
                    rightList.Add(it); continue;
                }
                if (!string.IsNullOrEmpty(it.Target) && rxGameTarget.IsMatch(it.Target)) {
                    midGameList.Add(it); continue;
                }
                leftDocList.Add(it);
            }

            leftSysList.Sort((a, b) => {
                int ia = leftSystemOrder.FindIndex(x => x.Equals(a.ParseName, StringComparison.OrdinalIgnoreCase) || x.Equals(a.Name, StringComparison.OrdinalIgnoreCase));
                int ib = leftSystemOrder.FindIndex(x => x.Equals(b.ParseName, StringComparison.OrdinalIgnoreCase) || x.Equals(b.Name, StringComparison.OrdinalIgnoreCase));
                return ia.CompareTo(ib);
            });
            leftUtilList.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            leftDocList.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            midLaunchList.Sort((a, b) => {
                int ia = middleLaunchers.FindIndex(x => x.Equals(a.Name, StringComparison.OrdinalIgnoreCase));
                int ib = middleLaunchers.FindIndex(x => x.Equals(b.Name, StringComparison.OrdinalIgnoreCase));
                return ia.CompareTo(ib);
            });
            midGameList.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            rightList.Sort((a, b) => {
                int ia = rightAiDevOrder.FindIndex(x => x.Equals(a.Name, StringComparison.OrdinalIgnoreCase));
                int ib = rightAiDevOrder.FindIndex(x => x.Equals(b.Name, StringComparison.OrdinalIgnoreCase));
                if (ia >= 0 && ib >= 0) return ia.CompareTo(ib);
                if (ia >= 0) return -1;
                if (ib >= 0) return 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            var pidls = new List<IntPtr>();
            var pts = new List<POINT>();
            Action<DeskItem, int, int> place = (it, x, y) => {
                if (it == null) return;
                pidls.Add(it.Pidl);
                pts.Add(new POINT { X = x, Y = y });
            };

            // === LEFT SCREEN (DISPLAY3 1680x1050 @ 125%): 12 cols x 5 rows ===
            int[] leftY = { 41, 229, 417, 605, 793 };
            int col = 0, row = 0;
            foreach (var it in leftSysList) {
                place(it, 6 + col * 133, leftY[row]);
                row++; if (row >= leftY.Length) { row = 0; col++; }
            }
            if (row > 0) { col++; row = 0; }
            foreach (var it in leftUtilList) {
                place(it, 6 + col * 133, leftY[row]);
                row++; if (row >= leftY.Length) { row = 0; col++; }
            }
            if (row > 0) { col++; row = 0; }
            foreach (var it in leftDocList) {
                place(it, 6 + col * 133, leftY[row]);
                row++; if (row >= leftY.Length) { row = 0; col++; }
            }
            place(binLeft, 6 + 11 * 133, leftY[4]); // (1469, 793)

            // === MIDDLE SCREEN (DISPLAY1 1920x1080 @ 100%): 18 cols x 7 rows ===
            int[] midY = { 2, 152, 302, 452, 602, 752, 902 };
            col = 0; row = 0;
            foreach (var it in midLaunchList) {
                place(it, 1685 + col * 106, midY[row]);
                row++; if (row >= midY.Length) { row = 0; col++; }
            }
            if (row > 0) { col++; row = 0; }
            foreach (var it in midGameList) {
                place(it, 1685 + col * 106, midY[row]);
                row++; if (row >= midY.Length) { row = 0; col++; }
            }
            place(binMid, 1685 + 17 * 106, midY[6]); // (3487, 902)

            // === RIGHT SCREEN (DISPLAY2 1600x900 @ 125%, left taskbar cleared): 11 cols x 4 rows ===
            int[] rightY = { 189, 377, 565, 753 };
            col = 0; row = 0;
            foreach (var it in rightList) {
                place(it, 3704 + col * 133, rightY[row]);
                row++; if (row >= rightY.Length) { row = 0; col++; }
            }
            place(binRight, 3704 + 10 * 133, rightY[3]); // (5034, 753)

            Console.WriteLine(string.Format("Placing {0} icons: Left={1} (sys={2}, util={3}, doc={4}) + Bin | Mid={5} (launch={6}, games={7}) + Bin | Right={8} + Bin",
                pidls.Count, leftSysList.Count + leftUtilList.Count + leftDocList.Count, leftSysList.Count, leftUtilList.Count, leftDocList.Count,
                midLaunchList.Count + midGameList.Count, midLaunchList.Count, midGameList.Count, rightList.Count));

            fv.SelectAndPositionItems((uint)pidls.Count, pidls.ToArray(), pts.ToArray(), 0x20000000u);
            Thread.Sleep(400);

            int cLeft = 0, cMid = 0, cRight = 0;
            Console.WriteLine("\n=== VERIFIED KEY PLACEMENTS ===");
            foreach (var it in items) {
                POINT p;
                fv.GetItemPosition(it.Pidl, out p);
                string scr = p.X < 1680 ? "LEFT" : (p.X < 3600 ? "MIDDLE" : "RIGHT");
                if (scr == "LEFT") cLeft++; else if (scr == "MIDDLE") cMid++; else cRight++;
                if (it == binLeft || it == binMid || it == binRight ||
                    it.Name == "This PC" || it.Name == Environment.UserName || it.Name == "Network" || it.Name == "Control Panel" ||
                    it.Name == "Steam" ||
                    it.Name == "T3 Code" || it.Name == "ChatGPT") {
                    Console.WriteLine(string.Format("  [{0,-6}] ({1,5},{2,5})  {3}", scr, p.X, p.Y, it.Name));
                }
            }
            Console.WriteLine(string.Format("FINAL COUNTS BY MONITOR: LEFT={0} | MIDDLE={1} | RIGHT={2} (Total={3})", cLeft, cMid, cRight, cLeft + cMid + cRight));
        }
        finally {
            foreach (var it in items) CoTaskMemFree(it.Pidl);
            Marshal.FreeHGlobal(srBuf);
        }
    }
}
"@
[DesktopOrganizerV2]::Arrange($targetMap)
