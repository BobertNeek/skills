using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using UiaCondition = System.Windows.Automation.Condition;

namespace WinCua;

internal static class UiaEngine
{
    public static string StatePath => Path.Combine(Path.GetTempPath(), "win-cua-state.json");

    private static readonly Dictionary<string, ControlType> InteractiveControlMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Button"] = ControlType.Button,
        ["CheckBox"] = ControlType.CheckBox,
        ["ComboBox"] = ControlType.ComboBox,
        ["Edit"] = ControlType.Edit,
        ["Hyperlink"] = ControlType.Hyperlink,
        ["ListItem"] = ControlType.ListItem,
        ["MenuItem"] = ControlType.MenuItem,
        ["RadioButton"] = ControlType.RadioButton,
        ["Slider"] = ControlType.Slider,
        ["Spinner"] = ControlType.Spinner,
        ["SplitButton"] = ControlType.SplitButton,
        ["TabItem"] = ControlType.TabItem,
        ["TreeItem"] = ControlType.TreeItem,
        ["DataItem"] = ControlType.DataItem,
        ["ScrollBar"] = ControlType.ScrollBar,
        ["Thumb"] = ControlType.Thumb,
        ["ToolBar"] = ControlType.ToolBar,
        ["Document"] = ControlType.Document,
    };

    private static CacheRequest BuildCacheRequest(TreeScope scope = TreeScope.Element)
    {
        var cr = new CacheRequest
        {
            TreeScope = scope,
            AutomationElementMode = AutomationElementMode.Full
        };
        cr.Add(AutomationElement.NameProperty);
        cr.Add(AutomationElement.AutomationIdProperty);
        cr.Add(AutomationElement.ControlTypeProperty);
        cr.Add(AutomationElement.ClassNameProperty);
        cr.Add(AutomationElement.BoundingRectangleProperty);
        cr.Add(AutomationElement.IsEnabledProperty);
        cr.Add(AutomationElement.IsOffscreenProperty);
        cr.Add(AutomationElement.IsKeyboardFocusableProperty);
        cr.Add(AutomationElement.RuntimeIdProperty);

        cr.Add(InvokePattern.Pattern);
        cr.Add(TogglePattern.Pattern);
        cr.Add(ValuePattern.Pattern);
        cr.Add(SelectionItemPattern.Pattern);
        cr.Add(ExpandCollapsePattern.Pattern);
        cr.Add(ScrollItemPattern.Pattern);
        cr.Add(RangeValuePattern.Pattern);

        cr.Add(TogglePattern.ToggleStateProperty);
        cr.Add(ValuePattern.ValueProperty);
        cr.Add(SelectionItemPattern.IsSelectedProperty);
        cr.Add(ExpandCollapsePattern.ExpandCollapseStateProperty);
        return cr;
    }

    public static List<ElementDto> InspectWindow(
        WindowDto win,
        bool interactiveOnly = true,
        bool includeOffscreen = false,
        int maxDepth = 24,
        int maxElements = 250,
        string? nameFilter = null,
        string? controlFilter = null,
        string? automationIdFilter = null,
        bool saveState = true)
    {
        var root = AutomationElement.FromHandle(new IntPtr(win.Hwnd));
        if (root == null)
            throw new InvalidOperationException($"UIA failed to attach to HWND 0x{win.Hwnd:X}.");

        List<ElementDto> results;
        if (interactiveOnly || !string.IsNullOrEmpty(nameFilter) || !string.IsNullOrEmpty(automationIdFilter) || !string.IsNullOrEmpty(controlFilter))
        {
            results = InspectViaFastSubtreeQuery(root, win.Bounds, interactiveOnly, includeOffscreen, maxElements, nameFilter, controlFilter, automationIdFilter);
        }
        else
        {
            results = InspectViaBfs(root, win.Bounds, includeOffscreen, maxDepth, maxElements);
        }

        if (saveState)
        {
            SaveSnapshot(new SnapshotState(win.Hwnd, win.Process, win.Title, win.Bounds, DateTimeOffset.UtcNow, results));
        }

        return results;
    }

    private static List<ElementDto> InspectViaFastSubtreeQuery(
        AutomationElement root,
        RectDto winBounds,
        bool interactiveOnly,
        bool includeOffscreen,
        int maxElements,
        string? nameFilter,
        string? controlFilter,
        string? automationIdFilter)
    {
        var conds = new List<UiaCondition>();
        if (!includeOffscreen)
            conds.Add(new PropertyCondition(AutomationElement.IsOffscreenProperty, false));

        if (!string.IsNullOrEmpty(controlFilter) && InteractiveControlMap.TryGetValue(controlFilter, out var exactCt))
        {
            conds.Add(new PropertyCondition(AutomationElement.ControlTypeProperty, exactCt));
        }
        else if (interactiveOnly)
        {
            var typeConds = InteractiveControlMap
                .Where(kv => kv.Key != "Document" && kv.Key != "ToolBar" && kv.Key != "ScrollBar")
                .Select(kv => (UiaCondition)new PropertyCondition(AutomationElement.ControlTypeProperty, kv.Value))
                .ToArray();
            conds.Add(new OrCondition(typeConds));
        }

        UiaCondition query = conds.Count switch
        {
            0 => UiaCondition.TrueCondition,
            1 => conds[0],
            _ => new AndCondition(conds.ToArray())
        };

        var results = new List<ElementDto>();
        var cr = BuildCacheRequest(TreeScope.Element);
        using (cr.Activate())
        {
            AutomationElementCollection found = root.FindAll(TreeScope.Subtree, query);
            int nextId = 1;
            var seen = new HashSet<string>();

            for (int i = 0; i < found.Count && results.Count < maxElements; i++)
            {
                var el = found[i];
                int[] runtimeId;
                try { runtimeId = el.GetRuntimeId() ?? []; }
                catch { continue; }
                string rtKey = string.Join(",", runtimeId);
                if (rtKey.Length > 0 && !seen.Add(rtKey)) continue;

                var dto = TryBuildDto(el, nextId, -1, winBounds, runtimeId);
                if (dto != null && MatchesFilter(dto, interactiveOnly, includeOffscreen, nameFilter, controlFilter, automationIdFilter))
                {
                    results.Add(dto);
                    nextId++;
                }
            }
        }
        return results;
    }

    private static List<ElementDto> InspectViaBfs(
        AutomationElement root,
        RectDto winBounds,
        bool includeOffscreen,
        int maxDepth,
        int maxElements)
    {
        var results = new List<ElementDto>();
        var queue = new Queue<(AutomationElement El, int Depth)>();
        var visited = new HashSet<string>();
        var cr = BuildCacheRequest(TreeScope.Element | TreeScope.Children);

        using (cr.Activate())
        {
            var cachedRoot = root.GetUpdatedCache(cr);
            queue.Enqueue((cachedRoot, 0));

            int nextId = 1;
            int examined = 0;
            int maxExamined = Math.Max(4000, maxElements * 25);

            while (queue.Count > 0 && results.Count < maxElements && examined < maxExamined)
            {
                var (el, depth) = queue.Dequeue();
                examined++;

                int[] runtimeId;
                try { runtimeId = el.GetRuntimeId() ?? []; }
                catch { continue; }

                string rtKey = string.Join(",", runtimeId);
                if (rtKey.Length > 0 && !visited.Add(rtKey))
                    continue;

                if (depth > 0)
                {
                    var dto = TryBuildDto(el, nextId, depth, winBounds, runtimeId);
                    if (dto != null && (includeOffscreen || !dto.Offscreen))
                    {
                        results.Add(dto);
                        nextId++;
                    }
                }

                if (depth >= maxDepth) continue;

                try
                {
                    AutomationElementCollection? children = null;
                    try { children = el.CachedChildren; } catch { }
                    if (children == null || children.Count == 0)
                    {
                        var updated = el.GetUpdatedCache(cr);
                        children = updated.CachedChildren;
                    }
                    if (children != null)
                    {
                        for (int i = 0; i < children.Count; i++)
                        {
                            try { queue.Enqueue((children[i], depth + 1)); }
                            catch { }
                        }
                    }
                }
                catch { }
            }
        }
        return results;
    }

    public static List<string> ReadWindowText(WindowDto win, int maxItems = 400)
    {
        var root = AutomationElement.FromHandle(new IntPtr(win.Hwnd))
            ?? throw new InvalidOperationException($"UIA failed to attach to HWND 0x{win.Hwnd:X}.");

        var cond = new AndCondition(
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
            new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem)
            ));

        var cr = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full };
        cr.Add(AutomationElement.NameProperty);
        cr.Add(ValuePattern.Pattern);
        cr.Add(ValuePattern.ValueProperty);

        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        using (cr.Activate())
        {
            var found = root.FindAll(TreeScope.Subtree, cond);
            for (int i = 0; i < found.Count && lines.Count < maxItems; i++)
            {
                try
                {
                    var el = found[i];
                    string name = (el.Cached.Name ?? "").Trim();
                    if (!string.IsNullOrEmpty(name) && seen.Add(name))
                        lines.Add(name);
                    if (el.TryGetCachedPattern(ValuePattern.Pattern, out var vo) && vo is ValuePattern vp)
                    {
                        string val = (vp.Cached.Value ?? "").Trim();
                        if (!string.IsNullOrEmpty(val) && seen.Add(val))
                            lines.Add(val);
                    }
                }
                catch { }
            }
        }
        return lines;
    }

    private static ElementDto? TryBuildDto(AutomationElement el, int id, int depth, RectDto winBounds, int[] runtimeId)
    {
        try
        {
            var c = el.Cached;
            string ct = c.ControlType?.ProgrammaticName?.Replace("ControlType.", "") ?? "Unknown";
            string name = (c.Name ?? string.Empty).Trim();
            string autoId = (c.AutomationId ?? string.Empty).Trim();
            string cls = (c.ClassName ?? string.Empty).Trim();
            bool enabled = c.IsEnabled;
            bool offscreen = c.IsOffscreen;

            Rect rect = c.BoundingRectangle;
            bool validRect = !rect.IsEmpty && !double.IsInfinity(rect.Left) && !double.IsNaN(rect.Left)
                             && rect.Width >= 0 && rect.Height >= 0;
            int sx = validRect ? (int)Math.Round(rect.Left) : 0;
            int sy = validRect ? (int)Math.Round(rect.Top) : 0;
            int sw = validRect ? (int)Math.Round(rect.Width) : 0;
            int sh = validRect ? (int)Math.Round(rect.Height) : 0;

            var patterns = new List<string>();
            string? value = null;
            string? toggleState = null;
            bool? isSelected = null;
            bool? isExpanded = null;

            if (el.TryGetCachedPattern(InvokePattern.Pattern, out _)) patterns.Add("Invoke");
            if (el.TryGetCachedPattern(TogglePattern.Pattern, out var tpObj) && tpObj is TogglePattern tp)
            {
                patterns.Add("Toggle");
                try { toggleState = tp.Cached.ToggleState.ToString(); } catch { }
            }
            if (el.TryGetCachedPattern(ValuePattern.Pattern, out var vpObj) && vpObj is ValuePattern vp)
            {
                patterns.Add("Value");
                try
                {
                    string v = vp.Cached.Value ?? "";
                    value = v.Length > 200 ? v[..200] + "..." : v;
                }
                catch { }
            }
            if (el.TryGetCachedPattern(SelectionItemPattern.Pattern, out var spObj) && spObj is SelectionItemPattern sp)
            {
                patterns.Add("Select");
                try { isSelected = sp.Cached.IsSelected; } catch { }
            }
            if (el.TryGetCachedPattern(ExpandCollapsePattern.Pattern, out var epObj) && epObj is ExpandCollapsePattern ep)
            {
                patterns.Add("ExpandCollapse");
                try { isExpanded = ep.Cached.ExpandCollapseState == ExpandCollapseState.Expanded; } catch { }
            }
            if (el.TryGetCachedPattern(ScrollItemPattern.Pattern, out _)) patterns.Add("ScrollItem");
            if (el.TryGetCachedPattern(RangeValuePattern.Pattern, out _)) patterns.Add("RangeValue");

            var scr = new RectDto(sx, sy, sw, sh);
            var rel = new RectDto(sx - winBounds.X, sy - winBounds.Y, sw, sh);

            return new ElementDto(
                id, ct, name, autoId, cls, value, toggleState, isSelected, isExpanded,
                enabled, offscreen, depth, patterns.ToArray(), runtimeId,
                scr, rel, scr.CenterX, scr.CenterY);
        }
        catch
        {
            return null;
        }
    }

    private static bool MatchesFilter(
        ElementDto d,
        bool interactiveOnly,
        bool includeOffscreen,
        string? nameFilter,
        string? controlFilter,
        string? automationIdFilter)
    {
        if (!includeOffscreen && d.Offscreen)
            return false;

        if (interactiveOnly)
        {
            bool hasActionPattern = d.Patterns.Any(p => p is "Invoke" or "Toggle" or "Value" or "Select" or "ExpandCollapse" or "RangeValue");
            bool isInteractiveType = InteractiveControlMap.ContainsKey(d.ControlType);
            if (!hasActionPattern && !isInteractiveType)
                return false;
            if (d.ScreenBounds.Width <= 1 || d.ScreenBounds.Height <= 1)
                return false;
            if (string.IsNullOrEmpty(d.Name) && string.IsNullOrEmpty(d.AutomationId) && !hasActionPattern)
                return false;
        }

        if (!string.IsNullOrEmpty(controlFilter))
        {
            if (!d.ControlType.Equals(controlFilter, StringComparison.OrdinalIgnoreCase) &&
                !d.ControlType.Contains(controlFilter, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        if (!string.IsNullOrEmpty(automationIdFilter))
        {
            if (!d.AutomationId.Contains(automationIdFilter, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        if (!string.IsNullOrEmpty(nameFilter))
        {
            bool sub = d.Name.Contains(nameFilter, StringComparison.OrdinalIgnoreCase);
            bool rx = false;
            if (!sub)
            {
                try { rx = Regex.IsMatch(d.Name, nameFilter, RegexOptions.IgnoreCase); } catch { }
            }
            if (!sub && !rx) return false;
        }

        return true;
    }

    public static void SaveSnapshot(SnapshotState state)
    {
        var json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = false });
        File.WriteAllText(StatePath, json);
    }

    public static SnapshotState? LoadSnapshot()
    {
        if (!File.Exists(StatePath)) return null;
        return JsonSerializer.Deserialize<SnapshotState>(File.ReadAllText(StatePath));
    }

    public static (AutomationElement Element, ElementDto Dto, WindowDto Window) ResolveElement(
        int? id,
        WindowDto? win,
        string? name,
        string? automationId,
        string? control,
        int index = 0,
        int maxDepth = 16)
    {
        if (id.HasValue)
        {
            var snap = LoadSnapshot() ?? throw new InvalidOperationException("No cached snapshot found. Run `inspect` or `capture --annotate` first.");
            var dto = snap.Elements.FirstOrDefault(e => e.Id == id.Value)
                ?? throw new InvalidOperationException($"Element id {id.Value} not found in last snapshot (valid 1..{snap.Elements.Count}).");
            var resolvedWin = win ?? DesktopQuery.ResolveWindow(snap.Hwnd, null, null, null);
            var root = AutomationElement.FromHandle(new IntPtr(resolvedWin.Hwnd))
                ?? throw new InvalidOperationException($"Window 0x{resolvedWin.Hwnd:X} is no longer available.");

            AutomationElement? live = FindByRuntimeId(root, dto.RuntimeId, maxDepth);
            if (live == null && !string.IsNullOrEmpty(dto.AutomationId))
            {
                live = root.FindFirst(TreeScope.Subtree, new PropertyCondition(AutomationElement.AutomationIdProperty, dto.AutomationId));
            }
            if (live == null && !string.IsNullOrEmpty(dto.Name))
            {
                live = root.FindFirst(TreeScope.Subtree, new PropertyCondition(AutomationElement.NameProperty, dto.Name));
            }
            if (live == null)
                throw new InvalidOperationException($"Element id {id.Value} ('{dto.Name}') is no longer live in UIA tree; re-run `inspect`.");
            return (live, dto, resolvedWin);
        }

        if (win == null)
            throw new InvalidOperationException("Specify a target window (--hwnd/--title/--process/--active) or cached --id.");

        var matches = InspectWindow(
            win,
            interactiveOnly: false,
            includeOffscreen: true,
            maxDepth: maxDepth,
            maxElements: 100,
            nameFilter: name,
            controlFilter: control,
            automationIdFilter: automationId,
            saveState: false);

        if (matches.Count == 0)
            throw new InvalidOperationException($"No UIA element matched (name={name}, automationId={automationId}, control={control}) in '{win.Title}'.");

        int pick = Math.Clamp(index, 0, matches.Count - 1);
        var chosen = matches[pick];
        var winRoot = AutomationElement.FromHandle(new IntPtr(win.Hwnd))
            ?? throw new InvalidOperationException($"Window 0x{win.Hwnd:X} is no longer available.");
        var liveEl = FindByRuntimeId(winRoot, chosen.RuntimeId, maxDepth)
            ?? throw new InvalidOperationException($"Matched element '{chosen.Name}' disappeared before acting.");
        return (liveEl, chosen, win);
    }

    private static AutomationElement? FindByRuntimeId(AutomationElement root, int[] targetRuntimeId, int maxDepth)
    {
        if (targetRuntimeId.Length == 0) return null;
        try
        {
            var found = root.FindFirst(TreeScope.Subtree, new PropertyCondition(AutomationElement.RuntimeIdProperty, targetRuntimeId));
            if (found != null) return found;
        }
        catch { }

        // Fallback bounded BFS
        var q = new Queue<(AutomationElement El, int Depth)>();
        q.Enqueue((root, 0));
        int visitedCount = 0;
        while (q.Count > 0 && visitedCount++ < 5000)
        {
            var (el, depth) = q.Dequeue();
            try
            {
                var rid = el.GetRuntimeId();
                if (rid != null && rid.SequenceEqual(targetRuntimeId))
                    return el;
            }
            catch { continue; }
            if (depth >= maxDepth) continue;
            try
            {
                var child = TreeWalker.ControlViewWalker.GetFirstChild(el);
                while (child != null)
                {
                    q.Enqueue((child, depth + 1));
                    child = TreeWalker.ControlViewWalker.GetNextSibling(child);
                }
            }
            catch { }
        }
        return null;
    }

    public static object ExecuteAction(
        AutomationElement el,
        ElementDto dto,
        WindowDto win,
        string action,
        string? text = null,
        double? rangeValue = null,
        bool restoreFocus = false,
        bool restoreCursor = false)
    {
        string act = action.ToLowerInvariant();
        switch (act)
        {
            case "invoke":
                if (el.TryGetCurrentPattern(InvokePattern.Pattern, out var invObj) && invObj is InvokePattern inv)
                {
                    inv.Invoke();
                    return new { ok = true, mode = "uia-background", action = "invoke", element = dto.Name, controlType = dto.ControlType };
                }
                if (el.TryGetCurrentPattern(TogglePattern.Pattern, out var tgFallback) && tgFallback is TogglePattern tf)
                {
                    tf.Toggle();
                    return new { ok = true, mode = "uia-background", action = "toggle(fallback)", toggleState = tf.Current.ToggleState.ToString(), element = dto.Name };
                }
                if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selFallback) && selFallback is SelectionItemPattern sf)
                {
                    sf.Select();
                    return new { ok = true, mode = "uia-background", action = "select(fallback)", element = dto.Name };
                }
                throw new InvalidOperationException($"Element '{dto.Name}' ({dto.ControlType}) does not support InvokePattern. Use --action click (or toggle/select/expand).");

            case "toggle":
                if (el.TryGetCurrentPattern(TogglePattern.Pattern, out var togObj) && togObj is TogglePattern tog)
                {
                    string before = tog.Current.ToggleState.ToString();
                    tog.Toggle();
                    string after = tog.Current.ToggleState.ToString();
                    return new { ok = true, mode = "uia-background", action = "toggle", before, after, element = dto.Name };
                }
                throw new InvalidOperationException($"Element '{dto.Name}' does not support TogglePattern.");

            case "set-value":
                if (text == null) throw new InvalidOperationException("--text is required for set-value.");
                if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var valObj) && valObj is ValuePattern vp)
                {
                    vp.SetValue(text);
                    return new { ok = true, mode = "uia-background", action = "set-value", element = dto.Name, length = text.Length };
                }
                throw new InvalidOperationException($"Element '{dto.Name}' does not support ValuePattern.");

            case "select":
                if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selObj) && selObj is SelectionItemPattern sp)
                {
                    sp.Select();
                    return new { ok = true, mode = "uia-background", action = "select", element = dto.Name };
                }
                throw new InvalidOperationException($"Element '{dto.Name}' does not support SelectionItemPattern.");

            case "expand":
                if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expObj) && expObj is ExpandCollapsePattern ep)
                {
                    ep.Expand();
                    return new { ok = true, mode = "uia-background", action = "expand", element = dto.Name };
                }
                throw new InvalidOperationException($"Element '{dto.Name}' does not support ExpandCollapsePattern.");

            case "collapse":
                if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var colObj) && colObj is ExpandCollapsePattern cp)
                {
                    cp.Collapse();
                    return new { ok = true, mode = "uia-background", action = "collapse", element = dto.Name };
                }
                throw new InvalidOperationException($"Element '{dto.Name}' does not support ExpandCollapsePattern.");

            case "scroll-into-view":
                if (el.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var scObj) && scObj is ScrollItemPattern sip)
                {
                    sip.ScrollIntoView();
                    return new { ok = true, mode = "uia-background", action = "scroll-into-view", element = dto.Name };
                }
                throw new InvalidOperationException($"Element '{dto.Name}' does not support ScrollItemPattern.");

            case "range-set":
                if (!rangeValue.HasValue) throw new InvalidOperationException("--value is required for range-set.");
                if (el.TryGetCurrentPattern(RangeValuePattern.Pattern, out var rvObj) && rvObj is RangeValuePattern rvp)
                {
                    rvp.SetValue(rangeValue.Value);
                    return new { ok = true, mode = "uia-background", action = "range-set", value = rvp.Current.Value, element = dto.Name };
                }
                throw new InvalidOperationException($"Element '{dto.Name}' does not support RangeValuePattern.");

            case "focus":
                el.SetFocus();
                return new { ok = true, mode = "uia", action = "focus", element = dto.Name };

            case "click":
            case "double-click":
            case "right-click":
            case "middle-click":
            case "hover":
            {
                var r = el.Current.BoundingRectangle;
                int cx = !r.IsEmpty ? (int)Math.Round(r.Left + r.Width / 2.0) : dto.CenterX;
                int cy = !r.IsEmpty ? (int)Math.Round(r.Top + r.Height / 2.0) : dto.CenterY;

                return InputEngine.WithSavedState(restoreFocus, restoreCursor, () =>
                {
                    Native.ForceForeground(new IntPtr(win.Hwnd));
                    Thread.Sleep(35);
                    if (act == "hover") InputEngine.MoveTo(cx, cy);
                    else if (act == "double-click") InputEngine.Click(cx, cy, "left", 2);
                    else if (act == "right-click") InputEngine.Click(cx, cy, "right", 1);
                    else if (act == "middle-click") InputEngine.Click(cx, cy, "middle", 1);
                    else InputEngine.Click(cx, cy, "left", 1);
                    return new { ok = true, mode = "sendinput", action = act, x = cx, y = cy, element = dto.Name };
                });
            }

            default:
                throw new InvalidOperationException($"Unknown action '{action}'. Supported: invoke, toggle, set-value, select, expand, collapse, scroll-into-view, range-set, focus, click, double-click, right-click, middle-click, hover.");
        }
    }
}
