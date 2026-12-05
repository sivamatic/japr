using System.Text.Json.Serialization;

namespace Japr.Core;

/// <summary>How a shortcut is performed. Hold: keep the keys down while talking. Toggle: press once to start, again to finish.
/// DoubleTap: tap the keys twice quickly.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ShortcutTrigger { Hold, Toggle, DoubleTap }

public enum ShortcutAction { Dictate, LockHandsFree, HandsFree, Command, Cancel, PasteLast }

public enum Severity { Info, Warning, Error }

public sealed record ShortcutIssue(ShortcutAction Action, Severity Severity, string Message);

/// <summary>A set of keys pressed together, such as "Ctrl+Win" or "RightAlt". Plain modifiers (Ctrl, Alt, Shift, Win)
/// match either side; "LeftCtrl" or "RightAlt" match one side only.</summary>
public sealed class KeyChord : IEquatable<KeyChord>
{
    static readonly Dictionary<string, int[]> Modifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = new[] { 0x11, 0xA2, 0xA3 }, ["LeftCtrl"] = new[] { 0xA2 }, ["RightCtrl"] = new[] { 0xA3 },
        ["Alt"] = new[] { 0x12, 0xA4, 0xA5 }, ["LeftAlt"] = new[] { 0xA4 }, ["RightAlt"] = new[] { 0xA5 },
        ["Shift"] = new[] { 0x10, 0xA0, 0xA1 }, ["LeftShift"] = new[] { 0xA0 }, ["RightShift"] = new[] { 0xA1 },
        ["Win"] = new[] { 0x5B, 0x5C }, ["LeftWin"] = new[] { 0x5B }, ["RightWin"] = new[] { 0x5C },
    };

    static readonly Dictionary<string, int> Named = BuildNamed();
    static readonly Dictionary<int, string> NameOf = Named.GroupBy(kv => kv.Value).ToDictionary(g => g.Key, g => g.First().Key);
    static readonly string[] ModifierOrder = { "Ctrl", "Alt", "Shift", "Win" };

    static Dictionary<string, int> BuildNamed()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Backspace"] = 0x08, ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Pause"] = 0x13, ["CapsLock"] = 0x14, ["Esc"] = 0x1B,
            ["Space"] = 0x20, ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["End"] = 0x23, ["Home"] = 0x24, ["Left"] = 0x25,
            ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["PrintScreen"] = 0x2C, ["Insert"] = 0x2D, ["Delete"] = 0x2E,
            ["Menu"] = 0x5D, ["NumMultiply"] = 0x6A, ["NumAdd"] = 0x6B, ["NumSubtract"] = 0x6D, ["NumDecimal"] = 0x6E,
            ["NumDivide"] = 0x6F, ["NumLock"] = 0x90, ["ScrollLock"] = 0x91, ["VolumeMute"] = 0xAD, ["VolumeDown"] = 0xAE,
            ["VolumeUp"] = 0xAF, ["MediaNext"] = 0xB0, ["MediaPrevious"] = 0xB1, ["MediaStop"] = 0xB2, ["MediaPlayPause"] = 0xB3,
            [";"] = 0xBA, ["="] = 0xBB, [","] = 0xBC, ["-"] = 0xBD, ["."] = 0xBE, ["/"] = 0xBF, ["`"] = 0xC0,
            ["["] = 0xDB, ["\\"] = 0xDC, ["]"] = 0xDD, ["'"] = 0xDE,
        };
        for (var c = '0'; c <= '9'; c++) d[c.ToString()] = c;
        for (var c = 'A'; c <= 'Z'; c++) d[c.ToString()] = c;
        for (var i = 0; i <= 9; i++) d["Num" + i] = 0x60 + i;
        for (var i = 1; i <= 24; i++) d["F" + i] = 0x6F + i;
        d["Escape"] = 0x1B; // alias, parsed but never produced
        return d;
    }

    readonly (string Token, int[] Vks)[] _keys;

    KeyChord((string, int[])[] keys) => _keys = keys;

    public IReadOnlyList<string> Tokens => _keys.Select(k => k.Token).ToArray();
    public int Count => _keys.Length;
    public bool IsModifierOnly => _keys.All(k => Modifiers.ContainsKey(k.Token));

    /// <summary>Keys as people read them: "Right Alt", "Caps Lock", "Num 5".</summary>
    public IReadOnlyList<string> DisplayKeys => _keys.Select(k => Display(k.Token)).ToArray();

    public static bool IsModifierVk(int vk) => vk is 0x10 or 0x11 or 0x12 or (>= 0xA0 and <= 0xA5) or 0x5B or 0x5C;
    public static bool IsWinOrAltVk(int vk) => vk is 0x12 or 0xA4 or 0xA5 or 0x5B or 0x5C;

    /// <summary>Parses "Ctrl+Win", "RightAlt" or "F13". Returns null for blank or unknown keys.</summary>
    public static KeyChord? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var keys = new List<(string, int[])>();
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var key = Resolve(raw);
            if (key is null) return null;
            if (!keys.Any(k => k.Item1.Equals(key.Value.Item1, StringComparison.OrdinalIgnoreCase))) keys.Add(key.Value);
        }
        return keys.Count == 0 ? null : new KeyChord(Order(keys));
    }

    static (string, int[])? Resolve(string raw)
    {
        if (Modifiers.TryGetValue(raw, out var mods)) return (Modifiers.Keys.First(k => k.Equals(raw, StringComparison.OrdinalIgnoreCase)), mods);
        if (raw.Equals("Control", StringComparison.OrdinalIgnoreCase)) return ("Ctrl", Modifiers["Ctrl"]);
        if (Named.TryGetValue(raw, out var vk)) return (NameOf[vk], new[] { vk });
        if (raw.StartsWith("VK_", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(raw[3..], System.Globalization.NumberStyles.HexNumber, null, out var hex) && hex is > 0 and < 0xFF)
            return (Token(hex), new[] { hex });
        return null;
    }

    static string Token(int vk) => NameOf.TryGetValue(vk, out var n) ? n : $"VK_{vk:X2}";

    static (string, int[])[] Order(List<(string Token, int[] Vks)> keys) =>
        keys.OrderBy(k =>
        {
            var i = Array.FindIndex(ModifierOrder, m => k.Token.EndsWith(m, StringComparison.OrdinalIgnoreCase));
            return Modifiers.ContainsKey(k.Token) ? i : ModifierOrder.Length;
        }).ToArray();

    /// <summary>Builds a chord from recorded virtual-key codes. A single modifier keeps its side ("RightAlt"),
    /// because a bare Ctrl or Alt would also fire on every ordinary shortcut.</summary>
    public static KeyChord? FromVks(IEnumerable<int> vks)
    {
        var list = vks.Distinct().ToList();
        if (list.Count == 0) return null;
        if (list.Count == 1 && IsModifierVk(list[0])) return Parse(SidedModifier(list[0]));
        return Parse(string.Join("+", list.Select(vk => IsModifierVk(vk) ? GenericModifier(vk) : Token(vk))));
    }

    static string GenericModifier(int vk) => vk switch
    {
        0x10 or 0xA0 or 0xA1 => "Shift", 0x11 or 0xA2 or 0xA3 => "Ctrl", 0x12 or 0xA4 or 0xA5 => "Alt", _ => "Win",
    };

    static string SidedModifier(int vk) => vk switch
    {
        0xA0 => "LeftShift", 0xA1 => "RightShift", 0xA2 => "LeftCtrl", 0xA3 => "RightCtrl", 0xA4 => "LeftAlt",
        0xA5 => "RightAlt", 0x5B => "LeftWin", 0x5C => "RightWin", _ => GenericModifier(vk),
    };

    static string Display(string token) => token switch
    {
        "LeftCtrl" => "Left Ctrl", "RightCtrl" => "Right Ctrl", "LeftAlt" => "Left Alt", "RightAlt" => "Right Alt",
        "LeftShift" => "Left Shift", "RightShift" => "Right Shift", "LeftWin" => "Left Win", "RightWin" => "Right Win",
        "CapsLock" => "Caps Lock", "PageUp" => "Page Up", "PageDown" => "Page Down", "PrintScreen" => "Print Screen",
        "NumLock" => "Num Lock", "ScrollLock" => "Scroll Lock", "MediaPlayPause" => "Play/Pause", "MediaNext" => "Next track",
        "MediaPrevious" => "Previous track", "MediaStop" => "Stop", "VolumeMute" => "Mute", "VolumeUp" => "Volume up",
        "VolumeDown" => "Volume down", "NumMultiply" => "Num *", "NumAdd" => "Num +", "NumSubtract" => "Num -",
        "NumDecimal" => "Num .", "NumDivide" => "Num /",
        _ when token.Length == 4 && token.StartsWith("Num") => "Num " + token[3],
        _ => token,
    };

    /// <summary>True when this vk is one of the chord's keys.</summary>
    public bool Covers(int vk) => _keys.Any(k => k.Vks.Contains(vk));

    /// <summary>Every key of the chord is down (other keys may be down too).</summary>
    public bool IsHeld(IReadOnlySet<int> down) => _keys.All(k => k.Vks.Any(down.Contains));

    /// <summary>Exactly the chord's keys are down: Ctrl+Win does not fire while Shift is also held.</summary>
    public bool IsHeldExactly(IReadOnlySet<int> down) => IsHeld(down) && down.All(Covers);

    /// <summary>Same keys, or a superset: Ctrl+Alt+Win contains Ctrl+Win.</summary>
    public bool Contains(KeyChord other) => other._keys.All(o => _keys.Any(k => k.Vks.Intersect(o.Vks).Any()));

    public bool Overlaps(KeyChord other) => _keys.Any(k => other._keys.Any(o => k.Vks.Intersect(o.Vks).Any()));

    public override string ToString() => string.Join("+", _keys.Select(k => k.Token));
    public string ToDisplayString() => string.Join(" + ", DisplayKeys);
    public bool Equals(KeyChord? other) => other is not null && string.Equals(ToString(), other.ToString(), StringComparison.OrdinalIgnoreCase);
    public override bool Equals(object? obj) => Equals(obj as KeyChord);
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(ToString());

    // Keys that type a character or edit text. Binding one alone would stop the user typing it.
    internal bool IsTypingKeyAlone => _keys.Length == 1 && _keys[0].Vks.Length == 1 && _keys[0].Vks[0] is
        0x08 or 0x09 or 0x0D or 0x20 or 0x2E or (>= 0x30 and <= 0x39) or (>= 0x41 and <= 0x5A) or (>= 0x60 and <= 0x6F)
        or (>= 0xBA and <= 0xC0) or (>= 0xDB and <= 0xDE) or (>= 0x21 and <= 0x28);

    internal bool IsBareCommonModifier => _keys.Length == 1 && _keys[0].Token is "Ctrl" or "Alt" or "Shift" or "Win"
        or "LeftCtrl" or "LeftAlt" or "LeftShift" or "LeftWin";
}

/// <summary>Collects the keys pressed while recording a new shortcut. The chord is every key pressed before all
/// keys were released, so the order and timing of presses do not matter.</summary>
public sealed class ChordRecorder
{
    readonly HashSet<int> _down = new();
    readonly List<int> _all = new();

    /// <summary>What to show while keys are still down.</summary>
    public KeyChord? Live => KeyChord.FromVks(_all);

    /// <summary>Feeds one key event. Returns the finished chord once every key is released, otherwise null.</summary>
    public KeyChord? Feed(int vk, bool isDown)
    {
        if (isDown)
        {
            if (_down.Add(vk) && !_all.Contains(vk)) _all.Add(vk);
            return null;
        }
        if (!_down.Remove(vk) || _down.Count > 0) return null;
        var chord = KeyChord.FromVks(_all);
        _all.Clear();
        return chord;
    }
}

/// <summary>Every shortcut the user can change. Stored in settings.json under "shortcuts".</summary>
public sealed class ShortcutSettings
{
    public string Dictate { get; set; } = "Ctrl+Win";
    /// <summary>Hold (talk while held) or Toggle (press to start, press again to insert). Also applies to Command Mode.</summary>
    public ShortcutTrigger DictateTrigger { get; set; } = ShortcutTrigger.Hold;
    /// <summary>Pressed while holding the dictate keys: keep listening after letting go.</summary>
    public string LockHandsFree { get; set; } = "Space";
    /// <summary>Optional separate hands-free shortcut. Blank = off.</summary>
    public string HandsFree { get; set; } = "";
    /// <summary>Toggle or DoubleTap.</summary>
    public ShortcutTrigger HandsFreeTrigger { get; set; } = ShortcutTrigger.Toggle;
    public string Command { get; set; } = "Ctrl+Alt+Win";
    public string Cancel { get; set; } = "Esc";
    public string PasteLast { get; set; } = "Alt+Shift+Z";
    /// <summary>Holds shorter than this are treated as an accidental tap and thrown away.</summary>
    public int MinHoldMs { get; set; } = 250;
    public int DoubleTapMs { get; set; } = 400;

    public const int MinHoldLow = 100, MinHoldHigh = 1000, DoubleTapLow = 200, DoubleTapHigh = 800;

    public ShortcutSettings Clone() => (ShortcutSettings)MemberwiseClone();

    public string Get(ShortcutAction a) => a switch
    {
        ShortcutAction.Dictate => Dictate, ShortcutAction.LockHandsFree => LockHandsFree, ShortcutAction.HandsFree => HandsFree,
        ShortcutAction.Command => Command, ShortcutAction.Cancel => Cancel, _ => PasteLast,
    };

    public ShortcutSettings With(ShortcutAction a, string chord)
    {
        var c = Clone();
        switch (a)
        {
            case ShortcutAction.Dictate: c.Dictate = chord; break;
            case ShortcutAction.LockHandsFree: c.LockHandsFree = chord; break;
            case ShortcutAction.HandsFree: c.HandsFree = chord; break;
            case ShortcutAction.Command: c.Command = chord; break;
            case ShortcutAction.Cancel: c.Cancel = chord; break;
            case ShortcutAction.PasteLast: c.PasteLast = chord; break;
        }
        return c;
    }

    public KeyChord? Chord(ShortcutAction a) => KeyChord.Parse(Get(a));

    static string Keys(string chord) => KeyChord.Parse(chord)?.ToDisplayString() ?? "(off)";

    /// <summary>One line for the tray, the home page and hints: "Hold Ctrl + Win to talk".</summary>
    public string Summary() => DictateTrigger == ShortcutTrigger.Toggle
        ? $"Press {Keys(Dictate)} to start, again to insert"
        : $"Hold {Keys(Dictate)} to talk, let go to insert";

    /// <summary>What the shortcut does, in words, using the current keys.</summary>
    public string Sentence(ShortcutAction a)
    {
        var toggle = DictateTrigger == ShortcutTrigger.Toggle;
        return a switch
        {
            ShortcutAction.Dictate => toggle
                ? "Press once and talk. Press again to insert the text."
                : "Hold while you talk. Let go to insert the text.",
            ShortcutAction.LockHandsFree => toggle
                ? "Not needed: tap-to-toggle dictation is already hands-free."
                : $"While holding {Keys(Dictate)}, press this to keep listening after you let go.",
            ShortcutAction.HandsFree => HandsFreeTrigger == ShortcutTrigger.DoubleTap
                ? $"Double-tap to listen without holding anything. Press {Keys(Dictate)} once to insert."
                : $"Press to listen without holding anything. Press again or {Keys(Dictate)} to insert.",
            ShortcutAction.Command => toggle
                ? "Select text, press this and say what to change. Press again to apply."
                : "Select text, hold this and say what to change, like \"make it shorter\".",
            ShortcutAction.Cancel => "While listening, press this to throw the recording away.",
            _ => "Paste the last result again. If the last one failed, retry it.",
        };
    }

    // Shortcuts Windows keeps for itself (they never reach apps) and ones people use every day.
    static readonly (string Chord, string Use, Severity Severity)[] Known =
    {
        ("Ctrl+Alt+Delete", "the security screen", Severity.Error), ("Win+L", "locking the PC", Severity.Error),
        ("Win+H", "Windows voice typing", Severity.Warning), ("Win+D", "showing the desktop", Severity.Warning),
        ("Win+E", "File Explorer", Severity.Warning), ("Win+R", "Run", Severity.Warning), ("Win+I", "Settings", Severity.Warning),
        ("Win+A", "Quick Settings", Severity.Warning), ("Win+N", "notifications", Severity.Warning),
        ("Win+V", "clipboard history", Severity.Warning), ("Win+Tab", "Task View", Severity.Warning),
        ("Win+Space", "switching keyboard language", Severity.Warning), ("Win+.", "the emoji panel", Severity.Warning),
        ("Ctrl+Win+D", "a new virtual desktop", Severity.Warning), ("Ctrl+Win+Left", "switching desktops", Severity.Warning),
        ("Ctrl+Win+Right", "switching desktops", Severity.Warning), ("Alt+Tab", "switching windows", Severity.Warning),
        ("Alt+F4", "closing windows", Severity.Warning), ("Alt+Space", "the window menu", Severity.Warning),
        ("Ctrl+Shift+Esc", "Task Manager", Severity.Warning), ("Ctrl+Esc", "the Start menu", Severity.Warning),
        ("Ctrl+C", "copy", Severity.Warning), ("Ctrl+V", "paste", Severity.Warning), ("Ctrl+X", "cut", Severity.Warning),
        ("Ctrl+Z", "undo", Severity.Warning), ("Ctrl+Y", "redo", Severity.Warning), ("Ctrl+A", "select all", Severity.Warning),
        ("Ctrl+S", "save", Severity.Warning), ("Ctrl+F", "find", Severity.Warning), ("Ctrl+P", "print", Severity.Warning),
        ("Ctrl+N", "new", Severity.Warning), ("Ctrl+T", "new tab", Severity.Warning), ("Ctrl+W", "closing tabs", Severity.Warning),
        ("Ctrl+B", "bold", Severity.Warning), ("Ctrl+I", "italic", Severity.Warning), ("Ctrl+U", "underline", Severity.Warning),
        ("Ctrl+Space", "autocomplete in many editors", Severity.Warning), ("PrintScreen", "screenshots", Severity.Warning),
    };

    static readonly (ShortcutAction Action, string Name)[] Names =
    {
        (ShortcutAction.Dictate, "Dictate"), (ShortcutAction.LockHandsFree, "Lock hands-free"),
        (ShortcutAction.HandsFree, "Hands-free"), (ShortcutAction.Command, "Command Mode"),
        (ShortcutAction.Cancel, "Cancel"), (ShortcutAction.PasteLast, "Paste last"),
    };

    public static string NameOf(ShortcutAction a) => Names.First(n => n.Action == a).Name;

    /// <summary>Problems with the current shortcuts. Errors must be fixed before saving; warnings and info are advice.</summary>
    public IReadOnlyList<ShortcutIssue> Validate()
    {
        var issues = new List<ShortcutIssue>();
        var chords = new Dictionary<ShortcutAction, KeyChord>();
        foreach (var (a, _) in Names)
        {
            var text = Get(a);
            if (string.IsNullOrWhiteSpace(text)) continue;
            var c = KeyChord.Parse(text);
            if (c is null) issues.Add(new(a, Severity.Error, $"\"{text}\" is not a key this app knows."));
            else chords[a] = c;
        }
        if (string.IsNullOrWhiteSpace(Dictate)) issues.Add(new(ShortcutAction.Dictate, Severity.Error, "Dictate needs a shortcut."));
        if (MinHoldMs is < MinHoldLow or > MinHoldHigh)
            issues.Add(new(ShortcutAction.Dictate, Severity.Error, $"Tap filter must be {MinHoldLow}–{MinHoldHigh} ms."));
        if (DoubleTapMs is < DoubleTapLow or > DoubleTapHigh)
            issues.Add(new(ShortcutAction.HandsFree, Severity.Error, $"Double-tap window must be {DoubleTapLow}–{DoubleTapHigh} ms."));
        if (DictateTrigger == ShortcutTrigger.DoubleTap)
            issues.Add(new(ShortcutAction.Dictate, Severity.Error, "Dictate can be Hold or Tap to toggle."));
        if (HandsFreeTrigger == ShortcutTrigger.Hold)
            issues.Add(new(ShortcutAction.HandsFree, Severity.Error, "Hands-free can be Press or Double-tap."));

        // Shortcuts that start something must not share keys.
        var starters = new[] { ShortcutAction.Dictate, ShortcutAction.HandsFree, ShortcutAction.Command, ShortcutAction.PasteLast };
        for (var i = 0; i < starters.Length; i++)
            for (var j = i + 1; j < starters.Length; j++)
            {
                if (!chords.TryGetValue(starters[i], out var a) || !chords.TryGetValue(starters[j], out var b) || !a.Equals(b)) continue;
                var sharedDoubleTap = starters[i] == ShortcutAction.Dictate && starters[j] == ShortcutAction.HandsFree
                    && HandsFreeTrigger == ShortcutTrigger.DoubleTap && DictateTrigger == ShortcutTrigger.Hold;
                if (!sharedDoubleTap)
                    issues.Add(new(starters[j], Severity.Error, $"Same keys as {NameOf(starters[i])}."));
            }

        if (chords.TryGetValue(ShortcutAction.Dictate, out var dictate))
        {
            if (chords.TryGetValue(ShortcutAction.LockHandsFree, out var lockKey) && DictateTrigger == ShortcutTrigger.Hold && dictate.Overlaps(lockKey))
                issues.Add(new(ShortcutAction.LockHandsFree, Severity.Error, "Pick a key that is not part of the Dictate shortcut."));
            if (chords.TryGetValue(ShortcutAction.Cancel, out var cancel) && (dictate.Contains(cancel) || cancel.Equals(dictate)))
                issues.Add(new(ShortcutAction.Cancel, Severity.Error, "Pick a key that is not part of the Dictate shortcut."));
        }
        if (chords.TryGetValue(ShortcutAction.LockHandsFree, out var lk) && chords.TryGetValue(ShortcutAction.Cancel, out var ck) && lk.Equals(ck))
            issues.Add(new(ShortcutAction.Cancel, Severity.Error, "Same key as Lock hands-free."));
        if (DictateTrigger == ShortcutTrigger.Toggle && chords.ContainsKey(ShortcutAction.LockHandsFree))
            issues.Add(new(ShortcutAction.LockHandsFree, Severity.Info, "Not used while Dictate is set to tap to toggle."));

        foreach (var (a, c) in chords)
        {
            var whileListening = a is ShortcutAction.LockHandsFree or ShortcutAction.Cancel;
            if (!whileListening && c.IsTypingKeyAlone)
                issues.Add(new(a, Severity.Error, $"On its own, {c.ToDisplayString()} is needed for typing. Add Ctrl, Alt or Win, or pick a spare key like F13."));
            if (!whileListening && c.IsBareCommonModifier && !(a == ShortcutAction.HandsFree && HandsFreeTrigger == ShortcutTrigger.DoubleTap))
                issues.Add(new(a, Severity.Warning, $"{c.ToDisplayString()} alone also fires when you use ordinary {c.ToDisplayString()} shortcuts. Right Ctrl, Right Alt or a combination works better."));
            if (c.Tokens is ["RightAlt"])
                issues.Add(new(a, Severity.Info, "On keyboards with an AltGr key, Right Alt types accented letters; those will stop working."));
            if (c.Tokens is ["CapsLock"] && !whileListening)
                issues.Add(new(a, Severity.Info, "Caps Lock will no longer switch capitals on and off."));
            if (!whileListening)
                foreach (var (known, use, sev) in Known)
                    if (KeyChord.Parse(known) is { } k && k.Equals(c))
                        issues.Add(new(a, sev, sev == Severity.Error
                            ? $"Windows keeps {c.ToDisplayString()} for {use}; apps never see it."
                            : $"{c.ToDisplayString()} is also used for {use}. It will stop doing that."));
        }
        return issues;
    }

    /// <summary>Ready-made layouts. Each keeps Esc to cancel and Alt+Shift+Z to paste the last result.</summary>
    public static readonly (string Name, string Hint, ShortcutSettings Settings)[] Layouts =
    {
        ("Classic", "Hold Ctrl + Win. Add Space to lock, Alt for commands.", new ShortcutSettings()),
        ("One key: Right Alt", "Hold Right Alt to talk, double-tap it for hands-free.", new ShortcutSettings
        {
            Dictate = "RightAlt", HandsFree = "RightAlt", HandsFreeTrigger = ShortcutTrigger.DoubleTap, Command = "Shift+RightAlt",
        }),
        ("Caps Lock", "Turns the rarely used Caps Lock into a talk key.", new ShortcutSettings
        {
            Dictate = "CapsLock", HandsFree = "CapsLock", HandsFreeTrigger = ShortcutTrigger.DoubleTap, Command = "Shift+CapsLock",
        }),
        ("Mouse or spare key (F13)", "Map a mouse side button or macro key to F13 in its own app, then hold it.", new ShortcutSettings
        {
            Dictate = "F13", HandsFree = "F13", HandsFreeTrigger = ShortcutTrigger.DoubleTap, Command = "F14",
        }),
        ("No holding", "Tap Ctrl + Win to start, tap again to insert. Easier on the hands.", new ShortcutSettings
        {
            DictateTrigger = ShortcutTrigger.Toggle, LockHandsFree = "", MinHoldMs = 100,
        }),
    };
}
