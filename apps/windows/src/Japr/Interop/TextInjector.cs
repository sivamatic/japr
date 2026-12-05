using System.Windows;
using static Japr.Interop.Native;

namespace Japr.Interop;

/// <summary>Inserts text into whatever app has focus: clipboard + Ctrl+V (works everywhere, including terminals and
/// Electron apps), then restores the user's clipboard. Must run on the UI (STA) thread.</summary>
public static class TextInjector
{
    const ushort VK_CONTROL = 0x11, VK_V = 0x56, VK_C = 0x43, VK_RETURN = 0x0D;
    static readonly int[] HeldKeys = { 0x5B, 0x5C, 0x12, 0x10 }; // LWin, RWin, Alt, Shift

    /// <summary>Waits until the user lets go of Win/Alt/Shift, otherwise Ctrl+V would become Win+V etc.</summary>
    public static async Task WaitForModifiersReleased(int timeoutMs = 1500)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (HeldKeys.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0) && Environment.TickCount64 < until)
            await Task.Delay(15);
    }

    public static async Task PasteAsync(string text, bool pressEnter, bool restoreClipboard)
    {
        await WaitForModifiersReleased();
        string? saved = null;
        if (restoreClipboard)
            try { if (Clipboard.ContainsText()) saved = Clipboard.GetText(); } catch { }

        if (!TrySetClipboard(text)) throw new InvalidOperationException("Clipboard is busy; text kept for Alt+Shift+Z");
        var ctrlHeld = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
        if (ctrlHeld) SendKeys((VK_V, false), (VK_V, true));
        else SendKeys((VK_CONTROL, false), (VK_V, false), (VK_V, true), (VK_CONTROL, true));
        if (pressEnter)
        {
            await Task.Delay(60);
            SendKeys((VK_RETURN, false), (VK_RETURN, true));
        }
        // Give the target app time to read the clipboard before restoring it.
        await Task.Delay(350);
        if (saved != null) TrySetClipboard(saved);
    }

    /// <summary>Fallback for Command Mode when UI Automation can't see the selection: copy it with Ctrl+C.</summary>
    public static async Task<string> CopySelectionAsync()
    {
        await WaitForModifiersReleased();
        string? saved = null;
        try { if (Clipboard.ContainsText()) saved = Clipboard.GetText(); } catch { }
        var before = GetClipboardSequenceNumber();
        SendKeys((VK_CONTROL, false), (VK_C, false), (VK_C, true), (VK_CONTROL, true));
        for (var i = 0; i < 20 && GetClipboardSequenceNumber() == before; i++) await Task.Delay(15);
        if (GetClipboardSequenceNumber() == before) return "";
        string copied = "";
        try { copied = Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch { }
        if (saved != null) TrySetClipboard(saved);
        return copied;
    }

    public static bool TrySetClipboard(string text)
    {
        for (var i = 0; i < 10; i++)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                return true;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                Thread.Sleep(30);
            }
        }
        return false;
    }
}
