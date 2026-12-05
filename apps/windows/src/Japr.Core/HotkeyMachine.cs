namespace Japr.Core;

public enum HotkeyAction
{
    None, Start, StartCommand, StartHandsFree, StartCommandHandsFree, SwitchToCommand, LatchHandsFree, Submit, Cancel,
    /// <summary>An accidental tap or the start of another shortcut: stop quietly, no message.</summary>
    Discard,
    PasteLast,
}

/// <param name="Mask">Send a harmless key so Windows does not open Start (Win) or the menu bar (Alt) on release.</param>
public readonly record struct HotkeyOutput(HotkeyAction Action, bool Swallow = false, bool Mask = false);

/// <summary>Turns raw key events from the low-level keyboard hook into dictation actions, using the user's
/// <see cref="ShortcutSettings"/>. Pure and clock-driven so it can be unit tested.</summary>
public sealed class HotkeyMachine
{
    public const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_CAPITAL = 0x14, VK_ESCAPE = 0x1B, VK_SPACE = 0x20;
    public const int VK_C = 0x43, VK_Z = 0x5A, VK_F13 = 0x7C;
    public const int VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1, VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3;
    public const int VK_LMENU = 0xA4, VK_RMENU = 0xA5;

    /// <summary>A key that is not part of the shortcut, pressed this soon after starting, means the user was typing
    /// another shortcut (Ctrl+Win+D, Right Ctrl+C), so the recording is dropped.</summary>
    const int ForeignKeyGraceMs = 600;

    enum State { Idle, Holding, Latched }

    readonly object _gate = new();
    readonly HashSet<int> _down = new(), _swallowUp = new(), _mask = new();
    State _state = State.Idle;
    long _startMs;
    bool _command;
    KeyChord? _holdChord;

    ShortcutSettings _s = new();
    KeyChord? _dictate, _lock, _handsFree, _commandChord, _cancel, _pasteLast;

    // Double-tap tracking for the hands-free chord.
    long _tapDownMs, _lastTapUpMs = long.MinValue / 2;
    bool _tapClean, _tapArmed;

    public HotkeyMachine(ShortcutSettings? settings = null) => Configure(settings ?? new ShortcutSettings());

    public bool Enabled { get => _enabled; set => _enabled = value; }
    volatile bool _enabled = true;
    public bool Active => _state != State.Idle;
    public bool HandsFree => _state == State.Latched;
    public ShortcutSettings Settings => _s;

    /// <summary>Applies new shortcuts. Unknown keys turn that shortcut off; a broken Dictate falls back to the default.</summary>
    public void Configure(ShortcutSettings s)
    {
        lock (_gate)
        {
            _s = s.Clone();
            _dictate = KeyChord.Parse(s.Dictate) ?? KeyChord.Parse(new ShortcutSettings().Dictate);
            _lock = KeyChord.Parse(s.LockHandsFree);
            _handsFree = KeyChord.Parse(s.HandsFree);
            _commandChord = KeyChord.Parse(s.Command);
            _cancel = KeyChord.Parse(s.Cancel);
            _pasteLast = KeyChord.Parse(s.PasteLast);
            Reset();
        }
    }

    /// <summary>Called when the app stops or cancels a recording on its own (bar buttons, time limit, errors).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _state = State.Idle;
            _tapArmed = false;
            _lastTapUpMs = long.MinValue / 2;
        }
    }

    /// <summary>Forgets which keys are down. Used after the recorder has had the keyboard, since the machine missed those events.</summary>
    public void ClearKeys()
    {
        lock (_gate)
        {
            _down.Clear();
            _swallowUp.Clear();
            _mask.Clear();
            Reset();
        }
    }

    /// <summary>Drops keys the machine thinks are down but the OS says are up. Key-ups are lost when the
    /// secure desktop takes the keyboard (Win+L, Ctrl+Alt+Del, UAC); a ghost key would block every exact chord.</summary>
    public void PruneKeys(Func<int, bool> isHeld, int except)
    {
        lock (_gate)
        {
            _down.RemoveWhere(k => k != except && !isHeld(k));
            _swallowUp.RemoveWhere(k => !_down.Contains(k));
            _mask.RemoveWhere(k => !_down.Contains(k));
        }
    }

    bool Toggle => _s.DictateTrigger == ShortcutTrigger.Toggle;
    bool DoubleTapHandsFree => _handsFree != null && _s.HandsFreeTrigger == ShortcutTrigger.DoubleTap;
    static bool Exact(KeyChord? c, HashSet<int> down) => c != null && c.IsHeldExactly(down);

    /// <summary>Thread-safe: the keyboard hook calls this on its own thread while the UI thread may reset or reconfigure.</summary>
    public HotkeyOutput Process(int vk, bool isDown, long nowMs)
    {
        lock (_gate) return ProcessLocked(vk, isDown, nowMs);
    }

    HotkeyOutput ProcessLocked(int vk, bool isDown, long nowMs)
    {
        var repeat = isDown && _down.Contains(vk);
        if (isDown) _down.Add(vk); else _down.Remove(vk);

        if (!isDown)
        {
            var o = Enabled ? Release(vk, nowMs) : default;
            if (_swallowUp.Remove(vk)) o = o with { Swallow = true };
            if (_mask.Remove(vk)) o = o with { Mask = true };
            return o;
        }
        if (!Enabled) return default;
        if (repeat) return _swallowUp.Contains(vk) ? new(HotkeyAction.None, true) : default;
        var output = Press(vk, nowMs);
        if (output.Action != HotkeyAction.None)
            foreach (var k in _down) if (KeyChord.IsWinOrAltVk(k)) _mask.Add(k);
        // Modifiers are never swallowed: Windows has already seen other keys go down and must see them come up.
        if (output.Swallow && !KeyChord.IsModifierVk(vk)) _swallowUp.Add(vk);
        else if (output.Swallow) output = output with { Swallow = false };
        return output;
    }

    HotkeyOutput Press(int vk, long now)
    {
        if (DoubleTapHandsFree && !_handsFree!.Covers(vk))
        {
            _tapClean = false;
            _lastTapUpMs = long.MinValue / 2;
        }
        switch (_state)
        {
            case State.Idle:
                if (Exact(_commandChord, _down)) return Begin(true, now);
                if (DoubleTapHandsFree && Exact(_handsFree, _down))
                {
                    if (now - _lastTapUpMs <= _s.DoubleTapMs)
                    {
                        _lastTapUpMs = long.MinValue / 2;
                        _state = State.Latched;
                        _command = false;
                        return Out(HotkeyAction.StartHandsFree);
                    }
                    _tapArmed = true;
                    _tapClean = true;
                    _tapDownMs = now;
                }
                if (Exact(_dictate, _down)) return Begin(false, now);
                if (!DoubleTapHandsFree && Exact(_handsFree, _down))
                {
                    _state = State.Latched;
                    _command = false;
                    return Out(HotkeyAction.StartHandsFree);
                }
                if (Exact(_pasteLast, _down)) return Out(HotkeyAction.PasteLast);
                return default;

            case State.Holding:
                if (_lock != null && _lock.Covers(vk) && _lock.IsHeld(_down))
                {
                    _state = State.Latched;
                    return Out(HotkeyAction.LatchHandsFree);
                }
                if (!_command && Exact(_commandChord, _down))
                {
                    _command = true;
                    return new(HotkeyAction.SwitchToCommand);
                }
                if (_cancel != null && _cancel.Covers(vk) && _cancel.IsHeld(_down)) return Stop(HotkeyAction.Cancel);
                if (!KeyChord.IsModifierVk(vk) && _holdChord?.Covers(vk) != true && !(_commandChord?.Covers(vk) ?? false)
                    && now - _startMs < ForeignKeyGraceMs)
                    return new(StopQuietly());
                return default;

            case State.Latched:
                if (_cancel != null && _cancel.Covers(vk) && _cancel.IsHeld(_down)) return Stop(HotkeyAction.Cancel);
                if (Exact(_dictate, _down) || Exact(_handsFree, _down) || (_command && Exact(_commandChord, _down)))
                {
                    _tapArmed = false;
                    return Stop(HotkeyAction.Submit);
                }
                return default;
        }
        return default;
    }

    HotkeyOutput Begin(bool command, long now)
    {
        _command = command;
        _startMs = now;
        if (Toggle)
        {
            _state = State.Latched;
            return Out(command ? HotkeyAction.StartCommandHandsFree : HotkeyAction.StartHandsFree);
        }
        _state = State.Holding;
        // Ctrl+Alt+Win started from Ctrl+Win: letting go of Alt alone should not end the recording.
        _holdChord = command && _dictate != null && _commandChord!.Contains(_dictate) ? _dictate : command ? _commandChord : _dictate;
        return Out(command ? HotkeyAction.StartCommand : HotkeyAction.Start);
    }

    HotkeyOutput Release(int vk, long now)
    {
        if (_tapArmed && _handsFree!.Covers(vk))
        {
            _tapArmed = false;
            _lastTapUpMs = _tapClean && now - _tapDownMs <= _s.DoubleTapMs ? now : long.MinValue / 2;
        }
        if (_state == State.Holding && _holdChord!.Covers(vk))
        {
            _state = State.Idle;
            // With double-tap on the same keys, the first tap must not try to insert anything.
            var minHold = DoubleTapHandsFree && _handsFree!.Equals(_dictate) ? Math.Max(_s.MinHoldMs, _s.DoubleTapMs) : _s.MinHoldMs;
            return new(now - _startMs < minHold ? HotkeyAction.Discard : HotkeyAction.Submit);
        }
        return default;
    }

    HotkeyAction StopQuietly()
    {
        _state = State.Idle;
        return HotkeyAction.Discard;
    }

    HotkeyOutput Stop(HotkeyAction a)
    {
        _state = State.Idle;
        return Out(a);
    }

    static HotkeyOutput Out(HotkeyAction a) => new(a, Swallow: true);
}
