using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Japr.Core;
using Japr.Interop;

namespace Japr.UI;

public enum BarState { Idle, Listening, HandsFree, Processing, Message }

/// <summary>The floating pill. Never takes focus, so the target app keeps the caret. It sits on the monitor with the
/// active window, at the edge the user picked (drag it to move it); it shows on every virtual desktop.</summary>
public partial class DictationBar : Window
{
    const int Bars = 22;
    const double MarginDip = 14, DragThresholdPx = 5;
    readonly Rectangle[] _bars = new Rectangle[Bars];
    readonly double[] _levels = new double[Bars];
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
    readonly DispatcherTimer _hide = new();
    readonly Native.WinEventProc _winEvent;
    readonly List<IntPtr> _winEventHooks = new();
    DateTime _started;
    double _level;
    IntPtr _hwnd;
    bool _pressed, _dragging;
    Native.POINT _dragStart;
    Native.RECT _dragOrigin;

    public event Action? CancelClicked, StopClicked, StartHandsFreeClicked;
    /// <summary>Raised after the user drags the bar to a new edge or position.</summary>
    public event Action<BarEdge, double>? Moved;
    public BarState State { get; private set; } = BarState.Idle;
    public bool ShowWhenIdle { get; set; } = true;
    public BarEdge Edge { get; set; } = BarEdge.Bottom;
    public double Offset { get; set; } = 0.5;

    public DictationBar()
    {
        InitializeComponent();
        for (var i = 0; i < Bars; i++)
        {
            _bars[i] = new Rectangle { Width = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = Brushes.White };
            Canvas.SetLeft(_bars[i], i * 6);
            Wave.Children.Add(_bars[i]);
        }
        _tick.Tick += (_, _) => Animate();
        _hide.Tick += (_, _) => { _hide.Stop(); SetState(BarState.Idle); };
        _winEvent = (_, _, hwnd, idObject, _, _, _) =>
        {
            if (idObject == 0 && hwnd != _hwnd && hwnd == Native.GetForegroundWindow()) Place();
        };
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
            // Out-of-context events arrive on this (UI) thread's message loop.
            foreach (var ev in new[] { Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_MOVESIZEEND })
                _winEventHooks.Add(Native.SetWinEventHook(ev, ev, IntPtr.Zero, _winEvent, 0, 0, Native.WINEVENT_OUTOFCONTEXT));
            Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
        };
        ContentRendered += (_, _) => Place();
        Closed += (_, _) => { foreach (var h in _winEventHooks) Native.UnhookWinEvent(h); _winEventHooks.Clear(); };
        SizeChanged += (_, _) => Place();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        Pill.MouseMove += Pill_MouseMove;
        Pill.LostMouseCapture += (_, _) => { if (_pressed) EndPress(); };
    }

    /// <summary>Puts the bar at its edge on the monitor that has the active window (or the mouse).</summary>
    public void Place()
    {
        if (_hwnd == IntPtr.Zero || _dragging || !Native.GetWindowRect(_hwnd, out var r)) return;
        var fg = Native.GetForegroundWindow();
        IntPtr mon;
        if (fg != IntPtr.Zero && fg != _hwnd) mon = Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST);
        else { Native.GetCursorPos(out var p); mon = Native.MonitorFromPoint(p, Native.MONITOR_DEFAULTTONEAREST); }
        if (!TryWorkArea(mon, out var work, out var scale)) return;
        var (x, y) = BarPlacement.Position(work, r.Width, r.Height, Edge, Offset, MarginDip * scale);
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, (int)Math.Round(x), (int)Math.Round(y), 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    static bool TryWorkArea(IntPtr mon, out PxRect work, out double scale)
    {
        work = default;
        scale = 1;
        var info = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        if (mon == IntPtr.Zero || !Native.GetMonitorInfo(mon, ref info)) return false;
        var w = info.rcWork;
        work = new PxRect(w.Left, w.Top, w.Width, w.Height);
        if (Native.GetDpiForMonitor(mon, 0, out var dpi, out _) == 0 && dpi > 0) scale = dpi / 96.0;
        return true;
    }

    /// <summary>Tooltip on the idle pill, built from the user's current shortcuts.</summary>
    public void SetHint(string shortcuts) =>
        IdleDot.ToolTip = $"{shortcuts} · click to start hands-free · drag to move";

    public void PushLevel(double level) => _level = Math.Max(_level * 0.6, level);

    public void SetState(BarState state, string? message = null, bool command = false, int holdMs = 2600)
    {
        State = state;
        _hide.Stop();
        IdleDot.Visibility = state == BarState.Idle ? Visibility.Visible : Visibility.Collapsed;
        Active.Visibility = state is BarState.Listening or BarState.HandsFree ? Visibility.Visible : Visibility.Collapsed;
        Busy.Visibility = state == BarState.Processing ? Visibility.Visible : Visibility.Collapsed;
        Message.Visibility = state == BarState.Message ? Visibility.Visible : Visibility.Collapsed;
        StopBtn.Visibility = state == BarState.HandsFree ? Visibility.Visible : Visibility.Collapsed;
        ModeLabel.Visibility = command ? Visibility.Visible : Visibility.Collapsed;
        Pill.Padding = state == BarState.Idle ? new Thickness(6) : new Thickness(6);
        Pill.Opacity = state == BarState.Idle ? 0.55 : 1;

        if (state is BarState.Listening or BarState.HandsFree)
        {
            if (!_tick.IsEnabled) { _started = DateTime.Now; Array.Clear(_levels); _tick.Start(); }
        }
        else _tick.Stop();

        if (state == BarState.Processing) StartDots(); else StopDots();
        if (state == BarState.Message)
        {
            Message.Text = message ?? "";
            _hide.Interval = TimeSpan.FromMilliseconds(holdMs);
            _hide.Start();
        }

        if (state == BarState.Idle && !ShowWhenIdle) Hide();
        else if (!IsVisible) Show();
        Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
    }

    void Animate()
    {
        Array.Copy(_levels, 1, _levels, 0, Bars - 1);
        _levels[^1] = _level;
        _level *= 0.7;
        for (var i = 0; i < Bars; i++)
        {
            var h = 3 + _levels[i] * 26;
            _bars[i].Height = h;
            Canvas.SetTop(_bars[i], (30 - h) / 2);
            _bars[i].Opacity = 0.45 + _levels[i] * 0.55;
        }
        var t = DateTime.Now - _started;
        Timer.Text = $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    void StartDots()
    {
        var dots = new[] { D1, D2, D3 };
        for (var i = 0; i < 3; i++)
        {
            var a = new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(420))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(i * 140),
            };
            dots[i].BeginAnimation(OpacityProperty, a);
        }
    }

    void StopDots()
    {
        foreach (var d in new[] { D1, D2, D3 }) d.BeginAnimation(OpacityProperty, null);
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => CancelClicked?.Invoke();
    void Stop_Click(object sender, RoutedEventArgs e) => StopClicked?.Invoke();

    // A press that moves more than a few pixels is a drag; otherwise it is a click.
    void Pill_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_hwnd == IntPtr.Zero || !Native.GetWindowRect(_hwnd, out _dragOrigin)) return;
        Native.GetCursorPos(out _dragStart);
        _pressed = true;
        _dragging = false;
        Pill.CaptureMouse();
        e.Handled = true;
    }

    void Pill_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_pressed) return;
        Native.GetCursorPos(out var p);
        int dx = p.X - _dragStart.X, dy = p.Y - _dragStart.Y;
        if (!_dragging && Math.Abs(dx) + Math.Abs(dy) < DragThresholdPx) return;
        _dragging = true;
        Native.SetWindowPos(_hwnd, IntPtr.Zero, _dragOrigin.Left + dx, _dragOrigin.Top + dy, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    void Pill_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        var wasDrag = _dragging;
        EndPress();
        e.Handled = true;
        if (wasDrag) return;
        if (State == BarState.Idle) StartHandsFreeClicked?.Invoke();
        else if (State == BarState.Message) SetState(BarState.Idle);
    }

    void EndPress()
    {
        var wasDrag = _dragging;
        _pressed = false;
        _dragging = false;
        if (Pill.IsMouseCaptured) Pill.ReleaseMouseCapture();
        if (!wasDrag || !Native.GetWindowRect(_hwnd, out var r)) return;
        if (TryWorkArea(Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST), out var work, out _))
        {
            (Edge, Offset) = BarPlacement.Snap(work, new PxRect(r.Left, r.Top, r.Width, r.Height));
            Moved?.Invoke(Edge, Offset);
        }
        Place();
    }
}
