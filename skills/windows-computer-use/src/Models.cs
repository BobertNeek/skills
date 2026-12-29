using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WinCua;

internal sealed record RectDto(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public int CenterX => X + Width / 2;
    public int CenterY => Y + Height / 2;
}

internal sealed record MonitorDto(
    int Index,
    string Device,
    bool Primary,
    RectDto Bounds,
    RectDto WorkArea,
    int DpiX,
    int DpiY,
    double Scale);

internal sealed record WindowDto(
    long Hwnd,
    string HwndHex,
    int Pid,
    string Process,
    string Title,
    string ClassName,
    string State,
    bool Visible,
    bool Cloaked,
    bool IsForeground,
    int MonitorIndex,
    int ZOrder,
    RectDto Bounds);

internal sealed record ElementDto(
    int Id,
    string ControlType,
    string Name,
    string AutomationId,
    string ClassName,
    string? Value,
    string? ToggleState,
    bool? IsSelected,
    bool? IsExpanded,
    bool Enabled,
    bool Offscreen,
    int Depth,
    string[] Patterns,
    int[] RuntimeId,
    RectDto ScreenBounds,
    RectDto WindowBounds,
    int CenterX,
    int CenterY);

internal sealed record SnapshotState(
    long Hwnd,
    string Process,
    string Title,
    RectDto WindowBounds,
    DateTimeOffset CapturedAt,
    List<ElementDto> Elements);

internal static class DesktopQuery
{
    public static List<MonitorDto> GetMonitors()
    {
        var list = new List<MonitorDto>();
        int idx = 0;
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref Native.RECT _, IntPtr _) =>
        {
            var mi = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (Native.GetMonitorInfo(hMon, ref mi))
            {
                uint dx = 96, dy = 96;
                _ = Native.GetDpiForMonitor(hMon, Native.MDT_EFFECTIVE_DPI, out dx, out dy);
                if (dx == 0) dx = 96;
                if (dy == 0) dy = 96;
                list.Add(new MonitorDto(
                    idx++,
                    mi.szDevice,
                    (mi.dwFlags & 1) != 0,
                    new RectDto(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Width, mi.rcMonitor.Height),
                    new RectDto(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Width, mi.rcWork.Height),
                    (int)dx,
                    (int)dy,
                    Math.Round(dx / 96.0, 2)));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static List<WindowDto> GetWindows(bool includeAll = false)
    {
        var monitors = GetMonitors();
        var fg = Native.GetForegroundWindow();
        var procCache = new Dictionary<uint, string>();
        var list = new List<WindowDto>();
        int z = 0;

        Native.EnumWindows((hWnd, _) =>
        {
            bool visible = Native.IsWindowVisible(hWnd);
            bool cloaked = Native.IsCloaked(hWnd);
            string title = Native.GetWindowTitle(hWnd);
            long exStyle = Native.GetWindowLongPtr(hWnd, Native.GWL_EXSTYLE).ToInt64();
            bool isTool = (exStyle & Native.WS_EX_TOOLWINDOW) != 0;

            if (!includeAll)
            {
                if (!visible || cloaked || string.IsNullOrWhiteSpace(title) || isTool)
                    return true;
            }

            Native.GetWindowThreadProcessId(hWnd, out uint pid);
            if (!procCache.TryGetValue(pid, out string? procName))
            {
                try { procName = Process.GetProcessById((int)pid).ProcessName; }
                catch { procName = string.Empty; }
                procCache[pid] = procName;
            }

            var rect = Native.GetAccurateWindowRect(hWnd);
            if (!includeAll && !Native.IsIconic(hWnd) && (rect.Width < 10 || rect.Height < 10))
                return true;

            string state = Native.IsIconic(hWnd) ? "minimized"
                         : Native.IsZoomed(hWnd) ? "maximized"
                         : "normal";

            int monIdx = FindMonitorIndex(hWnd, monitors);
            list.Add(new WindowDto(
                hWnd.ToInt64(),
                $"0x{hWnd.ToInt64():X}",
                (int)pid,
                procName,
                title,
                Native.GetWindowClass(hWnd),
                state,
                visible,
                cloaked,
                hWnd == fg,
                monIdx,
                z++,
                new RectDto(rect.Left, rect.Top, rect.Width, rect.Height)));
            return true;
        }, IntPtr.Zero);

        return list;
    }

    private static int FindMonitorIndex(IntPtr hWnd, List<MonitorDto> monitors)
    {
        var hMon = Native.MonitorFromWindow(hWnd, Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
        if (Native.GetMonitorInfo(hMon, ref mi))
        {
            for (int i = 0; i < monitors.Count; i++)
            {
                if (monitors[i].Device == mi.szDevice) return i;
            }
        }
        return -1;
    }

    public static WindowDto ResolveWindow(long? hwnd, string? title, string? process, int? pid, bool activeFallback = false)
    {
        if (hwnd.HasValue)
        {
            var ptr = new IntPtr(hwnd.Value);
            if (!Native.IsWindow(ptr)) throw new InvalidOperationException($"Invalid HWND: {hwnd.Value}");
            var all = GetWindows(includeAll: true);
            var exact = all.FirstOrDefault(w => w.Hwnd == hwnd.Value);
            if (exact != null) return exact;
        }

        if (!hwnd.HasValue && string.IsNullOrEmpty(title) && string.IsNullOrEmpty(process) && !pid.HasValue)
        {
            if (activeFallback)
            {
                var fg = Native.GetForegroundWindow();
                var all = GetWindows(includeAll: true);
                var exact = all.FirstOrDefault(w => w.Hwnd == fg.ToInt64());
                if (exact != null) return exact;
            }
            throw new InvalidOperationException("Specify --hwnd, --title, --process, --pid, or --active.");
        }

        var candidates = GetWindows(includeAll: false).AsEnumerable();
        if (pid.HasValue)
            candidates = candidates.Where(w => w.Pid == pid.Value);
        if (!string.IsNullOrEmpty(process))
        {
            string pNorm = process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? process[..^4] : process;
            candidates = candidates.Where(w =>
                w.Process.Equals(pNorm, StringComparison.OrdinalIgnoreCase) ||
                w.Process.Contains(pNorm, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrEmpty(title))
        {
            candidates = candidates.Where(w =>
                w.Title.Contains(title, StringComparison.OrdinalIgnoreCase) ||
                RegexSafeMatch(w.Title, title));
        }

        var matched = candidates.ToList();
        if (matched.Count == 0)
        {
            // Retry against all windows (including cloaked/tool windows)
            var allCandidates = GetWindows(includeAll: true).AsEnumerable();
            if (pid.HasValue) allCandidates = allCandidates.Where(w => w.Pid == pid.Value);
            if (!string.IsNullOrEmpty(process))
            {
                string pNorm = process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? process[..^4] : process;
                allCandidates = allCandidates.Where(w => w.Process.Equals(pNorm, StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrEmpty(title))
                allCandidates = allCandidates.Where(w => w.Title.Contains(title, StringComparison.OrdinalIgnoreCase));
            matched = allCandidates.ToList();
        }

        if (matched.Count == 0)
            throw new InvalidOperationException($"No window matched (title={title}, process={process}, pid={pid}).");

        // Prefer non-minimized, foreground, lowest z-order
        return matched
            .OrderByDescending(w => w.IsForeground)
            .ThenBy(w => w.State == "minimized" ? 1 : 0)
            .ThenBy(w => w.ZOrder)
            .First();
    }

    private static bool RegexSafeMatch(string input, string pattern)
    {
        try { return Regex.IsMatch(input, pattern, RegexOptions.IgnoreCase); }
        catch { return false; }
    }
}
