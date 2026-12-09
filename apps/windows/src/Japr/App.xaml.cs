using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Japr.Core;
using Japr.Interop;
using Japr.Services;
using Japr.UI;
using Forms = System.Windows.Forms;

namespace Japr;

public partial class App : Application
{
    const string MutexName = @"Local\Japr.SingleInstance";
    const string ShowEventName = @"Local\Japr.Show";

    readonly DpapiProtector _protector = new();
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };
    Mutex? _mutex;
    EventWaitHandle? _showEvent;
    KeyboardHook? _hook;
    DictationBar? _bar;
    DictationController? _controller;
    Forms.NotifyIcon? _tray;
    Forms.ToolStripMenuItem? _pauseItem;
    HubWindow? _hub;

    public AppSettings Settings { get; private set; } = new();
    public IBackend? Backend { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _mutex = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            // Second launch: ask the running copy to open its window, then exit.
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown();
            return;
        }
        DispatcherUnhandledException += (_, ev) => { Log.Info($"unhandled: {ev.Exception}"); ev.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => Log.Info($"fatal: {ev.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, ev) => { Log.Info($"task: {ev.Exception.Message}"); ev.SetObserved(); };

        Settings = AppSettings.Load(Paths.Settings, _protector);
        ApplyTheme(Settings.Theme);
        ApplySettings();
        // Keeps the sign-in entry pointing at this exe if it moved or the settings came from another install.
        StartupRegistration.Apply(Settings.StartAtLogin);

        _bar = new DictationBar { ShowWhenIdle = Settings.ShowBarWhenIdle, Edge = Settings.BarEdge, Offset = Settings.BarOffset };
        _bar.SetHint(Settings.Shortcuts.Summary());
        _bar.Moved += (edge, offset) =>
        {
            Settings.BarEdge = edge;
            Settings.BarOffset = offset;
            Settings.Save(Paths.Settings, _protector);
        };
        _bar.Show();
        _bar.SetState(BarState.Idle);
        _hook = new KeyboardHook();
        _hook.Machine.Configure(Settings.Shortcuts);
        _hook.Install();
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, ev) =>
        {
            if (ev.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.ConsoleConnect or Microsoft.Win32.SessionSwitchReason.RemoteConnect)
                Dispatcher.BeginInvoke(() => { _hook.Reinstall(); Log.Info($"keyboard hook renewed ({ev.Reason})"); });
        };
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, ev) =>
        {
            if (ev.Mode == Microsoft.Win32.PowerModes.Resume)
                Dispatcher.BeginInvoke(() => { _hook.Reinstall(); Log.Info("keyboard hook renewed (resume)"); });
        };
        var pending = new PendingStore(Paths.Pending, _protector);
        try { if (pending.Prune() is > 0 and var n) Log.Info($"pruned {n} old unsent recording(s)"); }
        catch (Exception ex) { Log.Info($"prune: {ex.Message}"); }
        _controller = new DictationController(_bar, _hook, () => Settings, () => Backend, pending);
        _controller.Completed += () => { if (_hub?.IsVisible == true) _ = _hub.RefreshAsync(); };
        _controller.PendingChanged += () => _hub?.LoadPending();
        var firstRecover = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        firstRecover.Tick += (_, _) => { firstRecover.Stop(); _ = _controller.RecoverAsync(); };
        firstRecover.Start();
        CreateTray();

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var listener = new Thread(() =>
        {
            while (_showEvent.WaitOne()) Dispatcher.BeginInvoke(() => OpenHub());
        }) { IsBackground = true, Name = "show-listener" };
        listener.Start();

        Log.Info($"started v{typeof(App).Assembly.GetName().Version} mode={Settings.Mode} configured={Settings.IsConfigured}");
        var background = e.Args.Contains("--background", StringComparer.OrdinalIgnoreCase);
        if (!background || !Settings.IsConfigured) OpenHub(Settings.IsConfigured ? "Home" : "Settings");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hook?.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        _mutex?.Dispose();
        base.OnExit(e);
    }

    public void SaveSettings()
    {
        Settings.Save(Paths.Settings, _protector);
        StartupRegistration.Apply(Settings.StartAtLogin);
        ApplySettings();
    }

    void ApplySettings()
    {
        Sounds.Enabled = Settings.Sounds;
        if (_bar != null)
        {
            _bar.ShowWhenIdle = Settings.ShowBarWhenIdle;
            (_bar.Edge, _bar.Offset) = (Settings.BarEdge, Settings.BarOffset);
            _bar.SetState(_bar.State == BarState.Idle ? BarState.Idle : _bar.State);
        }
        Backend = Settings.IsConfigured ? Settings.CreateBackend(_http, Paths.LocalStore) : null;
        if (Backend is DirectBackend { SpeechToText: LocalParakeet parakeet })
            _ = parakeet.WarmUpAsync().ContinueWith(t => Log.Info($"speech model warm-up: {t.Exception?.GetBaseException().Message}"), TaskContinuationOptions.OnlyOnFaulted);
        ApplyShortcuts();
    }

    /// <summary>Applies Settings.Shortcuts to the keyboard hook and the tray tooltip.</summary>
    public void ApplyShortcuts()
    {
        _hook?.Machine.Configure(Settings.Shortcuts);
        _bar?.SetHint(Settings.Shortcuts.Summary());
        if (_tray != null) _tray.Text = TrayText();
    }

    // NotifyIcon tooltips are limited to 127 characters.
    string TrayText()
    {
        var t = $"Japr — {Settings.Shortcuts.Summary()}";
        return t.Length <= 127 ? t : t[..126] + "…";
    }

    /// <summary>Saves shortcut changes without touching the connection.</summary>
    public void SaveShortcuts(ShortcutSettings s)
    {
        Settings.Shortcuts = s.Clone();
        Settings.Save(Paths.Settings, _protector);
        ApplyShortcuts();
    }

    public KeyboardHook? Hook => _hook;
    public DictationController? Controller => _controller;

    public void SetTheme(string theme)
    {
        Settings.Theme = theme;
        ApplyTheme(theme);
        Settings.Save(Paths.Settings, _protector);
    }

    void ApplyTheme(string theme)
    {
        var dicts = Resources.MergedDictionaries;
        var uri = new Uri(theme == "dark" ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative);
        dicts[0] = new ResourceDictionary { Source = uri };
    }

    public void OpenHub(string? page = null)
    {
        if (_hub is null)
        {
            _hub = new HubWindow(this);
            _hub.Closed += (_, _) => _hub = null;
            _hub.Show();
        }
        else if (!Native.IsOnCurrentDesktop(new System.Windows.Interop.WindowInteropHelper(_hub).Handle))
        {
            // Activate() alone leaves it on the other virtual desktop; showing it again brings it to this one.
            _hub.Hide();
            _hub.Show();
        }
        if (_hub.WindowState == WindowState.Minimized) _hub.WindowState = WindowState.Normal;
        _hub.Activate();
        if (page != null) _hub.ShowPage(page);
    }

    void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Japr", null, (_, _) => OpenHub());
        menu.Items.Add("Copy last result", null, (_, _) =>
        {
            var text = _controller?.LastText ?? "";
            if (text.Length > 0) TextInjector.TrySetClipboard(text);
        });
        _pauseItem = new Forms.ToolStripMenuItem("Pause dictation", null, (_, _) => TogglePause());
        menu.Items.Add(_pauseItem);
        menu.Items.Add("Shortcuts", null, (_, _) => OpenHub("Shortcuts"));
        menu.Items.Add("Settings", null, (_, _) => OpenHub("Settings"));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Shutdown());

        _tray = new Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = TrayText(),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, ev) => { if (ev.Button == Forms.MouseButtons.Left) OpenHub(); };
    }

    void TogglePause()
    {
        if (_hook is null || _pauseItem is null) return;
        _hook.Machine.Enabled = !_hook.Machine.Enabled;
        _hook.Machine.Reset();
        _pauseItem.Checked = !_hook.Machine.Enabled;
        _bar?.SetState(BarState.Message, _hook.Machine.Enabled ? "Dictation on" : "Dictation paused", holdMs: 1200);
    }

    static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var info = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (info != null) return new System.Drawing.Icon(info.Stream, Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception e) { Log.Info($"icon: {e.Message}"); }
        return System.Drawing.SystemIcons.Application;
    }
}
