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

    public static UiControlResult ClickNamedControl(IntPtr targetWindowHwnd, string controlName)
    {
        if (targetWindowHwnd == IntPtr.Zero)
            return new UiControlResult(false, "No active window found.");
        try
        {
            var root = AutomationElement.FromHandle(targetWindowHwnd);
            if (root is null)
                return new UiControlResult(false, "Window does not expose UI Automation.");

            var cond = new AndCondition(
                new PropertyCondition(AutomationElement.NameProperty, controlName, PropertyConditionFlags.IgnoreCase),
                new PropertyCondition(AutomationElement.IsEnabledProperty, true)
            );
            var el = root.FindFirst(TreeScope.Descendants, cond);
            if (el is null)
            {
                // Substring fallback for browser links/buttons with extra accessible text
                var all = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsEnabledProperty, true));
                foreach (AutomationElement cand in all)
                {
                    try
                    {
                        var nm = cand.Current.Name;
                        if (!string.IsNullOrEmpty(nm) && nm.Contains(controlName, StringComparison.OrdinalIgnoreCase) && !cand.Current.IsPassword)
                        {
                            el = cand;
                            break;
                        }
                    }
                    catch { }
                }
            }
            if (el is null)
                return new UiControlResult(false, $"Control '{controlName}' was not found in the active window.");

            if (el.Current.IsPassword)
                return new UiControlResult(false, "Refused: cannot interact with password fields.");

            var r = el.Current.BoundingRectangle;
            Rect? bounds = (r.IsEmpty || double.IsNaN(r.X) || r.Width <= 0 || r.Height <= 0) ? null : new Rect(r.X, r.Y, r.Width, r.Height);

            if (el.TryGetCurrentPattern(InvokePattern.Pattern, out var invObj) && invObj is InvokePattern inv)
            {
                inv.Invoke();
                return new UiControlResult(true, $"Clicked '{el.Current.Name}'.", bounds);
            }
            if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selObj) && selObj is SelectionItemPattern sel)
            {
                sel.Select();
                return new UiControlResult(true, $"Selected '{el.Current.Name}'.", bounds);
            }
            if (el.TryGetCurrentPattern(TogglePattern.Pattern, out var togObj) && togObj is TogglePattern tog)
            {
                tog.Toggle();
                return new UiControlResult(true, $"Toggled '{el.Current.Name}'.", bounds);
            }
            if (bounds is not null)
            {
                int cx = (int)Math.Round(bounds.Value.Left + bounds.Value.Width / 2.0);
                int cy = (int)Math.Round(bounds.Value.Top + bounds.Value.Height / 2.0);
                Win32Interop.ClickAtScreenPoint(cx, cy);
                return new UiControlResult(true, $"Clicked '{el.Current.Name}'.", bounds);
            }
            return new UiControlResult(false, $"Control '{el.Current.Name}' does not support invoke/click via UI Automation.", bounds);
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
