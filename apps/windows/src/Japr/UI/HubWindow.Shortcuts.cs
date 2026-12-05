using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Japr.Core;

namespace Japr.UI;

/// <summary>The Shortcuts page: layouts, one card per action with live key recording, timing and practice mode.</summary>
public partial class HubWindow
{
    static readonly ShortcutAction[] AllActions = Enum.GetValues<ShortcutAction>();
    // Keys are swallowed while recording, so never hold the keyboard for long.
    static readonly TimeSpan RecordTimeout = TimeSpan.FromSeconds(10);

    ShortcutSettings _sc = new();
    ShortcutAction? _recordingAction;
    KeyChord? _liveChord;
    // True until the sliders hold the saved values; slider coercion during window creation must not save anything.
    bool _loadingShortcuts = true;
    bool _shortcutsHooked;
    readonly DispatcherTimer _recordTimer = new() { Interval = RecordTimeout };
    readonly DispatcherTimer _timingDebounce = new() { Interval = TimeSpan.FromMilliseconds(350) };
    readonly List<string> _practiceLines = new();

    void InitShortcuts()
    {
        _recordTimer.Tick += (_, _) => StopShortcutRecording();
        _timingDebounce.Tick += (_, _) =>
        {
            _timingDebounce.Stop();
            var next = _sc.Clone();
            next.MinHoldMs = (int)MinHoldSlider.Value;
            next.DoubleTapMs = (int)DoubleTapSlider.Value;
            ChangeShortcuts(next);
        };
        // Practice only makes sense while this window has focus; left on, it would eat real dictation elsewhere.
        Deactivated += (_, _) => LeaveShortcuts();
        Closed += (_, _) => LeaveShortcuts();
        if (_app.Hook is { } hook && !_shortcutsHooked)
        {
            _shortcutsHooked = true;
            hook.Recorded += OnRecorded;
            hook.RecorderLive += OnRecorderLive;
            hook.PracticeAction += OnPracticeAction;
            Closed += (_, _) =>
            {
                hook.Recorded -= OnRecorded;
                hook.RecorderLive -= OnRecorderLive;
                hook.PracticeAction -= OnPracticeAction;
            };
        }
    }

    void EnterShortcuts()
    {
        _sc = _app.Settings.Shortcuts.Clone();
        SyncTimingSliders();
        BuildLayoutChips();
        BuildShortcutCards();
    }

    void SyncTimingSliders()
    {
        _timingDebounce.Stop();
        _loadingShortcuts = true;
        MinHoldSlider.Value = Math.Clamp(_sc.MinHoldMs, ShortcutSettings.MinHoldLow, ShortcutSettings.MinHoldHigh);
        DoubleTapSlider.Value = Math.Clamp(_sc.DoubleTapMs, ShortcutSettings.DoubleTapLow, ShortcutSettings.DoubleTapHigh);
        UpdateTimingLabels();
        _loadingShortcuts = false;
    }

    /// <summary>Stops recording and practice so the keyboard is never left captured.</summary>
    void LeaveShortcuts()
    {
        StopShortcutRecording();
        if (PracticeToggle.IsChecked == true) PracticeToggle.IsChecked = false;
    }

    // ---------- layouts ----------

    void BuildLayoutChips()
    {
        LayoutChips.Children.Clear();
        foreach (var (name, hint, layout) in ShortcutSettings.Layouts)
        {
            var active = layout.Dictate == _sc.Dictate && layout.DictateTrigger == _sc.DictateTrigger && layout.HandsFree == _sc.HandsFree
                && layout.HandsFreeTrigger == _sc.HandsFreeTrigger && layout.Command == _sc.Command && layout.LockHandsFree == _sc.LockHandsFree;
            var chip = new RadioButton
            {
                Style = (Style)FindResource("Chip"),
                GroupName = "layout",
                Content = name,
                IsChecked = active,
                ToolTip = hint,
            };
            chip.Checked += (_, _) =>
            {
                var next = layout.Clone();
                // A layout changes how you start; keep the user's Cancel, Paste last and timing.
                next.Cancel = _sc.Cancel;
                next.PasteLast = _sc.PasteLast;
                next.DoubleTapMs = _sc.DoubleTapMs;
                if (layout.DictateTrigger == ShortcutTrigger.Hold) next.MinHoldMs = _sc.MinHoldMs;
                ChangeShortcuts(next);
                SyncTimingSliders();
            };
            LayoutChips.Children.Add(chip);
        }
    }

    // ---------- cards ----------

    void BuildShortcutCards()
    {
        var issues = _sc.Validate();
        ShortcutCards.Children.Clear();
        foreach (var a in AllActions) ShortcutCards.Children.Add(BuildCard(a, issues.Where(i => i.Action == a).ToList()));
        var errors = issues.Count(i => i.Severity == Severity.Error);
        if (errors > 0) Show(ShortcutStatus, false, $"Not saved: fix the {(errors == 1 ? "item" : $"{errors} items")} marked in red.");
        else Show(ShortcutStatus, null, _sc.Summary() + ".");
    }

    Border BuildCard(ShortcutAction a, List<ShortcutIssue> issues)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        var title = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 17 };
        title.Inlines.Add(ShortcutSettings.NameOf(a));
        if (a != ShortcutAction.Dictate)
            title.Inlines.Add(new System.Windows.Documents.Run("   optional") { FontSize = 13, FontWeight = FontWeights.Normal, Foreground = (Brush)FindResource("Muted") });
        left.Children.Add(title);
        left.Children.Add(new TextBlock { Style = (Style)FindResource("Sub"), Text = _sc.Sentence(a), Margin = new Thickness(0, 2, 0, 0) });

        if (TriggerChips(a) is { } chips) left.Children.Add(chips);
        foreach (var i in issues.OrderByDescending(i => i.Severity))
        {
            var (icon, brush) = i.Severity switch
            {
                Severity.Error => ("✕", "Bad"),
                Severity.Warning => ("!", "Warn"),
                _ => ("i", "Muted"),
            };
            left.Children.Add(new TextBlock
            {
                Text = $"{icon}  {i.Message}",
                Foreground = (Brush)FindResource(brush),
                FontSize = 14,
                Margin = new Thickness(0, 6, 0, 0),
            });
        }
        grid.Children.Add(left);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Top, MinWidth = 220 };
        var recording = _recordingAction == a;
        var keyButton = new Button
        {
            Content = recording ? RecordingContent() : Keycaps(_sc.Chord(a)),
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(10, 8, 10, 8),
            MinWidth = 140,
            BorderBrush = (Brush)FindResource(recording ? "Accent" : "Line"),
            ToolTip = recording ? "Press the keys, then let go. Click here to stop." : "Click to change",
            Tag = a,
        };
        keyButton.Click += (_, _) =>
        {
            if (_recordingAction == a) StopShortcutRecording();
            else StartShortcutRecording(a);
        };
        right.Children.Add(keyButton);

        var links = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        var defaults = new ShortcutSettings();
        if (!string.Equals(_sc.Get(a), defaults.Get(a), StringComparison.OrdinalIgnoreCase))
            links.Children.Add(LinkButton("Reset", () => ChangeShortcuts(_sc.With(a, defaults.Get(a)))));
        if (a != ShortcutAction.Dictate && _sc.Get(a).Length > 0)
            links.Children.Add(LinkButton("Turn off", () => ChangeShortcuts(_sc.With(a, ""))));
        right.Children.Add(links);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        var card = new Border { Style = (Style)FindResource("Card"), Child = grid };
        if (issues.Any(i => i.Severity == Severity.Error)) card.BorderBrush = (Brush)FindResource("Bad");
        return card;
    }

    Button LinkButton(string text, Action click)
    {
        var b = new Button { Style = (Style)FindResource("Link"), Content = text, FontSize = 14 };
        b.Click += (_, _) => click();
        return b;
    }

    WrapPanel? TriggerChips(ShortcutAction a)
    {
        (ShortcutTrigger Value, string Label)[] options = a switch
        {
            ShortcutAction.Dictate => new[] { (ShortcutTrigger.Hold, "Hold to talk"), (ShortcutTrigger.Toggle, "Tap to start and stop") },
            ShortcutAction.HandsFree when _sc.HandsFree.Length > 0 => new[] { (ShortcutTrigger.Toggle, "Press"), (ShortcutTrigger.DoubleTap, "Double-tap") },
            _ => Array.Empty<(ShortcutTrigger, string)>(),
        };
        if (options.Length == 0) return null;
        var current = a == ShortcutAction.Dictate ? _sc.DictateTrigger : _sc.HandsFreeTrigger;
        var panel = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (value, label) in options)
        {
            var chip = new RadioButton
            {
                Style = (Style)FindResource("Chip"),
                GroupName = "trigger_" + a,
                Content = label,
                IsChecked = value == current,
            };
            chip.Checked += (_, _) =>
            {
                var next = _sc.Clone();
                if (a == ShortcutAction.Dictate) next.DictateTrigger = value;
                else next.HandsFreeTrigger = value;
                ChangeShortcuts(next);
            };
            panel.Children.Add(chip);
        }
        return panel;
    }

    FrameworkElement Keycaps(KeyChord? chord)
    {
        if (chord is null) return new TextBlock { Text = "Off", Foreground = (Brush)FindResource("Muted"), FontSize = 15 };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var first = true;
        foreach (var key in chord.DisplayKeys)
        {
            if (!first) panel.Children.Add(new TextBlock { Text = "+", Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            first = false;
            panel.Children.Add(new Border
            {
                Background = (Brush)FindResource("Surface2"),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1, 1, 1, 3),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 3, 10, 3),
                Child = new TextBlock { Text = key, FontWeight = FontWeights.SemiBold, FontSize = 15 },
            });
        }
        return panel;
    }

    FrameworkElement RecordingContent()
    {
        if (_liveChord is { } live) return Keycaps(live);
        var hint = _recordingAction == ShortcutAction.Cancel ? "Press keys…" : "Press keys…  (Esc cancels)";
        return new TextBlock { Text = hint, Foreground = (Brush)FindResource("Accent"), FontSize = 15, FontWeight = FontWeights.SemiBold };
    }

    // ---------- recording ----------

    void StartShortcutRecording(ShortcutAction a)
    {
        if (_app.Hook is not { } hook) return;
        if (PracticeToggle.IsChecked == true) PracticeToggle.IsChecked = false;
        _recordingAction = a;
        _liveChord = null;
        hook.StartRecording();
        _recordTimer.Stop();
        _recordTimer.Start();
        BuildShortcutCards();
    }

    void StopShortcutRecording()
    {
        _recordTimer.Stop();
        if (_recordingAction is null) return;
        _recordingAction = null;
        _liveChord = null;
        _app.Hook?.StopRecording();
        BuildShortcutCards();
    }

    void OnRecorderLive(KeyChord? chord)
    {
        if (_recordingAction is null) return;
        _liveChord = chord;
        BuildShortcutCards();
    }

    void OnRecorded(KeyChord chord)
    {
        if (_recordingAction is not { } a) return;
        _recordTimer.Stop();
        _recordingAction = null;
        _liveChord = null;
        var escapeOnly = chord.Tokens is ["Esc"];
        if (escapeOnly && a != ShortcutAction.Cancel) BuildShortcutCards();
        else ChangeShortcuts(_sc.With(a, chord.ToString()));
    }

    // ---------- save ----------

    /// <summary>Applies a change right away when it has no errors; otherwise keeps it on screen as "Not saved".</summary>
    void ChangeShortcuts(ShortcutSettings next)
    {
        _sc = next;
        if (!_sc.Validate().Any(i => i.Severity == Severity.Error))
        {
            _app.SaveShortcuts(_sc);
            UpdateHomeHint();
        }
        BuildLayoutChips();
        BuildShortcutCards();
    }

    void ResetShortcuts_Click(object sender, RoutedEventArgs e)
    {
        ChangeShortcuts(new ShortcutSettings());
        SyncTimingSliders();
    }

    void Timing_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (MinHoldLabel is null || DoubleTapLabel is null) return;
        UpdateTimingLabels();
        if (_loadingShortcuts || PageShortcuts.Visibility != Visibility.Visible) return;
        _timingDebounce.Stop();
        _timingDebounce.Start();
    }

    void UpdateTimingLabels()
    {
        MinHoldLabel.Text = $"{MinHoldSlider.Value:0} ms";
        DoubleTapLabel.Text = $"{DoubleTapSlider.Value:0} ms";
    }

    void UpdateHomeHint() => HomeHint.Text = $"{_app.Settings.Shortcuts.Summary()}. Change any key on the Shortcuts page.";

    // ---------- practice ----------

    void Practice_Changed(object sender, RoutedEventArgs e)
    {
        if (_app.Hook is not { } hook) return;
        var on = PracticeToggle.IsChecked == true;
        hook.Machine.Reset();
        hook.Practice = on;
        _practiceLines.Clear();
        if (on) _practiceLines.Add("Ready. Try your shortcuts.");
        PracticeLog.ItemsSource = null;
        PracticeLog.ItemsSource = _practiceLines.ToList();
        SetPracticePill(on ? "Idle" : "Off", null);
    }

    void OnPracticeAction(HotkeyAction a)
    {
        if (PracticeToggle.IsChecked != true || _app.Hook is not { } hook) return;
        var text = a switch
        {
            HotkeyAction.Start => "Started listening (hold).",
            HotkeyAction.StartCommand => "Started Command Mode (hold).",
            HotkeyAction.StartHandsFree => "Started hands-free.",
            HotkeyAction.StartCommandHandsFree => "Started Command Mode, hands-free.",
            HotkeyAction.SwitchToCommand => "Switched to Command Mode.",
            HotkeyAction.LatchHandsFree => "Locked: you can let go now.",
            HotkeyAction.Submit => "Would insert the text.",
            HotkeyAction.Cancel => "Cancelled.",
            HotkeyAction.Discard => "Too short, or part of another shortcut: thrown away quietly.",
            HotkeyAction.PasteLast => "Would paste the last result.",
            _ => a.ToString(),
        };
        _practiceLines.Insert(0, $"{DateTime.Now:HH:mm:ss}   {text}");
        if (_practiceLines.Count > 6) _practiceLines.RemoveAt(_practiceLines.Count - 1);
        PracticeLog.ItemsSource = _practiceLines.ToList();
        var m = hook.Machine;
        if (!m.Active) SetPracticePill("Idle", null);
        else if (m.HandsFree) SetPracticePill("Hands-free", "Good");
        else SetPracticePill("Listening", "Accent");
    }

    void SetPracticePill(string text, string? brush)
    {
        PracticeState.Text = text;
        PracticeState.Foreground = (Brush)FindResource(brush ?? "Ink");
        PracticePill.BorderBrush = (Brush)FindResource(brush ?? "Line");
    }
}
