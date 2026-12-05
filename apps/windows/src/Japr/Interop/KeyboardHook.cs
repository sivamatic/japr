using System.Diagnostics;
using System.Runtime.InteropServices;
using Japr.Core;
using static Japr.Interop.Native;

namespace Japr.Interop;

/// <summary>Global low-level keyboard hook that feeds <see cref="HotkeyMachine"/>. Runs on its own thread with its own
/// message loop: Windows silently removes a low-level hook whose thread stops answering (clipboard waits, UI Automation
/// calls and layout on the UI thread could do that), so the hook must never share a thread with other work.
/// Actions are posted to the UI dispatcher.</summary>
public sealed class KeyboardHook : IDisposable
{
    const ushort VK_MASK = 0xE8; // unassigned key; stops Windows opening Start when Win is released after a chord
    const uint WM_REINSTALL = WM_APP + 1;
    readonly LowLevelKeyboardProc _proc;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly System.Windows.Threading.Dispatcher _ui;
    Thread? _thread;
    uint _threadId;
    IntPtr _hook;
    volatile ChordRecorder? _recorder;
    volatile bool _practice;

    public HotkeyMachine Machine { get; } = new();
    public event Action<HotkeyAction>? Action;

    /// <summary>While set, every key is swallowed and fed here instead of the machine (the Shortcuts page uses it).</summary>
    public ChordRecorder? Recorder => _recorder;
    public event Action<KeyChord?>? RecorderLive;
    public event Action<KeyChord>? Recorded;

    /// <summary>While on, shortcuts are detected but reported to <see cref="PracticeAction"/>; nothing is recorded.</summary>
    public bool Practice { get => _practice; set => _practice = value; }
    public event Action<HotkeyAction>? PracticeAction;

    public void StartRecording() { _recorder = new ChordRecorder(); Machine.ClearKeys(); }
    public void StopRecording() { _recorder = null; Machine.ClearKeys(); }

    /// <summary>Create on the UI thread; events are raised there.</summary>
    public KeyboardHook()
    {
        _proc = Callback;
        _ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    }

    public void Install()
    {
        if (_thread != null) return;
        using var ready = new ManualResetEventSlim();
        var error = 0;
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            PeekMessage(out _, IntPtr.Zero, 0, 0, PM_NOREMOVE); // creates the message queue before anyone posts to it
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) error = Marshal.GetLastWin32Error();
            ready.Set();
            if (error != 0) return;
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.hwnd == IntPtr.Zero && msg.message == WM_REINSTALL) ReinstallHere();
                else { TranslateMessage(ref msg); DispatchMessage(ref msg); }
            }
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }) { IsBackground = true, Name = "keyboard-hook", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        ready.Wait();
        if (error != 0)
        {
            _thread = null;
            throw new InvalidOperationException($"Keyboard hook failed ({error})");
        }
    }

    /// <summary>Windows silently removes a low-level hook that times out, so re-register it after unlock or resume.
    /// The new hook goes in before the old one comes out, so no key is missed.</summary>
    public void Reinstall()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_REINSTALL, IntPtr.Zero, IntPtr.Zero);
    }

    void ReinstallHere()
    {
        var old = _hook;
        var fresh = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (fresh == IntPtr.Zero) return;
        _hook = fresh;
        if (old != IntPtr.Zero) UnhookWindowsHookEx(old);
        Machine.ClearKeys();
    }

    IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if ((k.flags & LLKHF_INJECTED) == 0)
            {
                var down = (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN;
                if (_recorder is { } rec)
                {
                    var chord = rec.Feed((int)k.vkCode, down);
                    var live = rec.Live;
                    if (chord != null)
                    {
                        _recorder = null;
                        Machine.ClearKeys();
                        _ui.BeginInvoke(() => Recorded?.Invoke(chord));
                    }
                    else _ui.BeginInvoke(() => RecorderLive?.Invoke(live));
                    // Swallowing Win on both edges keeps Start closed; while recording, keys belong to us.
                    return 1;
                }
                if (down) Machine.PruneKeys(vk => (GetAsyncKeyState(vk) & 0x8000) != 0, (int)k.vkCode);
                var output = Machine.Process((int)k.vkCode, down, _clock.ElapsedMilliseconds);
                if (output.Mask) SendKeys((VK_MASK, false), (VK_MASK, true));
                if (output.Action != HotkeyAction.None)
                {
                    var a = output.Action;
                    var practice = _practice;
                    _ui.BeginInvoke(() => (practice ? PracticeAction : Action)?.Invoke(a));
                }
                if (output.Swallow) return 1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread?.Join(1000);
        _thread = null;
        _threadId = 0;
    }
}
