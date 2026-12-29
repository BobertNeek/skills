using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinCua;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    [STAThread]
    public static int Main(string[] args)
    {
        Native.SetProcessDpiAwarenessContext(Native.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        string cmd = args[0].ToLowerInvariant();
        var opts = ParseArgs(args.Skip(1).ToArray());

        try
        {
            object result = cmd switch
            {
                "monitors" => DesktopQuery.GetMonitors(),
                "windows" => DesktopQuery.GetWindows(opts.Flag("all")),
                "window" => HandleWindow(opts),
                "launch" => HandleLaunch(opts),
                "inspect" => HandleInspect(opts),
                "read-text" => HandleReadText(opts),
                "capture" => HandleCapture(opts),
                "act" => HandleAct(opts),
                "click" => HandleClick(opts),
                "move" => HandleMove(opts),
                "drag" => HandleDrag(opts),
                "scroll" => HandleScroll(opts),
                "type" => HandleType(opts),
                "key" => HandleKey(opts),
                "wait" => HandleWait(opts),
                "clipboard" => HandleClipboard(opts),
                "batch" => HandleBatch(opts),
                _ => throw new ArgumentException($"Unknown command '{cmd}'. Run `win-cua --help`.")
            };

            Console.WriteLine(JsonSerializer.Serialize(result, JsonOpts));
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { ok = false, error = ex.Message, type = ex.GetType().Name }, JsonOpts));
            return 1;
        }
    }

    private static object HandleWindow(ArgBag o)
    {
        var win = ResolveWin(o, activeFallback: o.Flag("active"));
        var hWnd = new IntPtr(win.Hwnd);
        string op = (o.Get("op") ?? o.Positional(0) ?? "info").ToLowerInvariant();

        switch (op)
        {
            case "info":
                return win;
            case "focus":
            case "activate":
                bool focused = Native.ForceForeground(hWnd);
                return new { ok = focused, op, hwnd = win.Hwnd, title = win.Title };
            case "restore":
                Native.ShowWindow(hWnd, Native.SW_RESTORE);
                return new { ok = true, op, hwnd = win.Hwnd };
            case "minimize":
                Native.ShowWindow(hWnd, Native.SW_MINIMIZE);
                return new { ok = true, op, hwnd = win.Hwnd };
            case "maximize":
                Native.ShowWindow(hWnd, Native.SW_SHOWMAXIMIZED);
                return new { ok = true, op, hwnd = win.Hwnd };
            case "close":
                Native.PostMessage(hWnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                return new { ok = true, op, hwnd = win.Hwnd };
            case "topmost":
                Native.SetWindowPos(hWnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                return new { ok = true, op, hwnd = win.Hwnd };
            case "untopmost":
                Native.SetWindowPos(hWnd, Native.HWND_NOTOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                return new { ok = true, op, hwnd = win.Hwnd };
            case "move":
            case "resize":
            {
                int x = o.Int("x") ?? win.Bounds.X;
                int y = o.Int("y") ?? win.Bounds.Y;
                int w = o.Int("w") ?? o.Int("width") ?? win.Bounds.Width;
                int h = o.Int("h") ?? o.Int("height") ?? win.Bounds.Height;
                if (Native.IsIconic(hWnd) || Native.IsZoomed(hWnd)) Native.ShowWindow(hWnd, Native.SW_RESTORE);
                Native.SetWindowPos(hWnd, IntPtr.Zero, x, y, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                return new { ok = true, op, hwnd = win.Hwnd, bounds = new RectDto(x, y, w, h) };
            }
            default:
                throw new ArgumentException($"Unknown window op '{op}'. Use info, focus, restore, minimize, maximize, close, topmost, untopmost, move, resize.");
        }
    }

    private static object HandleLaunch(ArgBag o)
    {
        string target = o.Get("target") ?? o.Positional(0) ?? throw new ArgumentException("Specify executable or URI via --target or positional arg.");
        string? arguments = o.Get("args");
        string? cwd = o.Get("cwd");
        int waitMs = o.Int("wait-ms") ?? 5000;

        var psi = new ProcessStartInfo(target)
        {
            Arguments = arguments ?? "",
            UseShellExecute = true,
            WorkingDirectory = cwd ?? ""
        };
        var proc = Process.Start(psi);
        WindowDto? appeared = null;

        if (proc != null && waitMs > 0)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < waitMs)
            {
                try
                {
                    var wins = DesktopQuery.GetWindows(includeAll: false);
                    appeared = wins.FirstOrDefault(w => w.Pid == proc.Id);
                    if (appeared != null) break;
                }
                catch { }
                Thread.Sleep(150);
            }
        }

        return new { ok = true, target, pid = proc?.Id, window = appeared };
    }

    private static object HandleInspect(ArgBag o)
    {
        var win = ResolveWin(o, activeFallback: o.Flag("active") || !HasWinSelector(o));
        var elements = UiaEngine.InspectWindow(
            win,
            interactiveOnly: !o.Flag("all"),
            includeOffscreen: o.Flag("offscreen"),
            maxDepth: o.Int("depth") ?? 24,
            maxElements: o.Int("max") ?? 250,
            nameFilter: o.Get("name"),
            controlFilter: o.Get("control"),
            automationIdFilter: o.Get("automation-id"),
            saveState: !o.Flag("no-save"));

        return new
        {
            ok = true,
            window = new { win.Hwnd, win.HwndHex, win.Process, win.Title, win.State, win.Bounds },
            count = elements.Count,
            statePath = UiaEngine.StatePath,
            elements
        };
    }

    private static object HandleReadText(ArgBag o)
    {
        var win = ResolveWin(o, activeFallback: o.Flag("active") || !HasWinSelector(o));
        var lines = UiaEngine.ReadWindowText(win, o.Int("max") ?? 400);
        return new
        {
            ok = true,
            window = new { win.Hwnd, win.HwndHex, win.Process, win.Title },
            count = lines.Count,
            lines
        };
    }

    private static object HandleCapture(ArgBag o)
    {
        string outPath = o.Get("out") ?? Path.Combine(Path.GetTempPath(), $"win-cua-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
        int? maxWidth = o.Flag("raw") ? null : (o.Int("max-width") ?? 1600);
        bool annotate = o.Flag("annotate");

        if (o.Flag("screen") || o.Flag("desktop"))
        {
            var cap = CaptureEngine.CaptureVirtualDesktop(outPath, o.Flag("raw") ? null : (o.Int("max-width") ?? 2400));
            return new { ok = true, capture = cap };
        }
        if (o.Int("monitor") is int monIdx)
        {
            var cap = CaptureEngine.CaptureMonitor(monIdx, outPath, o.Flag("raw") ? null : (o.Int("max-width") ?? 1920));
            return new { ok = true, capture = cap };
        }
        if (o.Get("region") is string regStr)
        {
            var parts = regStr.Split(',').Select(s => int.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
            if (parts.Length != 4) throw new ArgumentException("--region must be x,y,w,h");
            var cap = CaptureEngine.CaptureRegion(new RectDto(parts[0], parts[1], parts[2], parts[3]), outPath, maxWidth, "Region");
            return new { ok = true, capture = cap };
        }

        var win = ResolveWin(o, activeFallback: true);
        var result = CaptureEngine.CaptureWindow(win, outPath, maxWidth, fallbackScreen: o.Flag("fallback-screen"));

        List<ElementDto>? elements = null;
        if (annotate)
        {
            elements = UiaEngine.InspectWindow(
                win,
                interactiveOnly: !o.Flag("all"),
                includeOffscreen: false,
                maxDepth: o.Int("depth") ?? 24,
                maxElements: o.Int("max") ?? 180,
                nameFilter: o.Get("name"),
                controlFilter: o.Get("control"),
                automationIdFilter: o.Get("automation-id"),
                saveState: true);
            CaptureEngine.AnnotateImage(result.Path, result.SourceBounds, result.Scale, elements);
        }
        if (o.Flag("grid"))
        {
            CaptureEngine.DrawCoordinateGrid(result.Path, result.SourceBounds, result.Scale, o.Int("grid-step") ?? 100);
        }

        return new
        {
            ok = true,
            window = new { win.Hwnd, win.HwndHex, win.Process, win.Title, win.State, win.Bounds },
            capture = result,
            annotatedCount = elements?.Count,
            elements
        };
    }

    private static object HandleAct(ArgBag o)
    {
        int? id = o.Int("id");
        WindowDto? win = HasWinSelector(o) || o.Flag("active") ? ResolveWin(o, activeFallback: o.Flag("active")) : null;
        string action = o.Get("action") ?? o.Positional(0) ?? "invoke";

        var (el, dto, resolvedWin) = UiaEngine.ResolveElement(
            id, win, o.Get("name"), o.Get("automation-id"), o.Get("control"),
            index: o.Int("index") ?? 0,
            maxDepth: o.Int("depth") ?? 16);

        return UiaEngine.ExecuteAction(
            el, dto, resolvedWin, action,
            text: o.Get("text"),
            rangeValue: o.Double("value"),
            restoreFocus: o.Flag("restore-focus"),
            restoreCursor: o.Flag("restore-cursor"));
    }

    private static object HandleClick(ArgBag o)
    {
        var (x, y, win) = ResolvePoint(o);
        string button = o.Get("button") ?? "left";
        int clicks = o.Flag("double") ? 2 : (o.Int("clicks") ?? 1);
        bool activate = o.Flag("activate") || win != null;

        return InputEngine.WithSavedState(o.Flag("restore-focus"), o.Flag("restore-cursor"), () =>
        {
            if (activate && win != null)
            {
                Native.ForceForeground(new IntPtr(win.Hwnd));
                Thread.Sleep(35);
            }
            InputEngine.Click(x, y, button, clicks, o.Int("hold-ms") ?? 15);
            return new { ok = true, action = "click", x, y, button, clicks };
        });
    }

    private static object HandleMove(ArgBag o)
    {
        var (x, y, _) = ResolvePoint(o);
        InputEngine.MoveTo(x, y);
        return new { ok = true, action = "move", x, y };
    }

    private static object HandleDrag(ArgBag o)
    {
        WindowDto? win = HasWinSelector(o) ? ResolveWin(o, activeFallback: false) : null;
        int x1 = o.Int("x1") ?? throw new ArgumentException("--x1 required");
        int y1 = o.Int("y1") ?? throw new ArgumentException("--y1 required");
        int x2 = o.Int("x2") ?? throw new ArgumentException("--x2 required");
        int y2 = o.Int("y2") ?? throw new ArgumentException("--y2 required");
        if (win != null)
        {
            x1 += win.Bounds.X; y1 += win.Bounds.Y;
            x2 += win.Bounds.X; y2 += win.Bounds.Y;
        }

        return InputEngine.WithSavedState(o.Flag("restore-focus"), o.Flag("restore-cursor"), () =>
        {
            if (win != null)
            {
                Native.ForceForeground(new IntPtr(win.Hwnd));
                Thread.Sleep(35);
            }
            InputEngine.Drag(x1, y1, x2, y2, o.Get("button") ?? "left", o.Int("steps") ?? 16, o.Int("duration-ms") ?? 180);
            return new { ok = true, action = "drag", x1, y1, x2, y2 };
        });
    }

    private static object HandleScroll(ArgBag o)
    {
        int? x = o.Int("x"), y = o.Int("y");
        WindowDto? win = HasWinSelector(o) ? ResolveWin(o, activeFallback: false) : null;
        if (win != null && x.HasValue && y.HasValue)
        {
            x += win.Bounds.X;
            y += win.Bounds.Y;
        }
        int dy = o.Int("dy") ?? o.Int("delta") ?? -360;
        int dx = o.Int("dx") ?? 0;

        return InputEngine.WithSavedState(o.Flag("restore-focus"), o.Flag("restore-cursor"), () =>
        {
            if (win != null && o.Flag("activate"))
            {
                Native.ForceForeground(new IntPtr(win.Hwnd));
                Thread.Sleep(30);
            }
            InputEngine.Scroll(x, y, dy, dx);
            return new { ok = true, action = "scroll", x, y, dx, dy };
        });
    }

    private static object HandleType(ArgBag o)
    {
        string text = o.Get("text") ?? o.Positional(0) ?? throw new ArgumentException("--text required");
        WindowDto? win = HasWinSelector(o) ? ResolveWin(o, activeFallback: false) : null;

        return InputEngine.WithSavedState(o.Flag("restore-focus"), o.Flag("restore-cursor"), () =>
        {
            if (win != null)
            {
                Native.ForceForeground(new IntPtr(win.Hwnd));
                Thread.Sleep(35);
            }
            if (o.Flag("paste"))
            {
                InputEngine.SetClipboardText(text);
                Thread.Sleep(15);
                InputEngine.SendChord("Ctrl+V");
            }
            else
            {
                InputEngine.TypeText(text, o.Int("delay-ms") ?? 0);
            }
            if (o.Flag("enter"))
            {
                Thread.Sleep(15);
                InputEngine.SendChord("Enter");
            }
            return new { ok = true, action = "type", length = text.Length, pasted = o.Flag("paste") };
        });
    }

    private static object HandleKey(ArgBag o)
    {
        string chord = o.Get("chord") ?? o.Get("key") ?? o.Positional(0) ?? throw new ArgumentException("Key/chord required (e.g. Ctrl+L, Enter, Win+D).");
        WindowDto? win = HasWinSelector(o) ? ResolveWin(o, activeFallback: false) : null;
        int repeat = Math.Max(1, o.Int("repeat") ?? 1);

        return InputEngine.WithSavedState(o.Flag("restore-focus"), o.Flag("restore-cursor"), () =>
        {
            if (win != null)
            {
                Native.ForceForeground(new IntPtr(win.Hwnd));
                Thread.Sleep(35);
            }
            for (int i = 0; i < repeat; i++)
            {
                InputEngine.SendChord(chord);
                if (i + 1 < repeat) Thread.Sleep(o.Int("delay-ms") ?? 40);
            }
            return new { ok = true, action = "key", chord, repeat };
        });
    }

    private static object HandleWait(ArgBag o)
    {
        int timeoutMs = o.Int("timeout-ms") ?? 10000;
        int pollMs = o.Int("poll-ms") ?? 150;
        bool gone = o.Flag("gone");
        string? elName = o.Get("name");
        string? elAuto = o.Get("automation-id");
        string? elCtrl = o.Get("control");
        bool waitForEl = !string.IsNullOrEmpty(elName) || !string.IsNullOrEmpty(elAuto) || !string.IsNullOrEmpty(elCtrl);

        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds <= timeoutMs)
        {
            try
            {
                var win = ResolveWin(o, activeFallback: false);
                if (!waitForEl)
                {
                    if (!gone) return new { ok = true, elapsedMs = sw.ElapsedMilliseconds, window = win };
                }
                else
                {
                    var els = UiaEngine.InspectWindow(win, interactiveOnly: false, includeOffscreen: true, maxDepth: 14, maxElements: 20,
                        nameFilter: elName, controlFilter: elCtrl, automationIdFilter: elAuto, saveState: false);
                    if (!gone && els.Count > 0)
                        return new { ok = true, elapsedMs = sw.ElapsedMilliseconds, window = win, element = els[0] };
                    if (gone && els.Count == 0)
                        return new { ok = true, elapsedMs = sw.ElapsedMilliseconds, gone = true };
                }
            }
            catch
            {
                if (gone && !waitForEl)
                    return new { ok = true, elapsedMs = sw.ElapsedMilliseconds, gone = true };
            }
            Thread.Sleep(pollMs);
        }

        throw new TimeoutException($"Timed out after {timeoutMs}ms waiting for condition.");
    }

    private static object HandleClipboard(ArgBag o)
    {
        string op = (o.Get("op") ?? o.Positional(0) ?? "get").ToLowerInvariant();
        if (op == "get")
            return new { ok = true, text = InputEngine.GetClipboardText() };
        if (op == "set")
        {
            string text = o.Get("text") ?? o.Positional(1) ?? "";
            InputEngine.SetClipboardText(text);
            return new { ok = true, length = text.Length };
        }
        throw new ArgumentException("clipboard op must be get or set.");
    }

    private static object HandleBatch(ArgBag o)
    {
        string json;
        if (o.Flag("stdin"))
            json = Console.In.ReadToEnd();
        else if (o.Get("file") is string path)
            json = File.ReadAllText(path);
        else if (o.Get("json") is string inline)
            json = inline;
        else
            throw new ArgumentException("batch requires --file <path>, --json <json>, or --stdin.");

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        JsonElement stepsEl = root.ValueKind == JsonValueKind.Array
            ? root
            : root.GetProperty("steps");

        bool restoreFocus = o.Flag("restore-focus") || (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("restoreFocus", out var rf) && rf.GetBoolean());
        bool restoreCursor = o.Flag("restore-cursor") || (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("restoreCursor", out var rc) && rc.GetBoolean());

        WindowDto? defaultWin = HasWinSelector(o) ? ResolveWin(o, activeFallback: false) : null;
        if (defaultWin == null && root.ValueKind == JsonValueKind.Object)
            defaultWin = TryResolveFromJson(root);

        var sw = Stopwatch.StartNew();
        var results = new List<object>();

        InputEngine.WithSavedState(restoreFocus, restoreCursor, () =>
        {
            int idx = 0;
            foreach (var step in stepsEl.EnumerateArray())
            {
                string op = step.GetProperty("op").GetString()!.ToLowerInvariant();
                var win = TryResolveFromJson(step) ?? defaultWin;

                object stepResult = op switch
                {
                    "focus" => ExecuteBatchFocus(win ?? throw new ArgumentException($"Step {idx} focus requires target window.")),
                    "sleep" => ExecuteBatchSleep(step.TryGetProperty("ms", out var ms) ? ms.GetInt32() : 50),
                    "move" => ExecuteBatchMove(step, win),
                    "click" or "double-click" or "right-click" or "middle-click" => ExecuteBatchClick(op, step, win),
                    "drag" => ExecuteBatchDrag(step, win),
                    "scroll" => ExecuteBatchScroll(step, win),
                    "type" => ExecuteBatchType(step),
                    "paste" => ExecuteBatchPaste(step),
                    "key" => ExecuteBatchKey(step),
                    "clipboard-set" => ExecuteBatchClipboardSet(step),
                    "uia-invoke" or "uia-toggle" or "uia-set-value" or "uia-select" or "uia-expand" or "uia-collapse" or "uia-focus" => ExecuteBatchUia(op[4..], step, win),
                    _ => throw new ArgumentException($"Unknown batch op '{op}' at step {idx}.")
                };

                results.Add(new { step = idx, op, result = stepResult });
                idx++;
            }
            return true;
        });

        return new
        {
            ok = true,
            elapsedMs = sw.ElapsedMilliseconds,
            restoreFocus,
            restoreCursor,
            stepsExecuted = results.Count,
            results
        };
    }

    private static object ExecuteBatchFocus(WindowDto win)
    {
        bool ok = Native.ForceForeground(new IntPtr(win.Hwnd));
        Thread.Sleep(30);
        return new { ok, hwnd = win.Hwnd, title = win.Title };
    }

    private static object ExecuteBatchSleep(int ms) { Thread.Sleep(ms); return new { sleptMs = ms }; }

    private static (int x, int y) GetBatchPoint(JsonElement step, WindowDto? win)
    {
        int x = step.GetProperty("x").GetInt32();
        int y = step.GetProperty("y").GetInt32();
        bool relative = step.TryGetProperty("relative", out var rel) ? rel.GetBoolean() : (win != null);
        if (relative && win != null) { x += win.Bounds.X; y += win.Bounds.Y; }
        return (x, y);
    }

    private static object ExecuteBatchMove(JsonElement step, WindowDto? win)
    {
        var (x, y) = GetBatchPoint(step, win);
        InputEngine.MoveTo(x, y);
        return new { x, y };
    }

    private static object ExecuteBatchClick(string op, JsonElement step, WindowDto? win)
    {
        var (x, y) = GetBatchPoint(step, win);
        string btn = op == "right-click" ? "right" : op == "middle-click" ? "middle" : (step.TryGetProperty("button", out var b) ? b.GetString() ?? "left" : "left");
        int clicks = op == "double-click" ? 2 : (step.TryGetProperty("clicks", out var c) ? c.GetInt32() : 1);
        InputEngine.Click(x, y, btn, clicks);
        return new { x, y, btn, clicks };
    }

    private static object ExecuteBatchDrag(JsonElement step, WindowDto? win)
    {
        int x1 = step.GetProperty("x1").GetInt32(), y1 = step.GetProperty("y1").GetInt32();
        int x2 = step.GetProperty("x2").GetInt32(), y2 = step.GetProperty("y2").GetInt32();
        bool relative = step.TryGetProperty("relative", out var rel) ? rel.GetBoolean() : (win != null);
        if (relative && win != null) { x1 += win.Bounds.X; y1 += win.Bounds.Y; x2 += win.Bounds.X; y2 += win.Bounds.Y; }
        InputEngine.Drag(x1, y1, x2, y2);
        return new { x1, y1, x2, y2 };
    }

    private static object ExecuteBatchScroll(JsonElement step, WindowDto? win)
    {
        int? x = step.TryGetProperty("x", out var xe) ? xe.GetInt32() : null;
        int? y = step.TryGetProperty("y", out var ye) ? ye.GetInt32() : null;
        bool relative = step.TryGetProperty("relative", out var rel) ? rel.GetBoolean() : (win != null);
        if (relative && win != null && x.HasValue && y.HasValue) { x += win.Bounds.X; y += win.Bounds.Y; }
        int dy = step.TryGetProperty("dy", out var dye) ? dye.GetInt32() : -360;
        int dx = step.TryGetProperty("dx", out var dxe) ? dxe.GetInt32() : 0;
        InputEngine.Scroll(x, y, dy, dx);
        return new { x, y, dx, dy };
    }

    private static object ExecuteBatchType(JsonElement step)
    {
        string text = step.GetProperty("text").GetString() ?? "";
        int delay = step.TryGetProperty("delayMs", out var d) ? d.GetInt32() : 0;
        InputEngine.TypeText(text, delay);
        return new { length = text.Length };
    }

    private static object ExecuteBatchPaste(JsonElement step)
    {
        string text = step.GetProperty("text").GetString() ?? "";
        InputEngine.SetClipboardText(text);
        Thread.Sleep(15);
        InputEngine.SendChord("Ctrl+V");
        return new { pastedLength = text.Length };
    }

    private static object ExecuteBatchKey(JsonElement step)
    {
        string chord = step.GetProperty("chord").GetString()!;
        InputEngine.SendChord(chord);
        return new { chord };
    }

    private static object ExecuteBatchClipboardSet(JsonElement step)
    {
        string text = step.GetProperty("text").GetString() ?? "";
        InputEngine.SetClipboardText(text);
        return new { length = text.Length };
    }

    private static object ExecuteBatchUia(string action, JsonElement step, WindowDto? win)
    {
        int? id = step.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : null;
        string? name = step.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
        string? autoId = step.TryGetProperty("automationId", out var aEl) ? aEl.GetString() : null;
        string? ctrl = step.TryGetProperty("control", out var cEl) ? cEl.GetString() : null;
        string? text = step.TryGetProperty("text", out var tEl) ? tEl.GetString() : null;
        var (el, dto, resolvedWin) = UiaEngine.ResolveElement(id, win, name, autoId, ctrl);
        return UiaEngine.ExecuteAction(el, dto, resolvedWin, action, text: text);
    }

    private static WindowDto? TryResolveFromJson(JsonElement obj)
    {
        long? hwnd = obj.TryGetProperty("hwnd", out var h) ? h.GetInt64() : null;
        string? title = obj.TryGetProperty("title", out var t) ? t.GetString() : null;
        string? proc = obj.TryGetProperty("process", out var p) ? p.GetString() : null;
        int? pid = obj.TryGetProperty("pid", out var pi) ? pi.GetInt32() : null;
        if (hwnd == null && title == null && proc == null && pid == null) return null;
        return DesktopQuery.ResolveWindow(hwnd, title, proc, pid);
    }

    private static bool HasWinSelector(ArgBag o)
        => o.Has("hwnd") || o.Has("title") || o.Has("process") || o.Has("pid");

    private static WindowDto ResolveWin(ArgBag o, bool activeFallback)
    {
        long? hwnd = null;
        if (o.Get("hwnd") is string hs)
        {
            hwnd = hs.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? Convert.ToInt64(hs[2..], 16)
                : long.Parse(hs, CultureInfo.InvariantCulture);
        }
        return DesktopQuery.ResolveWindow(hwnd, o.Get("title"), o.Get("process"), o.Int("pid"), activeFallback);
    }

    private static (int x, int y, WindowDto? win) ResolvePoint(ArgBag o)
    {
        int x = o.Int("x") ?? throw new ArgumentException("--x required");
        int y = o.Int("y") ?? throw new ArgumentException("--y required");
        WindowDto? win = HasWinSelector(o) ? ResolveWin(o, activeFallback: false) : null;
        if (win != null && !o.Flag("screen"))
        {
            x += win.Bounds.X;
            y += win.Bounds.Y;
        }
        return (x, y, win);
    }

    private sealed class ArgBag
    {
        private readonly Dictionary<string, string?> _named = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _pos = [];

        public void AddNamed(string k, string? v) => _named[k] = v;
        public void AddPos(string v) => _pos.Add(v);
        public bool Has(string k) => _named.ContainsKey(k);
        public bool Flag(string k) => _named.TryGetValue(k, out var v) && (v == null || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1");
        public string? Get(string k) => _named.TryGetValue(k, out var v) ? v : null;
        public string? Positional(int i) => i < _pos.Count ? _pos[i] : null;
        public int? Int(string k) => Get(k) is string s ? int.Parse(s, CultureInfo.InvariantCulture) : null;
        public double? Double(string k) => Get(k) is string s ? double.Parse(s, CultureInfo.InvariantCulture) : null;
    }

    private static ArgBag ParseArgs(string[] args)
    {
        var bag = new ArgBag();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a.StartsWith("--"))
            {
                string key = a[2..];
                int eq = key.IndexOf('=');
                if (eq >= 0)
                {
                    bag.AddNamed(key[..eq], key[(eq + 1)..]);
                }
                else if (i + 1 < args.Length && !args[i + 1].StartsWith("--"))
                {
                    // Allow negative numbers like --dy -360
                    bag.AddNamed(key, args[++i]);
                }
                else
                {
                    bag.AddNamed(key, null);
                }
            }
            else
            {
                bag.AddPos(a);
            }
        }
        return bag;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
win-cua — Native Windows Computer Use & UI Automation CLI (Per-Monitor DPI v2)

Commands:
  monitors                                    List all displays, bounds, and DPI scales
  windows [--all]                             List open windows (HWND, PID, process, title, bounds, state)
  window <op> [--hwnd|--title|--process]      info|focus|restore|minimize|maximize|close|topmost|untopmost|move|resize
  launch <target> [--args ...] [--wait-ms N]  Launch executable/URI and wait for its window
  inspect [--hwnd|--title|--process|--active] Fast UIA subtree query -> JSON + caches element IDs (--all, --depth, --max, --name, --control, --automation-id)
  read-text [--hwnd|--title|--process]        Extract all visible UIA text from a window (even occluded)
  capture [target] [--out file.png]           Occluded-safe PrintWindow capture (--annotate Set-of-Mark, --grid pixel grid, --monitor N, --screen, --region x,y,w,h, --raw)
  act <action> [--id N | --name ... --title]  Background UIA: invoke|toggle|set-value|select|expand|collapse|scroll-into-view|range-set|focus
                                              Foreground Input: click|double-click|right-click|middle-click|hover (--restore-focus --restore-cursor)
  click --x X --y Y [--title ...]             SendInput click (--button left|right|middle, --double, --restore-focus, --restore-cursor)
  move  --x X --y Y [--title ...]             Move pointer across virtual desktop
  drag  --x1 X --y1 Y --x2 X --y2 Y           Smooth drag (--steps, --duration-ms, --restore-focus, --restore-cursor)
  scroll [--x X --y Y] --dy -360 [--dx 0]     Mouse wheel scroll
  type  --text "..." [--paste] [--enter]      Unicode typing or instant clipboard paste
  key   <chord> [--repeat N]                  Send key chord (e.g. Ctrl+L, Win+D, Alt+F4, Enter, F5)
  wait  [--title|--process] [--name ...]      Wait for window or UIA element (--gone, --timeout-ms)
  clipboard get | set --text "..."            Read/write Windows clipboard
  batch --file plan.json | --stdin            Atomic sub-second multi-step sequence (--restore-focus --restore-cursor)
""");
    }
}
