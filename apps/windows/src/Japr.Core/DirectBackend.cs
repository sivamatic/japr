namespace Japr.Core;

/// <summary>Turns a 16 kHz mono PCM16 WAV into text: an OpenAI-compatible endpoint or a model running inside the app.</summary>
public interface ISpeechToText
{
    Task<(string Text, double Ms)> TranscribeAsync(byte[] wav, string model, string? language, CancellationToken ct = default);
}

/// <summary>Bring-your-own-key mode: the app runs the same pipeline as the engine, calling any OpenAI-compatible
/// speech-to-text and chat endpoints directly. Port of engine/dictation_engine/pipeline.py.</summary>
public sealed class DirectBackend : IBackend
{
    readonly ISpeechToText _stt;
    readonly OpenAiClient _llm;
    readonly string _sttModel, _llmModel;
    readonly LocalStore _store;
    readonly int _passthroughWords;

    public DirectBackend(ISpeechToText stt, string sttModel, OpenAiClient llm, string llmModel, LocalStore store, int passthroughWords = 2)
    {
        (_stt, _sttModel, _llm, _llmModel, _store, _passthroughWords) = (stt, sttModel, llm, llmModel, store, passthroughWords);
    }

    public ISpeechToText SpeechToText => _stt;

    public string Describe => $"Direct: {_sttModel} + {_llmModel}";
    public LocalStore Store => _store;

    public async Task<string> CheckAsync(CancellationToken ct = default)
    {
        var (text, _) = await _llm.ChatAsync(new[] { new ChatMessage("user", "Reply with the single word: ok") }, _llmModel, 8, ct);
        // A short silent clip checks the speech-to-text key and model without spending much.
        await _stt.TranscribeAsync(WavEncoder.Encode(new short[16000 / 2]), _sttModel, "en", ct);
        return $"Speech-to-text and clean-up both answered ({(text.Length > 0 ? text : "empty reply")})";
    }

    public async Task<DictationResult> DictateAsync(byte[] wav, DictationContext ctx, CancellationToken ct = default)
    {
        var (raw, sttMs) = await _stt.TranscribeAsync(wav, _sttModel, ctx.Language, ct);
        var res = await CleanAsync(raw, ctx, ct);
        res.SttMs = sttMs;
        Record("dictation", ctx, res);
        return res;
    }

    public async Task<DictationResult> CleanAsync(string raw, DictationContext ctx, CancellationToken ct = default)
    {
        var category = Categorizer.Categorize(ctx.App, ctx.Title, ctx.Url);
        var style = ctx.Style ?? _store.StyleFor(category);
        var (text, enter) = TextRules.SplitEnter(raw.Trim());
        var res = new DictationResult { Raw = raw, Category = category, Style = style, Action = enter ? "enter" : null };
        var (marked, bodies) = TextRules.ExpandSnippets(text, _store.Snippets());
        res.Snippets = bodies;
        if (bodies.Count > 0 && TextRules.OnlyPlaceholders(marked))
            res.Text = string.Concat(bodies);
        else if (TextRules.CountWords(marked) <= _passthroughWords)
            res.Text = TextRules.RestoreSnippets(TextRules.SimpleFormat(marked, style), bodies);
        else
        {
            var terms = _store.Terms();
            var openWhispr = Prompts.UseOpenWhisprShape(_llmModel, style);
            var (system, user) = openWhispr
                ? Prompts.OpenWhisprDictation(marked, style, category, terms, ctx.Language)
                : (Prompts.Dictation(style, category, Categorizer.NormaliseApp(ctx.App), terms, ctx.FieldText), marked);
            var (output, llmMs) = await _llm.ChatAsync(new[] { new ChatMessage("system", system), new ChatMessage("user", user) }, _llmModel, 1024, ct);
            if (Prompts.IsOpenWhispr(_llmModel)) output = TextRules.RepairPlaceholders(output, bodies.Count);
            res.LlmMs = llmMs;
            res.UsedLlm = true;
            res.Text = TextRules.RestoreSnippets(output.Length > 0 ? output : TextRules.SimpleFormat(marked, style), bodies);
        }
        return res;
    }

    public async Task<DictationResult> CommandAsync(byte[] wav, DictationContext ctx, CancellationToken ct = default)
    {
        if (Prompts.IsOpenWhispr(_llmModel))
            throw new BackendException("Commands need a general model. The OpenWhispr clean-up model only tidies dictation; pick another clean-up model in Settings to use commands.");
        var (instruction, sttMs) = await _stt.TranscribeAsync(wav, _sttModel, ctx.Language, ct);
        if (string.IsNullOrWhiteSpace(instruction)) throw new BackendException("Didn't catch an instruction");
        var msgs = Prompts.Command(instruction.Trim(), ctx.SelectedText, ctx.FieldText, _store.Terms());
        var (output, llmMs) = await _llm.ChatAsync(msgs, _llmModel, 2048, ct);
        var res = new DictationResult
        {
            Text = output, Raw = instruction, Category = Categorizer.Categorize(ctx.App, ctx.Title, ctx.Url), Style = "command",
            SttMs = sttMs, LlmMs = llmMs, UsedLlm = true, ReplaceSelection = !string.IsNullOrEmpty(ctx.SelectedText),
        };
        Record("command", ctx, res);
        return res;
    }

    void Record(string kind, DictationContext ctx, DictationResult res)
    {
        if (res.Text.Length > 0)
            _store.AddHistory(kind, Categorizer.NormaliseApp(ctx.App), res.Category, res.Raw, res.Text, res.SttMs, res.LlmMs);
    }

    public Task<List<DictionaryEntry>> GetDictionaryAsync() => Task.FromResult(_store.Dictionary());
    public Task AddTermAsync(string term) { _store.AddTerm(term); return Task.CompletedTask; }
    public Task RemoveTermAsync(string term) { _store.RemoveTerm(term); return Task.CompletedTask; }
    public Task<Dictionary<string, string>> GetSnippetsAsync() => Task.FromResult(_store.Snippets());
    public Task SetSnippetAsync(string cue, string text) { _store.SetSnippet(cue, text); return Task.CompletedTask; }
    public Task RemoveSnippetAsync(string cue) { _store.RemoveSnippet(cue); return Task.CompletedTask; }
    public Task<Dictionary<string, string>> GetStylesAsync() => Task.FromResult(_store.Styles());
    public Task SetStyleAsync(string category, string style) { _store.SetStyle(category, style); return Task.CompletedTask; }
    public Task<List<HistoryItem>> GetHistoryAsync(string? query, int limit = 100) => Task.FromResult(_store.History(query, limit));
    public Task ClearHistoryAsync() { _store.ClearHistory(); return Task.CompletedTask; }
    public Task<UsageStats> GetStatsAsync() => Task.FromResult(_store.Stats());

    public Task<List<string>> LearnAsync(string original, string corrected) =>
        Task.FromResult(TextRules.LearnTerms(original, corrected).Where(t => _store.AddTerm(t, "learned")).ToList());
}
