using System.Windows;
using System.Windows.Automation;

namespace NexPilot.App;

public sealed record UiControlResult(bool Ok, string Message, Rect? Bounds = null);

public static class UiAutomationHelper
{
    public static bool IsPasswordElementFocused()
    {
        try
        {
            var el = AutomationElement.FocusedElement;
            if (el is null) return false;
            return el.Current.IsPassword;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsEditableElementFocused()
    {
        try
        {
            var el = AutomationElement.FocusedElement;
            if (el is null || el.Current.IsPassword || !el.Current.IsEnabled) return false;
            var ct = el.Current.ControlType;
            if (ct == ControlType.Edit || ct == ControlType.ComboBox) return true;
            if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var vObj) && vObj is ValuePattern vp && !vp.Current.IsReadOnly)
                return true;
            return false;
        }
        catch
        {
            return false;
        }
    }

    public static Rect? GetFocusedCaretOrElementBounds()
    {
        try
        {
            var el = AutomationElement.FocusedElement;
            if (el is null || el.Current.IsPassword) return null;
            var r = el.Current.BoundingRectangle;
            if (r.IsEmpty || double.IsNaN(r.X) || double.IsInfinity(r.X)) return null;
            return new Rect(r.X, r.Y, r.Width, r.Height);
        }
        catch
        {
            return null;
        }
    }

    public static string? TryReadFocusedTextValue()
    {
        try
        {
            var el = AutomationElement.FocusedElement;
            if (el is null || el.Current.IsPassword) return null;
            if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var vObj) && vObj is ValuePattern vp)
                return vp.Current.Value;
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Locates the real window title-bar caption button (Minimize, Maximize, Restore, Close)
    /// so the live Aurora Halo cursor can physically glide onto it and click realistically.
    /// </summary>
    public static UiControlResult FindWindowCaptionButtonBounds(IntPtr hwnd, string buttonAction)
    {
        if (hwnd == IntPtr.Zero)
            return new UiControlResult(false, "No active window found.");
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root is null)
                return new UiControlResult(false, "Window does not expose UI Automation.");
            var winRect = root.Current.BoundingRectangle;
            if (winRect.IsEmpty || double.IsNaN(winRect.X) || winRect.Width < 120)
                return new UiControlResult(false, "Window bounds unavailable.");

            var action = (buttonAction ?? "").Trim().ToLowerInvariant();
            string[] candidates = action switch
            {
                "minimize" => ["minimize"],
                "maximize" => ["maximize"],
                "restore" => ["restore down", "restore", "unmaximize"],
                "close" => ["close"],
                _ => [action]
            };

            var buttons = root.FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.IsEnabledProperty, true)));

            Rect? bestBounds = null;
            string bestName = "";
            double bestRight = -1;

            foreach (AutomationElement btn in buttons)
            {
                try
                {
                    if (btn.Current.IsOffscreen) continue;
                    var r = btn.Current.BoundingRectangle;
                    if (r.IsEmpty || double.IsNaN(r.X) || r.Width < 12 || r.Height < 12) continue;
                    // Strictly title-bar top-right region (never click in-page "Close" modals!)
                    if (r.Top > winRect.Top + 68 || r.Left < winRect.Left + winRect.Width * 0.45) continue;
                    if (r.Height > 64 || r.Width > 90) continue;

                    var nm = (btn.Current.Name ?? "").Trim().ToLowerInvariant();
                    var aid = (btn.Current.AutomationId ?? "").Trim().ToLowerInvariant();
                    bool match = candidates.Any(c =>
                        nm.Equals(c, StringComparison.Ordinal) ||
                        aid.Equals(c, StringComparison.Ordinal) ||
                        nm.StartsWith(c + " ", StringComparison.Ordinal));
                    if (!match && action == "close" && (nm is "✕" or "×" or "x"))
                        match = true;
                    if (!match && action == "minimize" && (nm is "—" or "-" or "–" or "_"))
                        match = true;
                    if (!match && action is "maximize" or "restore" && (nm is "□" or "🗖" or "🗗"))
                        match = true;

                    if (match && r.Right > bestRight)
                    {
                        bestRight = r.Right;
                        bestName = btn.Current.Name?.Trim() ?? action;
                        bestBounds = new Rect(r.X, r.Y, r.Width, r.Height);
                    }
                }
                catch { }
            }

            if (bestBounds is not null)
                return new UiControlResult(true, bestName, bestBounds);
            return new UiControlResult(false, $"Title-bar '{action}' button not found.");
        }
        catch (Exception ex)
        {
            return new UiControlResult(false, $"Caption lookup error: {ex.Message}");
        }
    }

    /// <summary>
    /// Locates the exact '×' Close button on the currently active Chrome/Edge browser tab.
    /// </summary>
    public static UiControlResult FindActiveBrowserTabCloseButtonBounds(IntPtr browserHwnd)
    {
        if (browserHwnd == IntPtr.Zero)
            return new UiControlResult(false, "No browser window found.");
        try
        {
            var root = AutomationElement.FromHandle(browserHwnd);
            if (root is null)
                return new UiControlResult(false, "Browser window does not expose UI Automation.");
            var winRect = root.Current.BoundingRectangle;

            var tabs = root.FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
                new PropertyCondition(AutomationElement.IsEnabledProperty, true)));

            foreach (AutomationElement tab in tabs)
            {
                try
                {
                    if (tab.Current.IsOffscreen) continue;
                    var tr = tab.Current.BoundingRectangle;
                    if (tr.IsEmpty || double.IsNaN(tr.X) || tr.Width < 28 || tr.Height < 12) continue;
                    if (!winRect.IsEmpty && tr.Top > winRect.Top + 130) continue;

                    bool sel = false;
                    if (tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var spObj) && spObj is SelectionItemPattern sp)
                        sel = sp.Current.IsSelected;
                    if (!sel) continue;

                    // Look for Chrome/Edge's real Close button inside the active TabItem
                    var closeBtn = tab.FindFirst(TreeScope.Descendants, new AndCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                        new PropertyCondition(AutomationElement.IsEnabledProperty, true)));
                    if (closeBtn is not null && !closeBtn.Current.IsOffscreen)
                    {
                        var cr = closeBtn.Current.BoundingRectangle;
                        var cName = (closeBtn.Current.Name ?? "").Trim();
                        if (!cr.IsEmpty && !double.IsNaN(cr.X) && cr.Width >= 8 && cr.Height >= 8 &&
                            (string.IsNullOrEmpty(cName) || cName.Contains("close", StringComparison.OrdinalIgnoreCase) || cName is "×" or "✕"))
                        {
                            return new UiControlResult(true, $"Close tab '{tab.Current.Name}'", new Rect(cr.X, cr.Y, cr.Width, cr.Height));
                        }
                    }

                    // Safe geometric fallback inside the right edge of the active tab strip item
                    var xSpot = new Rect(Math.Max(tr.Left, tr.Right - 24), tr.Top + 6, 18, Math.Max(14, tr.Height - 12));
                    return new UiControlResult(true, $"Close tab '{tab.Current.Name}'", xSpot);
                }
                catch { }
            }
            return new UiControlResult(false, "Active browser tab not found.");
        }
        catch (Exception ex)
        {
            return new UiControlResult(false, $"Tab close lookup error: {ex.Message}");
        }
    }

    public static UiControlResult FindNamedControlBounds(IntPtr targetWindowHwnd, string controlName)
    {
        if (targetWindowHwnd == IntPtr.Zero)
            return new UiControlResult(false, "No active window found.");
        try
        {
            var root = AutomationElement.FromHandle(targetWindowHwnd);
            if (root is null)
                return new UiControlResult(false, "Window does not expose UI Automation.");

            var needle = controlName.Trim();
            var needleLower = needle.ToLowerInvariant();
            bool wantLike = needleLower is "like" or "youtube like button" || needleLower.Contains("like button");
            bool wantSubscribe = needleLower is "subscribe" or "youtube subscribe button" || needleLower.Contains("subscribe button");
            if (wantLike) needle = "like";
            else if (wantSubscribe) needle = "subscribe";
            else if (needleLower.StartsWith("youtube ") && needleLower.EndsWith(" button"))
                needle = needle["youtube ".Length..^" button".Length].Trim();
            else if (needleLower.EndsWith(" button"))
                needle = needle[..^" button".Length].Trim();

            // Restrict to interactive controls ONLY — skips 10,000+ Text/Group/Pane nodes on YouTube/Chrome!
            var interactiveCond = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.SplitButton),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            var all = root.FindAll(TreeScope.Descendants, new AndCondition(
                interactiveCond,
                new PropertyCondition(AutomationElement.IsEnabledProperty, true)));
            AutomationElement? bestEl = null;
            Rect? bestBounds = null;
            string bestName = "";
            int bestScore = 0;

            foreach (AutomationElement cand in all)
            {
                try
                {
                    if (cand.Current.IsPassword || cand.Current.IsOffscreen) continue;
                    var nm = cand.Current.Name?.Trim() ?? "";
                    if (nm.Length == 0) continue;
                    var nmLower = nm.ToLowerInvariant();

                    // Prevent classic YouTube/browser collisions!
                    if (wantLike && (nmLower.Contains("dislike") || nmLower.Contains("unlike"))) continue;
                    if (wantSubscribe && (nmLower.Contains("unsubscribe") || nmLower.Contains("subscribed") || nmLower.Contains("subscriptions"))) continue;

                    var ct = cand.Current.ControlType;
                    bool isInteractive = ct == ControlType.Button || ct == ControlType.TabItem || ct == ControlType.Hyperlink ||
                                         ct == ControlType.MenuItem || ct == ControlType.SplitButton || ct == ControlType.CheckBox ||
                                         ct == ControlType.RadioButton || ct == ControlType.ListItem;

                    int score = 0;
                    var nLow = needle.ToLowerInvariant();
                    if (nmLower.Equals(nLow, StringComparison.Ordinal))
                        score = 120;
                    else if (nmLower.StartsWith(nLow + " ", StringComparison.Ordinal) || nmLower.StartsWith(nLow + ",", StringComparison.Ordinal))
                        score = 88;
                    else if (System.Text.RegularExpressions.Regex.IsMatch(nmLower, $@"(?<!\w){System.Text.RegularExpressions.Regex.Escape(nLow)}(?!\w)"))
                        score = 72;
                    else if (!wantLike && !wantSubscribe && nLow.Length >= 4 && nmLower.Contains(nLow, StringComparison.Ordinal))
                        score = 25;

                    if (score == 0) continue;
                    if (isInteractive) score += 50;
                    if (wantLike && nmLower.Contains("like this video", StringComparison.Ordinal)) score += 45;
                    if (wantSubscribe && ct == ControlType.Button && nmLower.StartsWith("subscribe", StringComparison.Ordinal)) score += 45;

                    var r = cand.Current.BoundingRectangle;
                    bool hasBounds = !r.IsEmpty && !double.IsNaN(r.X) && r.Width >= 12 && r.Height >= 12;
                    if (!hasBounds) continue;
                    score += 20;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestEl = cand;
                        bestName = nm;
                        bestBounds = new Rect(r.X, r.Y, r.Width, r.Height);
                    }
                }
                catch { }
            }

            // Strict threshold >= 115 ensures loose substring hits inside unrelated controls never mis-click!
            if (bestEl is null || bestScore < 115)
                return new UiControlResult(false, $"Control '{controlName}' was not found in the active window.");

            return new UiControlResult(true, $"Found '{bestName}'.", bestBounds);
        }
        catch (Exception ex)
        {
            return new UiControlResult(false, $"UI Automation error: {ex.Message}");
        }
    }

    public static UiControlResult FindBrowserTabBounds(IntPtr browserHwnd, string direction, string? tabName, int index)
    {
        if (browserHwnd == IntPtr.Zero)
            return new UiControlResult(false, "No browser window found.");
        try
        {
            var root = AutomationElement.FromHandle(browserHwnd);
            if (root is null)
                return new UiControlResult(false, "Browser window does not expose UI Automation.");

            var rawTabs = root.FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
                new PropertyCondition(AutomationElement.IsEnabledProperty, true)));

            var tabs = new List<(string Name, Rect Bounds, bool Selected)>();
            foreach (AutomationElement t in rawTabs)
            {
                try
                {
                    if (t.Current.IsOffscreen) continue;
                    var r = t.Current.BoundingRectangle;
                    if (r.IsEmpty || double.IsNaN(r.X) || r.Width < 20 || r.Height < 12) continue;
                    // Browser tab strip is near the top of the window — skip web-page tab controls far below!
                    var winRect = root.Current.BoundingRectangle;
                    if (!winRect.IsEmpty && r.Top > winRect.Top + 130) continue;

                    bool sel = false;
                    if (t.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var spObj) && spObj is SelectionItemPattern sp)
                        sel = sp.Current.IsSelected;
                    tabs.Add((t.Current.Name ?? "", new Rect(r.X, r.Y, r.Width, r.Height), sel));
                }
                catch { }
            }

            if (tabs.Count == 0)
                return new UiControlResult(false, "No browser tabs exposed by UI Automation.");

            tabs.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));

            if (direction == "next" || direction == "prev")
            {
                int curIdx = tabs.FindIndex(t => t.Selected);
                if (curIdx < 0) curIdx = 0;
                int targetIdx = direction == "next"
                    ? (curIdx + 1) % tabs.Count
                    : (curIdx - 1 + tabs.Count) % tabs.Count;
                var chosen = tabs[targetIdx];
                return new UiControlResult(true, $"Switched to tab '{chosen.Name}'.", chosen.Bounds);
            }

            if (direction == "index")
            {
                int targetIdx = Math.Clamp(index - 1, 0, tabs.Count - 1);
                if (index > tabs.Count)
                    return new UiControlResult(false, $"Only {tabs.Count} tabs are open.");
                var chosen = tabs[targetIdx];
                return new UiControlResult(true, $"Switched to tab '{chosen.Name}'.", chosen.Bounds);
            }

            if (direction == "name" && !string.IsNullOrWhiteSpace(tabName))
            {
                var q = tabName.Trim();
                var match = tabs.FirstOrDefault(t => t.Name.Equals(q, StringComparison.OrdinalIgnoreCase));
                if (match.Bounds == Rect.Empty)
                    match = tabs.FirstOrDefault(t => t.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase));
                if (match.Bounds == Rect.Empty)
                    match = tabs.FirstOrDefault(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
                if (match.Bounds != Rect.Empty)
                    return new UiControlResult(true, $"Switched to tab '{match.Name}'.", match.Bounds);
                return new UiControlResult(false, $"No open tab matching '{tabName}'.");
            }

            return new UiControlResult(false, "Invalid tab switch request.");
        }
        catch (Exception ex)
        {
            return new UiControlResult(false, $"Tab lookup error: {ex.Message}");
        }
    }

    /// <summary>
    /// Fast zero-API YouTube video result locator using UI Automation Hyperlinks only.
    /// Avoids cloud Vision stalls and works offline or with text-only providers like Groq.
    /// </summary>
    public static UiControlResult FindYouTubeVideoBounds(IntPtr browserHwnd, int ordinal = 1, string? titleQuery = null, int maxScanMs = 450)
    {
        if (browserHwnd == IntPtr.Zero)
            return new UiControlResult(false, "No browser window found.");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var root = AutomationElement.FromHandle(browserHwnd);
            if (root is null)
                return new UiControlResult(false, "Browser window does not expose UI Automation.");

            var winRect = root.Current.BoundingRectangle;
            double minTop = winRect.IsEmpty ? 150 : winRect.Top + 135;
            double minLeft = winRect.IsEmpty ? 80 : winRect.Left + Math.Min(180, winRect.Width * 0.12);
            double maxBottom = winRect.IsEmpty ? 1050 : winRect.Bottom - 20;

            var links = root.FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink),
                new PropertyCondition(AutomationElement.IsEnabledProperty, true)));

            var candidates = new List<(string Name, Rect Bounds)>();
            foreach (AutomationElement el in links)
            {
                if (sw.ElapsedMilliseconds > maxScanMs) break;
                try
                {
                    if (el.Current.IsOffscreen) continue;
                    var nm = (el.Current.Name ?? "").Trim();
                    if (nm.Length < 10) continue;
                    var low = nm.ToLowerInvariant();
                    if (low is "youtube home" or "skip navigation" or "sign in" ||
                        low.Contains("sponsored") || low.Contains("ad ·") || low.StartsWith("shorts"))
                        continue;

                    var r = el.Current.BoundingRectangle;
                    if (r.IsEmpty || double.IsNaN(r.X) || r.Top < minTop || r.Top > maxBottom || r.Left < minLeft)
                        continue;
                    // Video titles/cards are substantially wider than channel/icon links
                    if (r.Width < 130 || r.Height < 18 || r.Height > 320)
                        continue;

                    // Deduplicate thumbnail + title links that point to the same card
                    bool dup = candidates.Any(c =>
                        Math.Abs(c.Bounds.Top - r.Top) < 95 && Math.Abs(c.Bounds.Left - r.Left) < 280);
                    if (dup) continue;

                    candidates.Add((nm, new Rect(r.X, r.Y, r.Width, r.Height)));
                }
                catch { }
            }

            if (candidates.Count == 0)
                return new UiControlResult(false, "No visible YouTube videos found via UI Automation.");

            // Sort top-to-bottom (row-grouped within 70px), then left-to-right
            candidates.Sort((a, b) =>
            {
                int rowA = (int)(a.Bounds.Top / 70.0);
                int rowB = (int)(b.Bounds.Top / 70.0);
                int cmp = rowA.CompareTo(rowB);
                return cmp != 0 ? cmp : a.Bounds.Left.CompareTo(b.Bounds.Left);
            });

            if (!string.IsNullOrWhiteSpace(titleQuery))
            {
                var q = titleQuery.Trim();
                var hit = candidates.FirstOrDefault(c => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
                if (!hit.Bounds.IsEmpty)
                    return new UiControlResult(true, hit.Name, hit.Bounds);
            }

            int idx = Math.Clamp(ordinal, 1, candidates.Count) - 1;
            var picked = candidates[idx];
            return new UiControlResult(true, picked.Name, picked.Bounds);
        }
        catch (Exception ex)
        {
            return new UiControlResult(false, $"YouTube lookup error: {ex.Message}");
        }
    }

    /// <summary>
    /// Invokes a UI Automation element directly at the target screen point without moving the user's real mouse cursor.
    /// Supports InvokePattern, TogglePattern, SelectionItemPattern, and ExpandCollapsePattern for left-click actions.
    /// </summary>
    public static bool TryInvokeAtPoint(int screenX, int screenY, string button = "left")
    {
        if (!string.Equals(button, "left", StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            var el = AutomationElement.FromPoint(new System.Windows.Point(screenX, screenY));
            for (int depth = 0; el is not null && depth < 2; depth++)
            {
                // Never invoke a parent ToolBar/Pane/List container when clicking inside an editor like VN or Chrome!
                var ct = el.Current.ControlType;
                if (depth > 0 && ct != ControlType.Button && ct != ControlType.TabItem && ct != ControlType.MenuItem && ct != ControlType.Hyperlink)
                    break;
                if (el.TryGetCurrentPattern(InvokePattern.Pattern, out var invObj) && invObj is InvokePattern inv)
                {
                    inv.Invoke();
                    return true;
                }
                if (el.TryGetCurrentPattern(TogglePattern.Pattern, out var togObj) && togObj is TogglePattern tog)
                {
                    tog.Toggle();
                    return true;
                }
                if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selObj) && selObj is SelectionItemPattern sel)
                {
                    sel.Select();
                    return true;
                }
                if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expObj) && expObj is ExpandCollapsePattern exp)
                {
                    if (exp.Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
                        exp.Expand();
                    else
                        exp.Collapse();
                    return true;
                }
                el = TreeWalker.ControlViewWalker.GetParent(el);
            }
        }
        catch { }
        return false;
    }

    public static UiControlResult ClickNamedControl(IntPtr targetWindowHwnd, string controlName)
    {
        if (targetWindowHwnd == IntPtr.Zero)
            return new UiControlResult(false, "No active window found.");
        try
        {
            var found = FindNamedControlBounds(targetWindowHwnd, controlName);
            if (!found.Ok)
                return found;
            if (found.Bounds is not null)
            {
                int cx = (int)Math.Round(found.Bounds.Value.Left + found.Bounds.Value.Width / 2.0);
                int cy = (int)Math.Round(found.Bounds.Value.Top + found.Bounds.Value.Height / 2.0);
                Win32Interop.ClickAtScreenPoint(cx, cy);
                return new UiControlResult(true, found.Message.Replace("Found ", "Clicked "), found.Bounds);
            }
            return new UiControlResult(false, $"Control '{controlName}' has no clickable screen bounds.");
        }
        catch (Exception ex)
        {
            return new UiControlResult(false, $"UI Automation error: {ex.Message}");
        }
    }

    /// <summary>
    /// Finds an editable input (e.g. YouTube "Search", Gmail "To", "Subject", "Message Body")
    /// inside a Chrome/Edge/desktop window, clicks it, and focuses it safely.
    /// Never interacts with password inputs.
    /// </summary>
    public static UiControlResult FindAndFocusEditByName(IntPtr targetWindowHwnd, params string[] nameFragments)
    {
        if (targetWindowHwnd == IntPtr.Zero)
            return new UiControlResult(false, "No active window found.");
        try
        {
            var root = AutomationElement.FromHandle(targetWindowHwnd);
            if (root is null)
                return new UiControlResult(false, "Window does not expose UI Automation.");

            var typeCond = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox)
            );
            // Fast path: FindFirst exact match avoids walking thousands of Chrome/YouTube DOM nodes!
            foreach (var frag in nameFragments)
            {
                var exact = root.FindFirst(TreeScope.Descendants, new AndCondition(
                    typeCond,
                    new PropertyCondition(AutomationElement.IsEnabledProperty, true),
                    new PropertyCondition(AutomationElement.NameProperty, frag, PropertyConditionFlags.IgnoreCase)));
                if (exact is not null && !exact.Current.IsPassword)
                {
                    var enm = exact.Current.Name ?? "";
                    if (!(frag.Equals("Search", StringComparison.OrdinalIgnoreCase) &&
                          (enm.Contains("address and search bar", StringComparison.OrdinalIgnoreCase) ||
                           enm.Contains("search tabs", StringComparison.OrdinalIgnoreCase) ||
                           enm.Contains("tab search", StringComparison.OrdinalIgnoreCase))))
                    {
                        var er = exact.Current.BoundingRectangle;
                        Rect? eBounds = (er.IsEmpty || double.IsNaN(er.X) || er.Width <= 0 || er.Height <= 0) ? null : new Rect(er.X, er.Y, er.Width, er.Height);
                        if (eBounds is not null)
                        {
                            Win32Interop.ClickAtScreenPoint(
                                (int)Math.Round(eBounds.Value.Left + Math.Min(eBounds.Value.Width / 2.0, 140)),
                                (int)Math.Round(eBounds.Value.Top + eBounds.Value.Height / 2.0));
                        }
                        try { exact.SetFocus(); } catch { }
                        return new UiControlResult(true, $"Focused '{enm}'.", eBounds);
                    }
                }
            }

            var enabledCond = new AndCondition(typeCond, new PropertyCondition(AutomationElement.IsEnabledProperty, true));
            var edits = root.FindAll(TreeScope.Descendants, enabledCond);

            foreach (var frag in nameFragments)
            {
                foreach (AutomationElement el in edits)
                {
                    try
                    {
                        if (el.Current.IsPassword) continue;
                        var nm = el.Current.Name ?? "";
                        if (!nm.Contains(frag, StringComparison.OrdinalIgnoreCase)) continue;
                        // Avoid matching Chrome's address bar or tab-search popup when searching for YouTube's "Search" box
                        if (frag.Equals("Search", StringComparison.OrdinalIgnoreCase) &&
                            (nm.Contains("address and search bar", StringComparison.OrdinalIgnoreCase) ||
                             nm.Contains("search tabs", StringComparison.OrdinalIgnoreCase) ||
                             nm.Contains("tab search", StringComparison.OrdinalIgnoreCase)))
                            continue;

                        var r = el.Current.BoundingRectangle;
                        Rect? bounds = (r.IsEmpty || double.IsNaN(r.X) || r.Width <= 0 || r.Height <= 0) ? null : new Rect(r.X, r.Y, r.Width, r.Height);
                        if (bounds is not null)
                        {
                            int cx = (int)Math.Round(bounds.Value.Left + Math.Min(bounds.Value.Width / 2.0, 140));
                            int cy = (int)Math.Round(bounds.Value.Top + bounds.Value.Height / 2.0);
                            Win32Interop.ClickAtScreenPoint(cx, cy);
                        }
                        try { el.SetFocus(); } catch { }
                        return new UiControlResult(true, $"Focused '{nm}'.", bounds);
                    }
                    catch { }
                }
            }
            return new UiControlResult(false, $"Input field matching [{string.Join(", ", nameFragments)}] not found.");
        }
        catch (Exception ex)
        {
            return new UiControlResult(false, $"UI Automation error: {ex.Message}");
        }
    }

    public static IReadOnlyList<NexPilot.Core.ScreenControlSnapshot> GetAccessibleSummary(IntPtr targetWindowHwnd, int maxItems = 40)
    {
        var list = new List<NexPilot.Core.ScreenControlSnapshot>();
        if (targetWindowHwnd == IntPtr.Zero) return list;
        try
        {
            var root = AutomationElement.FromHandle(targetWindowHwnd);
            if (root is null) return list;

            var typeCond = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)
            );
            var enabledCond = new AndCondition(typeCond, new PropertyCondition(AutomationElement.IsEnabledProperty, true));
            var items = root.FindAll(TreeScope.Descendants, enabledCond);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (AutomationElement el in items)
            {
                if (list.Count >= maxItems) break;
                try
                {
                    if (el.Current.IsPassword || el.Current.IsOffscreen) continue;
                    var nm = el.Current.Name?.Trim() ?? "";
                    if (nm.Length == 0 || nm.Length > 80) continue;
                    var r = el.Current.BoundingRectangle;
                    if (r.IsEmpty || double.IsNaN(r.X) || r.Width < 6 || r.Height < 6) continue;
                    var key = $"{el.Current.ControlType.ProgrammaticName}|{nm}";
                    if (!seen.Add(key)) continue;

                    list.Add(new NexPilot.Core.ScreenControlSnapshot(
                        nm,
                        el.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""),
                        (int)Math.Round(r.Left + r.Width / 2.0),
                        (int)Math.Round(r.Top + r.Height / 2.0),
                        (int)Math.Round(r.Width),
                        (int)Math.Round(r.Height)));
                }
                catch { }
            }
        }
        catch { }
        return list;
    }

    public static bool TrySetFocusedValue(string text)
    {
        try
        {
            var el = AutomationElement.FocusedElement;
            if (el is null || el.Current.IsPassword) return false;
            if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var valObj) && valObj is ValuePattern val && !val.Current.IsReadOnly)
            {
                val.SetValue(text);
                return true;
            }
        }
        catch { }
        return false;
    }
}
