using System.Diagnostics;
using System.Windows.Automation;
using Japr.Core;
using Japr.Services;
using static Japr.Interop.Native;

namespace Japr.Interop;

public sealed record ForegroundInfo(IntPtr Hwnd, string Exe, string Title, int Pid);

/// <summary>Reads what the user is typing into: app, window title, browser URL, field text and selection.
/// UI Automation calls are slow in some apps, so everything runs off the UI thread with a time cap.</summary>
public static class ContextReader
{
    public static ForegroundInfo Foreground()
    {
        var hwnd = GetForegroundWindow();
        GetWindowThreadProcessId(hwnd, out var pid);
        var exe = "";
        try { using var p = Process.GetProcessById((int)pid); exe = p.ProcessName + ".exe"; } catch { }
        return new ForegroundInfo(hwnd, exe, WindowTitle(hwnd), (int)pid);
    }

    public static Task<DictationContext> CaptureAsync(ForegroundInfo fg, bool wantSelection, int timeoutMs = 700)
    {
        var ctx = new DictationContext { App = fg.Exe, Title = fg.Title };
        var work = Task.Run(() =>
        {
            try
            {
                var focused = AutomationElement.FocusedElement;
                if (focused != null)
                {
                    ctx.FieldText = FieldText(focused);
                    if (wantSelection) ctx.SelectedText = Selection(focused);
                }
                if (Categorizer.Browsers.Contains(Categorizer.NormaliseApp(fg.Exe)))
                    ctx.Url = BrowserUrl(fg.Hwnd);
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                Log.Info($"context: {e.GetType().Name}");
            }
            return ctx;
        });
        return Task.WhenAny(work, Task.Delay(timeoutMs)).ContinueWith(_ => ctx);
    }

    public static string FieldText(AutomationElement el)
    {
        if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var vp))
        {
            var v = ((ValuePattern)vp).Current;
            if (!v.IsReadOnly) return Trim(v.Value ?? "");
        }
        if (el.TryGetCurrentPattern(TextPattern.Pattern, out var tp))
            return Trim(((TextPattern)tp).DocumentRange.GetText(20000));
        return "";
    }

    static string Selection(AutomationElement el)
    {
        if (!el.TryGetCurrentPattern(TextPattern.Pattern, out var tp)) return "";
        var ranges = ((TextPattern)tp).GetSelection();
        return string.Concat(ranges.Select(r => r.GetText(20000)));
    }

    static string BrowserUrl(IntPtr hwnd)
    {
        var root = AutomationElement.FromHandle(hwnd);
        var cond = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.IsKeyboardFocusableProperty, true));
        foreach (AutomationElement edit in root.FindAll(TreeScope.Descendants, cond))
        {
            var name = edit.Current.Name ?? "";
            if (!name.Contains("address", StringComparison.OrdinalIgnoreCase) && !name.Contains("URL", StringComparison.OrdinalIgnoreCase)
                && !name.Contains("search", StringComparison.OrdinalIgnoreCase)) continue;
            if (edit.TryGetCurrentPattern(ValuePattern.Pattern, out var vp))
            {
                var v = ((ValuePattern)vp).Current.Value ?? "";
                if (v.Contains('.') && !v.Contains(' ')) return v;
            }
        }
        return "";
    }

    static string Trim(string s) => s.Length > 6000 ? s[^6000..] : s;

    public static string FocusedFieldText()
    {
        try
        {
            var el = AutomationElement.FocusedElement;
            return el is null ? "" : FieldText(el);
        }
        catch { return ""; }
    }
}
