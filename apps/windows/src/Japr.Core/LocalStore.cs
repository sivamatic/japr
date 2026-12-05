using System.Text.Json;

namespace Japr.Core;

/// <summary>JSON-file store used in direct (BYOK) mode. Same data as the engine's SQLite store.</summary>
public sealed class LocalStore
{
    sealed class Data
    {
        public List<DictionaryEntry> Dictionary { get; set; } = new();
        public Dictionary<string, string> Snippets { get; set; } = new();
        public Dictionary<string, string> Styles { get; set; } = new(TextRules.DefaultStyles);
        public List<HistoryItem> History { get; set; } = new();
        public long NextId { get; set; } = 1;
    }

    const int MaxHistory = 5000;
    readonly string? _path;
    readonly object _lock = new();
    readonly Data _d;

    public bool KeepText { get; set; } = true;

    public LocalStore(string? path)
    {
        _path = path;
        _d = Load(path) ?? new Data();
        foreach (var (k, v) in TextRules.DefaultStyles) _d.Styles.TryAdd(k, v);
    }

    static Data? Load(string? path)
    {
        if (path is null || !File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<Data>(File.ReadAllText(path), Json.Options); }
        catch (JsonException)
        {
            File.Copy(path, path + ".corrupt", true);
            return null;
        }
    }

    void Save()
    {
        if (_path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_d, Json.Options));
        File.Move(tmp, _path, true);
    }

    T Locked<T>(Func<T> f, bool save = false)
    {
        lock (_lock)
        {
            var r = f();
            if (save) Save();
            return r;
        }
    }

    public List<string> Terms() => Locked(() => _d.Dictionary.Select(e => e.Term).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList());
    public List<DictionaryEntry> Dictionary() => Locked(() => _d.Dictionary.OrderBy(e => e.Term, StringComparer.OrdinalIgnoreCase).ToList());

    public bool AddTerm(string term, string source = "manual") => Locked(() =>
    {
        term = term.Trim();
        if (term.Length == 0 || term.Length > 80 || _d.Dictionary.Any(e => e.Term == term)) return false;
        _d.Dictionary.Add(new DictionaryEntry { Term = term, Source = source });
        return true;
    }, save: true);

    public bool RemoveTerm(string term) => Locked(() => _d.Dictionary.RemoveAll(e => e.Term == term) > 0, save: true);

    static string NormCue(string cue) => string.Join(' ', cue.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public Dictionary<string, string> Snippets() => Locked(() => new Dictionary<string, string>(_d.Snippets));

    public void SetSnippet(string cue, string body) => Locked(() =>
    {
        cue = NormCue(cue);
        if (cue.Length == 0 || string.IsNullOrEmpty(body)) throw new ArgumentException("cue and text are required");
        _d.Snippets[cue] = body;
        return true;
    }, save: true);

    public bool RemoveSnippet(string cue) => Locked(() => _d.Snippets.Remove(NormCue(cue)), save: true);

    public Dictionary<string, string> Styles() => Locked(() => new Dictionary<string, string>(_d.Styles));
    public string StyleFor(string category) => Locked(() => _d.Styles.GetValueOrDefault(category, "casual"));

    public void SetStyle(string category, string style) => Locked(() =>
    {
        if (!Categorizer.Categories.Contains(category) || !TextRules.Styles.Contains(style))
            throw new ArgumentException("unknown category or style");
        _d.Styles[category] = style;
        return true;
    }, save: true);

    public void AddHistory(string kind, string app, string category, string raw, string clean, double sttMs, double llmMs) => Locked(() =>
    {
        _d.History.Add(new HistoryItem
        {
            Id = _d.NextId++, Ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0, Kind = kind, App = app, Category = category,
            Raw = KeepText ? raw : null, Clean = KeepText ? clean : null, Words = TextRules.CountWords(clean), SttMs = sttMs, LlmMs = llmMs,
        });
        if (_d.History.Count > MaxHistory) _d.History.RemoveRange(0, _d.History.Count - MaxHistory);
        return true;
    }, save: true);

    public List<HistoryItem> History(string? query, int limit) => Locked(() =>
    {
        IEnumerable<HistoryItem> items = Enumerable.Reverse(_d.History);
        if (!string.IsNullOrWhiteSpace(query))
            items = items.Where(h => (h.Clean ?? "").Contains(query, StringComparison.OrdinalIgnoreCase)
                                  || (h.Raw ?? "").Contains(query, StringComparison.OrdinalIgnoreCase));
        return items.Take(Math.Clamp(limit, 1, 500)).ToList();
    });

    public int ClearHistory() => Locked(() =>
    {
        var n = _d.History.Count;
        _d.History.Clear();
        return n;
    }, save: true);

    public UsageStats Stats() => Locked(() => new UsageStats
    {
        Dictations = _d.History.Count,
        Words = _d.History.Sum(h => h.Words),
        AvgSttMs = _d.History.Count > 0 ? _d.History.Average(h => h.SttMs ?? 0) : null,
        AvgLlmMs = _d.History.Count > 0 ? _d.History.Average(h => h.LlmMs ?? 0) : null,
        TopApps = _d.History.Where(h => !string.IsNullOrEmpty(h.App)).GroupBy(h => h.App!)
            .Select(g => new AppCount { App = g.Key, N = g.Count() }).OrderByDescending(a => a.N).Take(5).ToList(),
    });
}
