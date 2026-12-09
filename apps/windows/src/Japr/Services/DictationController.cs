using System.Windows;
using System.Windows.Threading;
using Japr.Core;
using Japr.Interop;
using Japr.UI;

namespace Japr.Services;

/// <summary>Runs one dictation end to end: hotkey → record → capture context → backend → paste → learn from edits.</summary>
public sealed class DictationController
{
    static readonly TimeSpan MaxRecording = TimeSpan.FromMinutes(6);
    const double SilencePeak = 0.012;
    /// <summary>Automatic retries stop after this many failures; manual retry from the hub always works.</summary>
    const int MaxAutoAttempts = 5;

    readonly MicRecorder _mic = new();
    readonly DictationBar _bar;
    readonly KeyboardHook _hook;
    readonly Func<AppSettings> _settings;
    readonly Func<IBackend?> _backend;
    readonly PendingStore _pending;
    readonly DispatcherTimer _limit = new() { Interval = MaxRecording };
    readonly DispatcherTimer _recoverTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    bool _recording, _command, _busy, _recovering;
    ForegroundInfo? _target;
    Task<DictationContext>? _context;
    // A failed recording that couldn't be saved to disk (or saving is off). Retried with PasteLast.
    (byte[] Wav, DictationContext Context, bool Command)? _unsaved;
    DateTimeOffset _lastSuccess = DateTimeOffset.MinValue;
    CancellationTokenSource? _learnCts;

    public string LastText { get; private set; } = "";
    public PendingStore Pending => _pending;
    public event Action? Completed;
    /// <summary>Raised when unsent recordings are added, retried or removed.</summary>
    public event Action? PendingChanged;

    public DictationController(DictationBar bar, KeyboardHook hook, Func<AppSettings> settings, Func<IBackend?> backend, PendingStore pending)
    {
        (_bar, _hook, _settings, _backend, _pending) = (bar, hook, settings, backend, pending);
        _mic.Level += l => _bar.Dispatcher.BeginInvoke(() => _bar.PushLevel(l));
        _hook.Action += OnHotkey;
        _bar.CancelClicked += () => { _hook.Machine.Reset(); Cancel("Cancelled"); };
        _bar.StopClicked += () => { _hook.Machine.Reset(); _ = Submit(); };
        _bar.StartHandsFreeClicked += () => { if (Start(false)) _bar.SetState(BarState.HandsFree); };
        _limit.Tick += (_, _) => { _hook.Machine.Reset(); _ = Submit(); };
        _recoverTimer.Tick += (_, _) => _ = RecoverAsync();
        _recoverTimer.Start();
    }

    void OnHotkey(HotkeyAction a)
    {
        switch (a)
        {
            case HotkeyAction.Start: Start(false); break;
            case HotkeyAction.StartCommand: Start(true); break;
            case HotkeyAction.StartHandsFree: if (Start(false)) _bar.SetState(BarState.HandsFree); break;
            case HotkeyAction.StartCommandHandsFree: if (Start(true)) _bar.SetState(BarState.HandsFree, command: true); break;
            case HotkeyAction.Discard: if (_recording) Cancel(null); break;
            case HotkeyAction.SwitchToCommand:
                if (_recording) { _command = true; _bar.SetState(_bar.State, command: true); RecaptureForCommand(); }
                break;
            case HotkeyAction.LatchHandsFree: if (_recording) _bar.SetState(BarState.HandsFree, command: _command); break;
            case HotkeyAction.Submit: _ = Submit(); break;
            case HotkeyAction.Cancel: Cancel(_recording ? "Cancelled" : null); break;
            case HotkeyAction.PasteLast: _ = PasteLastOrRetry(); break;
        }
    }

    bool Start(bool command)
    {
        if (_recording) return false;
        if (_busy) { _hook.Machine.Reset(); _bar.SetState(BarState.Message, "Still working on the last one…", holdMs: 1500); return false; }
        if (!_settings().IsConfigured || _backend() is null)
        {
            _hook.Machine.Reset();
            _bar.SetState(BarState.Message, "Set up a connection first: open Japr → Settings");
            Sounds.Error();
            return false;
        }
        _learnCts?.Cancel();
        _target = ContextReader.Foreground();
        try { _mic.Start(_settings().MicrophoneIndex); }
        catch (Exception e)
        {
            _hook.Machine.Reset();
            _bar.SetState(BarState.Message, e.Message, holdMs: 5000);
            Sounds.Error();
            Log.Info($"mic: {e.Message}");
            return false;
        }
        _recording = true;
        _command = command;
        Log.Info($"start {(command ? "command" : "dictation")} app={Categorizer.NormaliseApp(_target.Exe)}");
        // Read the field while the user talks so it adds no latency at the end.
        _context = ContextReader.CaptureAsync(_target, command);
        Sounds.Start();
        _bar.SetState(BarState.Listening, command: command);
        _limit.Start();
        return true;
    }

    void RecaptureForCommand()
    {
        if (_target != null) _context = ContextReader.CaptureAsync(_target, true);
    }

    void Cancel(string? message)
    {
        _limit.Stop();
        if (_recording)
        {
            _recording = false;
            _mic.Stop();
            Sounds.Stop();
        }
        if (message != null) _bar.SetState(BarState.Message, message, holdMs: 900);
        else if (!_busy && _bar.State != BarState.Message) _bar.SetState(BarState.Idle);
    }

    async Task Submit()
    {
        if (!_recording) return;
        _limit.Stop();
        _recording = false;
        var (samples, peak) = _mic.Stop();
        Sounds.Stop();
        if (samples.Length < WavEncoder.SampleRate / 3 || peak < SilencePeak)
        {
            Log.Info(peak < SilencePeak ? "skipped: no sound from the microphone" : "skipped: too short");
            _bar.SetState(BarState.Message, peak < SilencePeak ? "Didn't hear anything. Check your microphone." : "Too short", holdMs: 1600);
            return;
        }
        var wav = WavEncoder.Encode(samples);
        var ctx = _context != null ? await _context : new DictationContext();
        ctx.Language = string.IsNullOrWhiteSpace(_settings().Language) ? null : _settings().Language;
        await Run(wav, ctx, _command);
    }

    async Task Run(byte[] wav, DictationContext ctx, bool command, string? pendingId = null)
    {
        var backend = _backend();
        if (backend is null)
        {
            if (pendingId is null) SaveFailed(wav, ctx, command, "Not connected");
            return;
        }
        _busy = true;
        _bar.SetState(BarState.Processing);
        try
        {
            if (command && string.IsNullOrEmpty(ctx.SelectedText) && pendingId is null)
                ctx.SelectedText = await TextInjector.CopySelectionAsync();
            var res = command ? await backend.CommandAsync(wav, ctx) : await backend.DictateAsync(wav, ctx);
            _lastSuccess = DateTimeOffset.Now;
            if (pendingId != null) { _pending.Remove(pendingId); PendingChanged?.Invoke(); }
            if (string.IsNullOrWhiteSpace(res.Text))
            {
                _bar.SetState(BarState.Message, "Didn't catch that", holdMs: 1400);
                return;
            }
            LastText = res.Text;
            var before = ContextReader.FocusedFieldText();
            await TextInjector.PasteAsync(res.Text, res.Action == "enter", _settings().RestoreClipboard);
            _bar.SetState(BarState.Idle);
            Log.Info($"ok {(command ? "command" : "dictation")} app={Categorizer.NormaliseApp(ctx.App)} cat={res.Category} " +
                     $"stt={res.SttMs:0}ms llm={res.LlmMs:0}ms words={TextRules.CountWords(res.Text)}");
            if (_settings().LearnFromEdits && !command && res.Action != "enter") WatchForEdits(backend, res.Text);
        }
        catch (Exception e)
        {
            Log.Info($"error: {e.Message}");
            if (pendingId != null) { _pending.MarkFailed(pendingId, e.Message); PendingChanged?.Invoke(); }
            else SaveFailed(wav, ctx, command, e.Message);
            Sounds.Error();
            _bar.SetState(BarState.Message, RetryHint(e.Message), holdMs: 7000);
        }
        finally
        {
            _busy = false;
            Completed?.Invoke();
        }
        if (_lastSuccess > DateTimeOffset.Now.AddSeconds(-5) && _pending.Count > 0) _ = RecoverAsync();
    }

    void SaveFailed(byte[] wav, DictationContext ctx, bool command, string error)
    {
        _unsaved = null;
        if (_settings().KeepFailedRecordings)
        {
            try
            {
                var item = _pending.Add(wav, ctx, command, error);
                Log.Info($"saved unsent recording {item.Id} ({item.Seconds:0.0}s)");
                PendingChanged?.Invoke();
                return;
            }
            catch (Exception e) { Log.Info($"couldn't save unsent recording: {e.Message}"); }
        }
        _unsaved = (wav, ctx, command);
    }

    async Task PasteLastOrRetry()
    {
        if (_busy || _recording) return;
        if (_unsaved is { } u)
        {
            _unsaved = null;
            await Run(u.Wav, u.Context, u.Command);
            return;
        }
        // Retry the newest unsent recording, unless something has gone through since it failed.
        if (_pending.List().FirstOrDefault() is { } item && item.When > _lastSuccess && _pending.Load(item.Id) is { } p)
        {
            await Run(p.Wav, p.Context, p.Info.Command, item.Id);
            return;
        }
        if (LastText.Length > 0) await TextInjector.PasteAsync(LastText, false, _settings().RestoreClipboard);
    }

    /// <summary>
    /// Sends unsent recordings once the backend is reachable. Results go to history and the last result
    /// (paste with PasteLast) instead of being typed into whatever has focus now.
    /// </summary>
    public async Task<int> RecoverAsync(bool includeGivenUp = false)
    {
        if (_recovering || _recording || _busy || _backend() is not { } backend) return 0;
        var items = _pending.List().Where(i => includeGivenUp || i.Attempts < MaxAutoAttempts).OrderBy(i => i.When).ToList();
        if (items.Count == 0) return 0;
        _recovering = true;
        var done = 0;
        try
        {
            try { await backend.CheckAsync(); }
            catch { return 0; }
            foreach (var item in items)
            {
                if (_recording || _busy) break;
                try
                {
                    if (await TranscribeAsync(backend, item.Id) is { Length: > 0 } text) LastText = text;
                    done++;
                }
                catch (Exception e)
                {
                    Log.Info($"recover {item.Id}: {e.Message}");
                    break;
                }
            }
        }
        finally
        {
            _recovering = false;
            PendingChanged?.Invoke();
            Completed?.Invoke();
        }
        if (done > 0)
        {
            Log.Info($"recovered {done} unsent recording(s)");
            var paste = _settings().Shortcuts.Chord(ShortcutAction.PasteLast);
            var msg = $"Recovered {done} recording{(done == 1 ? "" : "s")} · see History" + (paste is null ? "" : $" · {paste.ToDisplayString()} to paste");
            if (!_recording && !_busy) _bar.SetState(BarState.Message, msg, holdMs: 6000);
        }
        return done;
    }

    /// <summary>Retries one unsent recording and copies the result to the clipboard.</summary>
    public async Task<string?> RetryToClipboardAsync(string id)
    {
        if (_backend() is not { } backend) throw new InvalidOperationException("Not connected");
        try
        {
            var text = await TranscribeAsync(backend, id);
            if (text is { Length: > 0 })
            {
                LastText = text;
                TextInjector.TrySetClipboard(text);
            }
            return text;
        }
        finally
        {
            PendingChanged?.Invoke();
            Completed?.Invoke();
        }
    }

    async Task<string?> TranscribeAsync(IBackend backend, string id)
    {
        if (_pending.Load(id) is not { } p)
        {
            _pending.Remove(id); // unreadable, e.g. encrypted under another Windows account
            return null;
        }
        try
        {
            var res = p.Info.Command ? await backend.CommandAsync(p.Wav, p.Context) : await backend.DictateAsync(p.Wav, p.Context);
            _pending.Remove(id);
            _lastSuccess = DateTimeOffset.Now;
            return res.Text;
        }
        catch (Exception e)
        {
            _pending.MarkFailed(id, e.Message);
            throw;
        }
    }

    /// <summary>Wispr-style learning: if the user fixes a word we inserted within ~20 s, add the fix to the dictionary.</summary>
    void WatchForEdits(IBackend backend, string inserted)
    {
        var cts = new CancellationTokenSource();
        _learnCts = cts;
        var hwnd = Interop.Native.GetForegroundWindow();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(700, cts.Token);
                var baseline = ContextReader.FocusedFieldText();
                if (!baseline.Contains(inserted)) return;
                var last = baseline;
                for (var i = 0; i < 10 && !cts.IsCancellationRequested; i++)
                {
                    await Task.Delay(2000, cts.Token);
                    if (Interop.Native.GetForegroundWindow() != hwnd) break;
                    var now = ContextReader.FocusedFieldText();
                    if (now.Length > 0) last = now;
                }
                var diff = TextRules.Diff(baseline, last);
                if (diff is null) return;
                var (old, @new, _) = diff.Value;
                if (old.Length == 0 || old.Length > 80 || !inserted.Contains(old.Trim())) return;
                var learned = await backend.LearnAsync(old, @new);
                if (learned.Count > 0)
                {
                    Log.Info($"learned {string.Join(", ", learned)}");
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                        _bar.SetState(BarState.Message, $"Added to dictionary: {string.Join(", ", learned)}", holdMs: 2200));
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Log.Info($"learn: {e.Message}"); }
        });
    }

    static string Short(string s) => s.Length > 140 ? s[..140] + "…" : s;

    string RetryHint(string error)
    {
        var paste = _settings().Shortcuts.Chord(ShortcutAction.PasteLast);
        return paste is null ? Short(error) : $"{Short(error)}  ·  {paste.ToDisplayString()} to retry";
    }
}
