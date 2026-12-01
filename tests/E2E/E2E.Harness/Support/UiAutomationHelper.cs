using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

namespace E2E.Harness.Support;

public sealed record CaptionButtonInfo(string Label, AutomationElement Element, Rect Bounds);

public static class UiAutomationHelper
{
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, nuint dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    private const uint BM_CLICK = 0x00F5;

    public static void RequireElevationForUi()
    {
        if (!RepoLocator.IsElevated)
        {
            throw new InvalidOperationException(
                "Current process is not elevated (IsAdmin=False). Elevated UI automation requires Administrator privileges due to requireAdministrator manifest and UIPI.");
        }
    }

    public static AutomationElement WaitForMainWindow(
        int pid,
        TimeSpan? timeout = null,
        string? nameContains = null,
        int minWidth = 150,
        int minHeight = 100)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        var pidCond = new PropertyCondition(AutomationElement.ProcessIdProperty, pid);
        List<string> lastObserved = new();

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                if (proc.HasExited)
                    throw new InvalidOperationException($"Target process PID={pid} exited prematurely with ExitCode={proc.ExitCode}.");
            }
            catch (ArgumentException)
            {
                throw new InvalidOperationException($"Target process PID={pid} is no longer running.");
            }

            lastObserved.Clear();
            var candidates = AutomationElement.RootElement.FindAll(TreeScope.Children, pidCond);
            foreach (AutomationElement el in candidates)
            {
                try
                {
                    var className = el.Current.ClassName ?? string.Empty;
                    var name = el.Current.Name ?? string.Empty;
                    var rect = el.Current.BoundingRectangle;
                    lastObserved.Add($"Class='{className}', Name='{name}', Rect={rect}");

                    if (string.Equals(className, "UAC_InputIndicatorOverlayWnd", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (string.IsNullOrWhiteSpace(name))
                        continue;
                    if (rect.IsEmpty || rect.Width < minWidth || rect.Height < minHeight)
                        continue;
                    if (!string.IsNullOrEmpty(nameContains) &&
                        !name.Contains(nameContains, StringComparison.OrdinalIgnoreCase))
                        continue;

                    return el;
                }
                catch (ElementNotAvailableException)
                {
                    // Transient window destroyed while enumerating.
                }
            }

            Thread.Sleep(150);
        }

        throw new TimeoutException(
            $"Timed out waiting for UIA main window of PID={pid} (nameContains='{nameContains ?? "*"}'). Last observed windows: [{string.Join("; ", lastObserved)}]");
    }

    public static AutomationElement? TryFindDialogForProcess(int pid, nint excludeHwnd, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        var pidCond = new PropertyCondition(AutomationElement.ProcessIdProperty, pid);

        while (DateTime.UtcNow < deadline)
        {
            var windows = AutomationElement.RootElement.FindAll(TreeScope.Children, pidCond);
            foreach (AutomationElement win in windows)
            {
                try
                {
                    if ((nint)win.Current.NativeWindowHandle == excludeHwnd)
                        continue;
                    var cls = win.Current.ClassName ?? string.Empty;
                    if (string.Equals(cls, "UAC_InputIndicatorOverlayWnd", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var rect = win.Current.BoundingRectangle;
                    if (!rect.IsEmpty && rect.Width >= 80 && rect.Height >= 50)
                        return win;
                }
                catch (ElementNotAvailableException)
                {
                }
            }

            // Also check descendant modal windows owned by main window
            if (excludeHwnd != nint.Zero)
            {
                try
                {
                    var mainEl = AutomationElement.FromHandle(excludeHwnd);
                    var subWins = mainEl.FindAll(TreeScope.Children,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
                    foreach (AutomationElement sw in subWins)
                    {
                        var rect = sw.Current.BoundingRectangle;
                        if (!rect.IsEmpty && rect.Width >= 80 && rect.Height >= 50)
                            return sw;
                    }
                }
                catch
                {
                }
            }

            Thread.Sleep(120);
        }

        return null;
    }

    public static AutomationElement? TryFindByAutomationId(AutomationElement root, string automationId, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        var cond = new PropertyCondition(AutomationElement.AutomationIdProperty, automationId);

        while (true)
        {
            try
            {
                var found = root.FindFirst(TreeScope.Descendants, cond);
                if (found != null) return found;
            }
            catch (ElementNotAvailableException)
            {
            }

            if (DateTime.UtcNow >= deadline) return null;
            Thread.Sleep(100);
        }
    }

    public static AutomationElement FindByAutomationId(AutomationElement root, string automationId, TimeSpan? timeout = null)
    {
        return TryFindByAutomationId(root, automationId, timeout)
            ?? throw new InvalidOperationException($"UI element with AutomationId='{automationId}' was not found within timeout.");
    }

    public static AutomationElement? TryFindByName(AutomationElement root, string name, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        var cond = new PropertyCondition(AutomationElement.NameProperty, name);

        while (true)
        {
            try
            {
                var found = root.FindFirst(TreeScope.Descendants, cond);
                if (found != null) return found;
            }
            catch (ElementNotAvailableException)
            {
            }

            if (DateTime.UtcNow >= deadline) return null;
            Thread.Sleep(100);
        }
    }

    public static AutomationElement FindByName(AutomationElement root, string name, TimeSpan? timeout = null)
    {
        return TryFindByName(root, name, timeout)
            ?? throw new InvalidOperationException($"UI element with Name='{name}' was not found within timeout.");
    }

    public static AutomationElement? TryFindByTextContains(
        AutomationElement root,
        string substring,
        ControlType? controlType = null,
        TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        System.Windows.Automation.Condition cond = controlType != null
            ? new PropertyCondition(AutomationElement.ControlTypeProperty, controlType)
            : System.Windows.Automation.Condition.TrueCondition;

        while (true)
        {
            try
            {
                var all = root.FindAll(TreeScope.Descendants, cond);
                foreach (AutomationElement el in all)
                {
                    try
                    {
                        var name = el.Current.Name;
                        if (!string.IsNullOrEmpty(name) &&
                            name.Contains(substring, StringComparison.OrdinalIgnoreCase))
                        {
                            return el;
                        }
                    }
                    catch (ElementNotAvailableException)
                    {
                    }
                }
            }
            catch (ElementNotAvailableException)
            {
            }

            if (DateTime.UtcNow >= deadline) return null;
            Thread.Sleep(120);
        }
    }

    public static List<AutomationElement> FindAllByControlType(AutomationElement root, ControlType controlType)
    {
        var results = new List<AutomationElement>();
        var items = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, controlType));
        foreach (AutomationElement el in items)
            results.Add(el);
        return results;
    }

    public static void InvokeOrClick(AutomationElement element, nint windowHwndForForeground = 0)
    {
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var patternObj) &&
            patternObj is InvokePattern invoke)
        {
            try
            {
                invoke.Invoke();
                return;
            }
            catch
            {
                // Fall back to parent/bounding-box click when UIA Invoke throws on Win32 dialogs.
            }
        }

        // Walk up one or two parents in case we matched a TextBlock inside a Button.
        var walker = TreeWalker.RawViewWalker;
        var parent = walker.GetParent(element);
        for (int i = 0; i < 3 && parent != null; i++)
        {
            if (parent.TryGetCurrentPattern(InvokePattern.Pattern, out var parentInvoke) &&
                parentInvoke is InvokePattern pInvoke)
            {
                try
                {
                    pInvoke.Invoke();
                    return;
                }
                catch
                {
                    break;
                }
            }
            parent = walker.GetParent(parent);
        }

        try
        {
            var btnHwnd = (nint)element.Current.NativeWindowHandle;
            if (btnHwnd != nint.Zero)
            {
                if (windowHwndForForeground != nint.Zero)
                    SetForegroundWindow(windowHwndForForeground);
                PostMessageW(btnHwnd, BM_CLICK, nint.Zero, nint.Zero);
                Thread.Sleep(60);
                return;
            }
        }
        catch
        {
        }

        var rect = element.Current.BoundingRectangle;
        if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0)
            throw new InvalidOperationException("Cannot click element with empty BoundingRectangle and no InvokePattern.");

        if (windowHwndForForeground != nint.Zero)
            SetForegroundWindow(windowHwndForForeground);

        int cx = (int)(rect.Left + rect.Width / 2.0);
        int cy = (int)(rect.Top + rect.Height / 2.0);
        SetCursorPos(cx, cy);
        Thread.Sleep(40);
        mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
        Thread.Sleep(30);
        mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
    }

    public static void SetValue(AutomationElement element, string value)
    {
        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var patternObj) &&
            patternObj is ValuePattern vp)
        {
            vp.SetValue(value);
            return;
        }

        throw new InvalidOperationException($"Element '{element.Current.AutomationId}' / '{element.Current.Name}' does not support ValuePattern.");
    }

    public static string GetTextOrValue(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var patternObj) &&
            patternObj is ValuePattern vp)
        {
            return vp.Current.Value ?? string.Empty;
        }
        return element.Current.Name ?? string.Empty;
    }

    public static void SetToggleState(AutomationElement element, ToggleState desired)
    {
        if (!element.TryGetCurrentPattern(TogglePattern.Pattern, out var patternObj) ||
            patternObj is not TogglePattern tp)
        {
            throw new InvalidOperationException($"Element '{element.Current.AutomationId}' does not support TogglePattern.");
        }

        for (int i = 0; i < 3 && tp.Current.ToggleState != desired; i++)
        {
            tp.Toggle();
            Thread.Sleep(50);
        }
    }

    public static void SetWindowState(AutomationElement window, WindowVisualState state)
    {
        if (!window.TryGetCurrentPattern(WindowPattern.Pattern, out var patternObj) ||
            patternObj is not WindowPattern wp)
        {
            throw new InvalidOperationException("Window does not support WindowPattern.");
        }
        wp.SetWindowVisualState(state);
    }

    public static WindowVisualState GetWindowState(AutomationElement window)
    {
        if (!window.TryGetCurrentPattern(WindowPattern.Pattern, out var patternObj) ||
            patternObj is not WindowPattern wp)
        {
            throw new InvalidOperationException("Window does not support WindowPattern.");
        }
        return wp.Current.WindowVisualState;
    }

    public static void CloseWindow(AutomationElement window)
    {
        if (window.TryGetCurrentPattern(WindowPattern.Pattern, out var patternObj) &&
            patternObj is WindowPattern wp)
        {
            wp.Close();
            return;
        }
        throw new InvalidOperationException("Window does not support WindowPattern.Close().");
    }

    public static List<CaptionButtonInfo> GetCaptionButtons(AutomationElement window)
    {
        var winRect = window.Current.BoundingRectangle;
        var buttons = FindAllByControlType(window, ControlType.Button);
        var captionGlyphs = new[]
        {
            "—", "-", "_", "□", "❐", "✕", "×", "X",
            "Minimize", "Maximize", "Restore", "Close",
            "Свернуть", "Развернуть", "Восстановить", "Закрыть"
        };
        var captionIds = new[]
        {
            "MinimizeBtn", "MaximizeBtn", "CloseBtn", "MinBtn", "MaxBtn",
            "Minimize", "Maximize", "Restore", "Close"
        };

        var matched = new List<CaptionButtonInfo>();
        foreach (var btn in buttons)
        {
            try
            {
                var name = (btn.Current.Name ?? string.Empty).Trim();
                var aid = (btn.Current.AutomationId ?? string.Empty).Trim();
                var rect = btn.Current.BoundingRectangle;
                if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0)
                    continue;

                // Must be in the top bar region (top 90px, right half of window)
                bool inTopBar = !winRect.IsEmpty
                    && rect.Top <= winRect.Top + 90
                    && rect.Left >= winRect.Left + (winRect.Width * 0.5);

                if (!inTopBar)
                    continue;

                bool isCaptionName = captionGlyphs.Any(g => string.Equals(name, g, StringComparison.OrdinalIgnoreCase));
                bool isCaptionId = captionIds.Any(id => string.Equals(aid, id, StringComparison.OrdinalIgnoreCase));
                if (!isCaptionName && !isCaptionId)
                {
                    // Check child TextBlock glyph if button Name is empty
                    var textChild = btn.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
                    var childText = textChild?.Current.Name?.Trim() ?? string.Empty;
                    if (captionGlyphs.Any(g => string.Equals(childText, g, StringComparison.OrdinalIgnoreCase)))
                    {
                        isCaptionName = true;
                        name = childText;
                    }
                }

                if (isCaptionName || isCaptionId)
                {
                    var label = !string.IsNullOrEmpty(name) ? name : aid;
                    matched.Add(new CaptionButtonInfo(label, btn, rect));
                }
            }
            catch (ElementNotAvailableException)
            {
            }
        }

        return matched.OrderBy(b => b.Bounds.Left).ToList();
    }

    public static void AssertNoOverlap(IReadOnlyList<Rect> rects, double tolerancePx = 1.0)
    {
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            if (r.IsEmpty || r.Width <= 0 || r.Height <= 0)
                throw new Xunit.Sdk.XunitException($"Rect[{i}] is empty or zero-sized: {r}");
        }

        for (int i = 0; i < rects.Count; i++)
        {
            for (int j = i + 1; j < rects.Count; j++)
            {
                var intersection = Rect.Intersect(rects[i], rects[j]);
                if (!intersection.IsEmpty && intersection.Width > tolerancePx && intersection.Height > tolerancePx)
                {
                    throw new Xunit.Sdk.XunitException(
                        $"UI bounding boxes overlap! Rect[{i}]={rects[i]} vs Rect[{j}]={rects[j]} (intersection={intersection}).");
                }
            }
        }
    }
}
