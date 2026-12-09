using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Japr.Core;
using Japr.Interop;
using Japr.Services;

namespace Japr.UI;

public partial class HubWindow : Window
{
    readonly App _app;
    readonly Dictionary<string, FrameworkElement> _pages;
    bool _loadingSettings;
    BarEdge _loadedBarEdge;

    static readonly (string Category, string Title, string Hint)[] Categories =
    {
        ("personal_messaging", "Personal messages", "WhatsApp, Telegram, Messenger, Signal"),
        ("work_messaging", "Work messages", "Teams, Slack, Discord"),
        ("email", "Email", "Outlook, Gmail, Superhuman"),
        ("document", "Documents", "Word, Notion, Google Docs, OneNote"),
        ("code", "Coding", "VS Code, Visual Studio, terminals, Cursor"),
        ("other", "Everything else", "Any other app"),
    };

    static readonly (string Style, string Label)[] StyleChoices =
    {
        ("formal", "Formal"), ("casual", "Casual"), ("very_casual", "Very casual"), ("excited", "Excited"), ("code", "Code"),
    };

    public HubWindow(App app)
    {
        _app = app;
        InitializeComponent();
        _pages = new()
        {
            ["Home"] = PageHome, ["Dictionary"] = PageDictionary, ["Snippets"] = PageSnippets,
            ["Style"] = PageStyle, ["Shortcuts"] = PageShortcuts, ["Settings"] = PageSettings,
        };
        InitShortcuts();
        foreach (var p in Provider.All)
        {
            if (p.HasStt || p.Name == "Custom") SttProvider.Items.Add(p);
            if (p.HasLlm || p.Name == "Custom") LlmProvider.Items.Add(p);
        }
        Version.Text = $"v{typeof(HubWindow).Assembly.GetName().Version?.ToString(3)} · {Paths.Root}";
        Loaded += async (_, _) => { LoadSettings(); await RefreshAsync(); };
        Activated += async (_, _) => await RefreshAsync();
        UpdateThemeButton();
    }

    public void ShowPage(string name)
    {
        foreach (var child in ((Panel)NavHome.Parent).Children.OfType<RadioButton>())
            if ((string)child.Tag == name) child.IsChecked = true;
    }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_pages is null) return;
        var tag = (string)((RadioButton)sender).Tag;
        foreach (var (k, v) in _pages) v.Visibility = k == tag ? Visibility.Visible : Visibility.Collapsed;
        if (tag == "Shortcuts") EnterShortcuts();
        else LeaveShortcuts();
        _ = RefreshAsync();
    }

    void GoSettings_Click(object sender, RoutedEventArgs e) => ShowPage("Settings");

    // ---------- data ----------

    public async Task RefreshAsync()
    {
        var s = _app.Settings;
        SetupBanner.Visibility = s.IsConfigured ? Visibility.Collapsed : Visibility.Visible;
        ConnStatus.Text = s.IsConfigured ? (_app.Backend?.Describe ?? "") : "Not connected";
        var hour = DateTime.Now.Hour;
        Greeting.Text = hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
        UpdateHomeHint();
        LoadPending();
        var backend = _app.Backend;
        if (backend is null) return;
        try
        {
            if (PageHome.Visibility == Visibility.Visible) await LoadHomeAsync(backend);
            else if (PageDictionary.Visibility == Visibility.Visible) await LoadDictionaryAsync(backend);
            else if (PageSnippets.Visibility == Visibility.Visible) await LoadSnippetsAsync(backend);
            else if (PageStyle.Visibility == Visibility.Visible) await LoadStylesAsync(backend);
        }
        catch (Exception e)
        {
            ConnStatus.Text = "Can't reach backend: " + e.Message;
            Log.Info($"hub refresh: {e.Message}");
        }
    }

    async Task LoadHomeAsync(IBackend backend)
    {
        var stats = await backend.GetStatsAsync();
        StatWords.Text = stats.Words.ToString("N0");
        StatCount.Text = stats.Dictations.ToString("N0");
        // Typing ~40 wpm vs speaking ~150 wpm.
        var savedMin = stats.Words / 40.0 - stats.Words / 150.0;
        StatSaved.Text = savedMin >= 90 ? $"{savedMin / 60:0.0} h" : $"{savedMin:0} min";
        var total = (stats.AvgSttMs ?? 0) + (stats.AvgLlmMs ?? 0);
        StatLatency.Text = total > 0 ? $"{total / 1000:0.00} s" : "–";
        var q = HistorySearch.Text.Trim();
        var items = await backend.GetHistoryAsync(q.Length == 0 ? null : q, 100);
        HistoryList.ItemsSource = items.Where(i => !string.IsNullOrEmpty(i.Clean)).ToList();
        HistoryEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    async void HistorySearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (_app.Backend is { } b) try { await LoadHomeAsync(b); } catch (Exception ex) { Log.Info($"history: {ex.Message}"); }
    }

    void CopyHistory_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is string text) TextInjector.TrySetClipboard(text);
    }

    async void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_app.Backend is not { } b) return;
        if (MessageBox.Show(this, "Delete all dictation history?", "Japr", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        await Guard(b.ClearHistoryAsync());
        await RefreshAsync();
    }

    // ---------- unsent recordings ----------

    sealed record PendingRow(string Id, string Title, string Detail);

    public void LoadPending()
    {
        if (_app.Controller is not { } c) return;
        List<PendingRecording> items;
        try { items = c.Pending.List(); }
        catch (Exception e) { Log.Info($"pending: {e.Message}"); return; }
        PendingList.ItemsSource = items.Select(i => new PendingRow(i.Id,
            $"{i.When.LocalDateTime:ddd d MMM HH:mm}  ·  {TimeSpan.FromSeconds(i.Seconds):m\\:ss}" +
            (i.App.Length > 0 ? $"  ·  {i.App}" : "") + (i.Command ? "  ·  command" : ""),
            $"Couldn't send ({i.Attempts}×): {i.LastError ?? "unknown error"}")).ToList();
        PendingSection.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var paste = _app.Settings.Shortcuts.Chord(ShortcutAction.PasteLast);
        PendingHint.Text = "Saved on this PC, encrypted, because they couldn't be sent. They're retried automatically when the connection is back; " +
                           "the text then appears in History" + (paste is null ? "." : $" and {paste.ToDisplayString()} pastes the latest.") +
                           " Retry copies the text to the clipboard.";
    }

    async void RetryPending_Click(object sender, RoutedEventArgs e)
    {
        if (_app.Controller is not { } c || ((FrameworkElement)sender).Tag is not string id) return;
        var btn = (Button)sender;
        btn.IsEnabled = false;
        try
        {
            var text = await c.RetryToClipboardAsync(id);
            MessageBox.Show(this, string.IsNullOrWhiteSpace(text) ? "Sent, but no speech was recognised." : "Done. The text is on your clipboard and in History.",
                "Japr", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, "Still couldn't send it: " + ex.Message, "Japr", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { btn.IsEnabled = true; }
        await RefreshAsync();
    }

    async void RetryAllPending_Click(object sender, RoutedEventArgs e)
    {
        if (_app.Controller is not { } c) return;
        var btn = (Button)sender;
        btn.IsEnabled = false;
        try
        {
            var before = c.Pending.Count;
            var done = await c.RecoverAsync(includeGivenUp: true);
            if (done < before)
                MessageBox.Show(this, done == 0 ? "Couldn't reach the backend. Try again once it's back." : $"Sent {done} of {before}. The rest still failed.",
                    "Japr", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { btn.IsEnabled = true; }
        await RefreshAsync();
    }

    void SavePending_Click(object sender, RoutedEventArgs e)
    {
        if (_app.Controller is not { } c || ((FrameworkElement)sender).Tag is not string id) return;
        if (c.Pending.Load(id) is not { } p)
        {
            MessageBox.Show(this, "This recording can't be read anymore.", "Japr", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"japr-{p.Info.When.LocalDateTime:yyyyMMdd-HHmmss}.wav",
            Filter = "WAV audio (*.wav)|*.wav",
        };
        if (dlg.ShowDialog(this) == true) File.WriteAllBytes(dlg.FileName, p.Wav);
    }

    void DeletePending_Click(object sender, RoutedEventArgs e)
    {
        if (_app.Controller is not { } c || ((FrameworkElement)sender).Tag is not string id) return;
        if (MessageBox.Show(this, "Delete this recording? It can't be recovered.", "Japr", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        c.Pending.Remove(id);
        LoadPending();
    }

    async Task LoadDictionaryAsync(IBackend backend)
    {
        var terms = await backend.GetDictionaryAsync();
        TermList.Children.Clear();
        foreach (var t in terms.OrderBy(t => t.Term, StringComparer.OrdinalIgnoreCase))
        {
            var chip = new Button
            {
                Style = (Style)FindResource("TermChip"),
                Content = (t.Source == "learned" ? "✦ " : "") + t.Term + "   ✕",
                Tag = t.Term,
                ToolTip = t.Source == "learned" ? "Learned from your corrections. Click to remove." : "Click to remove",
            };
            chip.Click += async (_, _) => { await Guard(backend.RemoveTermAsync(t.Term)); await LoadDictionaryAsync(backend); };
            TermList.Children.Add(chip);
        }
        if (terms.Count == 0) TermList.Children.Add(new TextBlock { Style = (Style)FindResource("Sub"), Text = "No words yet. Add names, products and acronyms you use." });
    }

    async void AddTerm_Click(object sender, RoutedEventArgs e)
    {
        var term = NewTerm.Text.Trim();
        if (term.Length == 0 || _app.Backend is not { } b) return;
        await Guard(b.AddTermAsync(term));
        NewTerm.Clear();
        await LoadDictionaryAsync(b);
    }

    void NewTerm_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) AddTerm_Click(sender, e);
    }

    async Task LoadSnippetsAsync(IBackend backend) =>
        SnippetList.ItemsSource = (await backend.GetSnippetsAsync()).OrderBy(kv => kv.Key).ToList();

    async void AddSnippet_Click(object sender, RoutedEventArgs e)
    {
        var cue = SnipCue.Text.Trim();
        var text = SnipText.Text;
        if (cue.Length == 0 || text.Trim().Length == 0 || _app.Backend is not { } b) return;
        await Guard(b.SetSnippetAsync(cue, text));
        SnipCue.Clear();
        SnipText.Clear();
        await LoadSnippetsAsync(b);
    }

    async void RemoveSnippet_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is not string cue || _app.Backend is not { } b) return;
        await Guard(b.RemoveSnippetAsync(cue));
        await LoadSnippetsAsync(b);
    }

    async Task LoadStylesAsync(IBackend backend)
    {
        var styles = await backend.GetStylesAsync();
        StyleCards.Children.Clear();
        foreach (var (cat, title, hint) in Categories)
        {
            var current = styles.TryGetValue(cat, out var v) ? v : TextRules.DefaultStyles.GetValueOrDefault(cat, "casual");
            var card = new Border { Style = (Style)FindResource("Card") };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 17 });
            stack.Children.Add(new TextBlock { Style = (Style)FindResource("Sub"), Text = hint, Margin = new Thickness(0, 2, 0, 8) });
            var chips = new WrapPanel();
            foreach (var (style, label) in StyleChoices)
            {
                if (style == "code" && cat != "code") continue;
                var rb = new RadioButton
                {
                    Style = (Style)FindResource("Chip"),
                    GroupName = "style_" + cat,
                    Content = label,
                    IsChecked = style == current,
                    ToolTip = Prompts.StyleRules.GetValueOrDefault(style, ""),
                };
                rb.Checked += async (_, _) => await Guard(backend.SetStyleAsync(cat, style));
                chips.Children.Add(rb);
            }
            stack.Children.Add(chips);
            card.Child = stack;
            StyleCards.Children.Add(card);
        }
    }

    async Task Guard(Task t)
    {
        try { await t; }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Japr", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // ---------- settings ----------

    void LoadSettings()
    {
        _loadingSettings = true;
        var s = _app.Settings;
        ModeEngine.IsChecked = s.Mode == ConnectionMode.Engine;
        ModeDirect.IsChecked = s.Mode == ConnectionMode.Direct;
        EngineUrl.Text = s.EngineUrl;
        EngineToken.Password = s.EngineToken;
        CfId.Text = s.CfAccessClientId;
        CfSecret.Password = s.CfAccessClientSecret;
        SttProvider.SelectedItem = SttProvider.Items.Cast<Provider>().FirstOrDefault(p => p.Name == s.SttProvider) ?? Provider.Find("Custom");
        LlmProvider.SelectedItem = LlmProvider.Items.Cast<Provider>().FirstOrDefault(p => p.Name == s.LlmProvider) ?? Provider.Find("Custom");
        SttUrl.Text = s.SttBaseUrl; SttKey.Password = s.SttKey; SttModel.Text = s.SttModel;
        LlmUrl.Text = s.LlmBaseUrl; LlmKey.Password = s.LlmKey; LlmModel.Text = s.LlmModel;

        Mic.Items.Clear();
        Mic.Items.Add("System default");
        foreach (var d in MicRecorder.Devices()) Mic.Items.Add(d);
        Mic.SelectedIndex = Math.Clamp(s.MicrophoneIndex + 1, 0, Mic.Items.Count - 1);
        LanguageBox.Text = s.Language;
        OptSounds.IsChecked = s.Sounds;
        OptBar.IsChecked = s.ShowBarWhenIdle;
        _loadedBarEdge = s.BarEdge;
        BarPos.SelectedItem = BarPos.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == s.BarEdge.ToString());
        OptLogin.IsChecked = s.StartAtLogin;
        OptLearn.IsChecked = s.LearnFromEdits;
        OptHistory.IsChecked = s.KeepHistory;
        OptPending.IsChecked = s.KeepFailedRecordings;
        OptClipboard.IsChecked = s.RestoreClipboard;
        UpdateModePanels();
        _loadingSettings = false;
    }

    void Mode_Checked(object sender, RoutedEventArgs e) => UpdateModePanels();

    void UpdateModePanels()
    {
        if (EnginePanel is null) return;
        var engine = ModeEngine.IsChecked == true;
        EnginePanel.Visibility = engine ? Visibility.Visible : Visibility.Collapsed;
        DirectPanel.Visibility = DirectNote.Visibility = engine ? Visibility.Collapsed : Visibility.Visible;
    }

    void SttProvider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || SttProvider.SelectedItem is not Provider p || p.Name == "Custom") return;
        SttUrl.Text = p.BaseUrl;
        SttModel.Text = p.SttModel;
    }

    void LlmProvider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || LlmProvider.SelectedItem is not Provider p || p.Name == "Custom") return;
        LlmUrl.Text = p.BaseUrl;
        LlmModel.Text = p.LlmModel;
        // Same provider for both halves: reuse the key so the user types it once.
        if (LlmKey.Password.Length == 0 && SttProvider.SelectedItem is Provider sp && sp.Name == p.Name) LlmKey.Password = SttKey.Password;
    }

    void ReadConnection(AppSettings s)
    {
        s.Mode = ModeEngine.IsChecked == true ? ConnectionMode.Engine : ConnectionMode.Direct;
        (s.EngineUrl, s.EngineToken) = Invite.Parse(EngineUrl.Text, EngineToken.Password);
        EngineUrl.Text = s.EngineUrl;
        EngineToken.Password = s.EngineToken;
        s.CfAccessClientId = CfId.Text.Trim();
        s.CfAccessClientSecret = CfSecret.Password.Trim();
        s.SttProvider = (SttProvider.SelectedItem as Provider)?.Name ?? "Custom";
        s.SttBaseUrl = SttUrl.Text.Trim().TrimEnd('/');
        s.SttKey = SttKey.Password.Trim();
        s.SttModel = SttModel.Text.Trim();
        s.LlmProvider = (LlmProvider.SelectedItem as Provider)?.Name ?? "Custom";
        s.LlmBaseUrl = LlmUrl.Text.Trim().TrimEnd('/');
        s.LlmKey = LlmKey.Password.Trim();
        s.LlmModel = LlmModel.Text.Trim();
    }

    async void SaveTest_Click(object sender, RoutedEventArgs e)
    {
        ReadConnection(_app.Settings);
        _app.SaveSettings();
        if (!_app.Settings.IsConfigured)
        {
            Show(TestResult, false, "Fill in a valid URL (and models in BYOK mode).");
            return;
        }
        Show(TestResult, null, "Testing…");
        try
        {
            if (_app.Backend is DirectBackend { SpeechToText: LocalParakeet { IsDownloaded: false } parakeet })
            {
                var mb = LocalParakeet.DownloadBytes / 1_000_000;
                var progress = new Progress<double>(p => Show(TestResult, null, $"Downloading the speech model: {p * mb:0} of {mb} MB"));
                await parakeet.DownloadAsync(progress);
            }
            var msg = await _app.Backend!.CheckAsync();
            Show(TestResult, true, "✓ " + msg);
            if (!_app.Settings.OnboardingDone) { _app.Settings.OnboardingDone = true; _app.SaveSettings(); }
        }
        catch (Exception ex) { Show(TestResult, false, "✕ " + ex.Message); }
        await RefreshAsync();
    }

    void Show(TextBlock tb, bool? ok, string text)
    {
        tb.Text = text;
        tb.Foreground = (System.Windows.Media.Brush)FindResource(ok == true ? "Good" : ok == false ? "Bad" : "Muted");
    }

    void SaveGeneral_Click(object sender, RoutedEventArgs e)
    {
        var s = _app.Settings;
        s.MicrophoneIndex = Mic.SelectedIndex - 1;
        s.Language = LanguageBox.Text.Trim();
        s.Sounds = OptSounds.IsChecked == true;
        s.ShowBarWhenIdle = OptBar.IsChecked == true;
        // Picking a different edge centres the bar on it; keeping the same edge keeps where it was dragged.
        if (BarPos.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse<BarEdge>(tag, out var edge) && edge != _loadedBarEdge)
        {
            s.BarEdge = edge;
            s.BarOffset = 0.5;
            _loadedBarEdge = edge;
        }
        s.StartAtLogin = OptLogin.IsChecked == true;
        s.LearnFromEdits = OptLearn.IsChecked == true;
        s.KeepHistory = OptHistory.IsChecked == true;
        s.KeepFailedRecordings = OptPending.IsChecked == true;
        s.RestoreClipboard = OptClipboard.IsChecked == true;
        _app.SaveSettings();
        MessageBox.Show(this, "Saved.", "Japr");
    }

    void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.LogFile)!);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetDirectoryName(Paths.LogFile)}\"") { UseShellExecute = true });
    }

    void Theme_Click(object sender, RoutedEventArgs e)
    {
        _app.SetTheme(_app.Settings.Theme == "dark" ? "light" : "dark");
        UpdateThemeButton();
    }

    void UpdateThemeButton() => ThemeBtn.Content = _app.Settings.Theme == "dark" ? "☀  Light mode" : "☾  Dark mode";
}
