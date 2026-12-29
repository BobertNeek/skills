using System.Runtime.InteropServices;

namespace WinCua;

internal static class InputEngine
{
    private static readonly Dictionary<string, ushort> KeyMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BACKSPACE"] = 0x08, ["BS"] = 0x08, ["BACK"] = 0x08,
        ["TAB"] = 0x09,
        ["ENTER"] = 0x0D, ["RETURN"] = 0x0D,
        ["SHIFT"] = 0x10, ["LSHIFT"] = 0xA0, ["RSHIFT"] = 0xA1,
        ["CTRL"] = 0x11, ["CONTROL"] = 0x11, ["LCTRL"] = 0xA2, ["RCTRL"] = 0xA3,
        ["ALT"] = 0x12, ["MENU"] = 0x12, ["LALT"] = 0xA4, ["RALT"] = 0xA5,
        ["PAUSE"] = 0x13, ["CAPSLOCK"] = 0x14,
        ["ESC"] = 0x1B, ["ESCAPE"] = 0x1B,
        ["SPACE"] = 0x20, ["SPACEBAR"] = 0x20,
        ["PAGEUP"] = 0x21, ["PGUP"] = 0x21,
        ["PAGEDOWN"] = 0x22, ["PGDN"] = 0x22,
        ["END"] = 0x23, ["HOME"] = 0x24,
        ["LEFT"] = 0x25, ["UP"] = 0x26, ["RIGHT"] = 0x27, ["DOWN"] = 0x28,
        ["PRINTSCREEN"] = 0x2C, ["PRTSC"] = 0x2C,
        ["INSERT"] = 0x2D, ["INS"] = 0x2D,
        ["DELETE"] = 0x2E, ["DEL"] = 0x2E,
        ["WIN"] = 0x5B, ["LWIN"] = 0x5B, ["META"] = 0x5B, ["SUPER"] = 0x5B, ["WINDOWS"] = 0x5B,
        ["RWIN"] = 0x5C, ["APPS"] = 0x5D,
        ["NUM0"] = 0x60, ["NUM1"] = 0x61, ["NUM2"] = 0x62, ["NUM3"] = 0x63, ["NUM4"] = 0x64,
        ["NUM5"] = 0x65, ["NUM6"] = 0x66, ["NUM7"] = 0x67, ["NUM8"] = 0x68, ["NUM9"] = 0x69,
        ["MULTIPLY"] = 0x6A, ["ADD"] = 0x6B, ["SUBTRACT"] = 0x6D, ["DECIMAL"] = 0x6E, ["DIVIDE"] = 0x6F,
        ["F1"] = 0x70, ["F2"] = 0x71, ["F3"] = 0x72, ["F4"] = 0x73, ["F5"] = 0x74, ["F6"] = 0x75,
        ["F7"] = 0x76, ["F8"] = 0x77, ["F9"] = 0x78, ["F10"] = 0x79, ["F11"] = 0x7A, ["F12"] = 0x7B,
        ["F13"] = 0x7C, ["F14"] = 0x7D, ["F15"] = 0x7E, ["F16"] = 0x7F, ["F17"] = 0x80, ["F18"] = 0x81,
        ["F19"] = 0x82, ["F20"] = 0x83, ["F21"] = 0x84, ["F22"] = 0x85, ["F23"] = 0x86, ["F24"] = 0x87,
        ["NUMLOCK"] = 0x90, ["SCROLLLOCK"] = 0x91,
        ["VOLUME_MUTE"] = 0xAD, ["VOLUME_DOWN"] = 0xAE, ["VOLUME_UP"] = 0xAF,
        ["MEDIA_NEXT"] = 0xB0, ["MEDIA_PREV"] = 0xB1, ["MEDIA_STOP"] = 0xB2, ["MEDIA_PLAY_PAUSE"] = 0xB3,
        [";"] = 0xBA, ["SEMICOLON"] = 0xBA,
        ["="] = 0xBB, ["PLUS"] = 0xBB, ["EQUAL"] = 0xBB,
        [","] = 0xBC, ["COMMA"] = 0xBC,
        ["-"] = 0xBD, ["MINUS"] = 0xBD,
        ["."] = 0xBE, ["PERIOD"] = 0xBE,
        ["/"] = 0xBF, ["SLASH"] = 0xBF,
        ["`"] = 0xC0, ["GRAVE"] = 0xC0,
        ["["] = 0xDB, ["LBRACKET"] = 0xDB,
        ["\\"] = 0xDC, ["BACKSLASH"] = 0xDC,
        ["]"] = 0xDD, ["RBRACKET"] = 0xDD,
        ["'"] = 0xDE, ["QUOTE"] = 0xDE,
    };

    private static readonly HashSet<ushort> ExtendedKeys =
    [
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5C, 0x5D, 0xA3, 0xA5, 0x6F
    ];

    public static T WithSavedState<T>(bool restoreFocus, bool restoreCursor, Func<T> action)
    {
        IntPtr prevFg = restoreFocus ? Native.GetForegroundWindow() : IntPtr.Zero;
        Native.POINT prevCur = default;
        if (restoreCursor) Native.GetCursorPos(out prevCur);

        try
        {
            return action();
        }
        finally
        {
            if (restoreCursor) Native.SetCursorPos(prevCur.X, prevCur.Y);
            if (restoreFocus && prevFg != IntPtr.Zero && Native.IsWindow(prevFg))
                Native.ForceForeground(prevFg);
        }
    }

    private static (int nx, int ny) ToVirtualDesktopCoords(int x, int y)
    {
        int vx = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN);
        int vy = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
        int vw = Math.Max(1, Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN) - 1);
        int vh = Math.Max(1, Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN) - 1);
        int nx = (int)Math.Round((x - vx) * 65535.0 / vw);
        int ny = (int)Math.Round((y - vy) * 65535.0 / vh);
        return (nx, ny);
    }

    public static void MoveTo(int x, int y)
    {
        var (nx, ny) = ToVirtualDesktopCoords(x, y);
        var inp = new Native.INPUT[]
        {
            new()
            {
                type = Native.INPUT_MOUSE,
                u = new Native.InputUnion
                {
                    mi = new Native.MOUSEINPUT
                    {
                        dx = nx,
                        dy = ny,
                        dwFlags = Native.MOUSEEVENTF_MOVE | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK
                    }
                }
            }
        };
        Native.SendInput(1, inp, Marshal.SizeOf<Native.INPUT>());
        // Ensure exact pixel placement even with Windows pointer acceleration quirks
        Native.SetCursorPos(x, y);
    }

    public static void Click(int x, int y, string button = "left", int clicks = 1, int holdMs = 15)
    {
        MoveTo(x, y);
        Thread.Sleep(10);
        (uint down, uint up) = button.ToLowerInvariant() switch
        {
            "right" or "r" => (Native.MOUSEEVENTF_RIGHTDOWN, Native.MOUSEEVENTF_RIGHTUP),
            "middle" or "m" => (Native.MOUSEEVENTF_MIDDLEDOWN, Native.MOUSEEVENTF_MIDDLEUP),
            _ => (Native.MOUSEEVENTF_LEFTDOWN, Native.MOUSEEVENTF_LEFTUP)
        };

        var (nx, ny) = ToVirtualDesktopCoords(x, y);
        for (int i = 0; i < Math.Max(1, clicks); i++)
        {
            var d = new Native.INPUT[]
            {
                new() { type = Native.INPUT_MOUSE, u = new Native.InputUnion { mi = new Native.MOUSEINPUT { dx = nx, dy = ny, dwFlags = down | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK } } }
            };
            var u = new Native.INPUT[]
            {
                new() { type = Native.INPUT_MOUSE, u = new Native.InputUnion { mi = new Native.MOUSEINPUT { dx = nx, dy = ny, dwFlags = up | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK } } }
            };
            Native.SendInput(1, d, Marshal.SizeOf<Native.INPUT>());
            if (holdMs > 0) Thread.Sleep(holdMs);
            Native.SendInput(1, u, Marshal.SizeOf<Native.INPUT>());
            if (i + 1 < clicks) Thread.Sleep(45);
        }
    }

    public static void Drag(int x1, int y1, int x2, int y2, string button = "left", int steps = 16, int durationMs = 180)
    {
        (uint down, uint up) = button.ToLowerInvariant() switch
        {
            "right" or "r" => (Native.MOUSEEVENTF_RIGHTDOWN, Native.MOUSEEVENTF_RIGHTUP),
            "middle" or "m" => (Native.MOUSEEVENTF_MIDDLEDOWN, Native.MOUSEEVENTF_MIDDLEUP),
            _ => (Native.MOUSEEVENTF_LEFTDOWN, Native.MOUSEEVENTF_LEFTUP)
        };

        MoveTo(x1, y1);
        Thread.Sleep(20);
        var (nx1, ny1) = ToVirtualDesktopCoords(x1, y1);
        Native.SendInput(1, [new Native.INPUT { type = Native.INPUT_MOUSE, u = new Native.InputUnion { mi = new Native.MOUSEINPUT { dx = nx1, dy = ny1, dwFlags = down | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK } } }], Marshal.SizeOf<Native.INPUT>());

        int stepDelay = Math.Max(1, durationMs / Math.Max(1, steps));
        for (int i = 1; i <= Math.Max(1, steps); i++)
        {
            double t = (double)i / steps;
            int cx = (int)Math.Round(x1 + (x2 - x1) * t);
            int cy = (int)Math.Round(y1 + (y2 - y1) * t);
            MoveTo(cx, cy);
            Thread.Sleep(stepDelay);
        }

        var (nx2, ny2) = ToVirtualDesktopCoords(x2, y2);
        Native.SendInput(1, [new Native.INPUT { type = Native.INPUT_MOUSE, u = new Native.InputUnion { mi = new Native.MOUSEINPUT { dx = nx2, dy = ny2, dwFlags = up | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK } } }], Marshal.SizeOf<Native.INPUT>());
    }

    public static void Scroll(int? x, int? y, int deltaY, int deltaX = 0)
    {
        if (x.HasValue && y.HasValue)
        {
            MoveTo(x.Value, y.Value);
            Thread.Sleep(15);
        }

        var list = new List<Native.INPUT>();
        if (deltaY != 0)
        {
            list.Add(new Native.INPUT
            {
                type = Native.INPUT_MOUSE,
                u = new Native.InputUnion
                {
                    mi = new Native.MOUSEINPUT
                    {
                        mouseData = unchecked((uint)deltaY),
                        dwFlags = Native.MOUSEEVENTF_WHEEL
                    }
                }
            });
        }
        if (deltaX != 0)
        {
            list.Add(new Native.INPUT
            {
                type = Native.INPUT_MOUSE,
                u = new Native.InputUnion
                {
                    mi = new Native.MOUSEINPUT
                    {
                        mouseData = unchecked((uint)deltaX),
                        dwFlags = Native.MOUSEEVENTF_HWHEEL
                    }
                }
            });
        }
        if (list.Count > 0)
            Native.SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<Native.INPUT>());
    }

    public static void TypeText(string text, int delayMs = 0)
    {
        if (string.IsNullOrEmpty(text)) return;

        if (delayMs <= 0)
        {
            var inputs = new List<Native.INPUT>(text.Length * 2);
            foreach (char ch in text)
            {
                if (ch == '\r') continue;
                if (ch == '\n')
                {
                    inputs.Add(MakeVk(0x0D, false));
                    inputs.Add(MakeVk(0x0D, true));
                }
                else
                {
                    inputs.Add(MakeUnicode(ch, false));
                    inputs.Add(MakeUnicode(ch, true));
                }
            }
            if (inputs.Count > 0)
                Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Native.INPUT>());
        }
        else
        {
            foreach (char ch in text)
            {
                if (ch == '\r') continue;
                var pair = ch == '\n'
                    ? new[] { MakeVk(0x0D, false), MakeVk(0x0D, true) }
                    : new[] { MakeUnicode(ch, false), MakeUnicode(ch, true) };
                Native.SendInput(2, pair, Marshal.SizeOf<Native.INPUT>());
                Thread.Sleep(delayMs);
            }
        }
    }

    public static void SendChord(string chord)
    {
        var parts = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) throw new ArgumentException("Empty key chord.");

        var vks = parts.Select(ParseKey).ToArray();
        var inputs = new List<Native.INPUT>(vks.Length * 2);
        foreach (var vk in vks) inputs.Add(MakeVk(vk, false));
        for (int i = vks.Length - 1; i >= 0; i--) inputs.Add(MakeVk(vks[i], true));
        Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Native.INPUT>());
    }

    private static ushort ParseKey(string token)
    {
        if (KeyMap.TryGetValue(token, out ushort vk)) return vk;
        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                return c;
        }
        if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && ushort.TryParse(token[2..], System.Globalization.NumberStyles.HexNumber, null, out ushort hexVk))
            return hexVk;
        throw new ArgumentException($"Unknown key token '{token}'.");
    }

    private static Native.INPUT MakeVk(ushort vk, bool keyUp)
    {
        uint flags = keyUp ? Native.KEYEVENTF_KEYUP : 0;
        if (ExtendedKeys.Contains(vk)) flags |= Native.KEYEVENTF_EXTENDEDKEY;
        return new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            u = new Native.InputUnion { ki = new Native.KEYBDINPUT { wVk = vk, dwFlags = flags } }
        };
    }

    private static Native.INPUT MakeUnicode(char ch, bool keyUp)
    {
        return new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            u = new Native.InputUnion
            {
                ki = new Native.KEYBDINPUT
                {
                    wVk = 0,
                    wScan = ch,
                    dwFlags = Native.KEYEVENTF_UNICODE | (keyUp ? Native.KEYEVENTF_KEYUP : 0)
                }
            }
        };
    }

    public static string GetClipboardText()
    {
        string result = string.Empty;
        Exception? err = null;
        var t = new Thread(() =>
        {
            try
            {
                if (System.Windows.Forms.Clipboard.ContainsText())
                    result = System.Windows.Forms.Clipboard.GetText();
            }
            catch (Exception ex) { err = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join(3000);
        if (err != null) throw err;
        return result;
    }

    public static void SetClipboardText(string text)
    {
        Exception? err = null;
        var t = new Thread(() =>
        {
            try { System.Windows.Forms.Clipboard.SetText(text); }
            catch (Exception ex) { err = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join(3000);
        if (err != null) throw err;
    }
}
