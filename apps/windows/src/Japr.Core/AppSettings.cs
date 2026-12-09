using System.Text.Json;

namespace Japr.Core;

public enum ConnectionMode { Engine, Direct }

public sealed record Provider(string Name, string BaseUrl, string SttModel, string LlmModel, string KeyUrl)
{
    public bool HasStt => SttModel.Length > 0;
    public bool HasLlm => LlmModel.Length > 0;
    public override string ToString() => Name;

    // Model names drift; they are defaults the user can edit (checked Dec 2026, unverified for future releases).
    public static readonly Provider[] All =
    {
        new("Groq", "https://api.groq.com/openai/v1", "whisper-large-v3-turbo", "llama-3.3-70b-versatile", "https://console.groq.com/keys"),
        new("OpenAI", "https://api.openai.com/v1", "gpt-4o-mini-transcribe", "gpt-4.1-mini", "https://platform.openai.com/api-keys"),
        new("OpenRouter", "https://openrouter.ai/api/v1", "", "meta-llama/llama-3.3-70b-instruct", "https://openrouter.ai/keys"),
        // Free, no key, nothing leaves this PC. Parakeet runs inside the app; the clean-up models run in Ollama.
        // OpenWhispr's clean-up models are fine-tuned for dictation: 2B suits most PCs, 0.8B fits 8 GB of RAM, 4B wants a GPU.
        new("Parakeet on this PC (built-in, free)", LocalParakeet.BaseUrl, LocalParakeet.ModelName, "",
            "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8"),
        new("Ollama on this PC: OpenWhispr 2B (free)", "http://127.0.0.1:11434/v1", "", "hf.co/OpenWhispr/openwhispr-text-edit-2b-GGUF:Q4_K_M", "https://ollama.com/download"),
        new("Ollama on this PC: OpenWhispr 0.8B, 8 GB PCs (free)", "http://127.0.0.1:11434/v1", "", "hf.co/OpenWhispr/openwhispr-text-edit-0.8b-GGUF:Q8_0", "https://ollama.com/download"),
        new("Ollama on this PC: OpenWhispr 4B, GPU (free)", "http://127.0.0.1:11434/v1", "", "hf.co/OpenWhispr/openwhispr-text-edit-4b-GGUF:Q4_K_M", "https://ollama.com/download"),
        new("Speaches on this PC (free)", "http://127.0.0.1:8000/v1", "Systran/faster-whisper-small", "", "https://speaches.ai"),
        new("Spark model servers (LAN)", "http://spark.local:8010/v1", "parakeet-tdt-0.6b-v3", "", ""),
        new("Spark llama-server (LAN)", "http://spark.local:8000/v1", "", "cleanup", ""),
        new("Custom", "", "", "", ""),
    };

    public static Provider Find(string name) => All.FirstOrDefault(p => p.Name == name) ?? All[^1];
}

public static class Invite
{
    /// <summary>A shared-engine host sends one line, "https://host#token=sd_...". Pasting it into the URL box fills both fields.</summary>
    public static (string Url, string Token) Parse(string urlText, string token)
    {
        var url = urlText.Trim();
        var i = url.IndexOf("#token=", StringComparison.Ordinal);
        if (i >= 0)
        {
            token = url[(i + 7)..].Trim();
            url = url[..i];
        }
        return (url.TrimEnd('/'), token.Trim());
    }
}

/// <summary>User settings. Secrets are stored encrypted by the app (DPAPI) via <see cref="ISecretProtector"/>.</summary>
public sealed class AppSettings
{
    public ConnectionMode Mode { get; set; } = ConnectionMode.Engine;

    public string EngineUrl { get; set; } = "";
    public string EngineToken { get; set; } = "";
    public string CfAccessClientId { get; set; } = "";
    public string CfAccessClientSecret { get; set; } = "";

    public string SttProvider { get; set; } = "Groq";
    public string SttBaseUrl { get; set; } = "https://api.groq.com/openai/v1";
    public string SttKey { get; set; } = "";
    public string SttModel { get; set; } = "whisper-large-v3-turbo";
    public string LlmProvider { get; set; } = "Groq";
    public string LlmBaseUrl { get; set; } = "https://api.groq.com/openai/v1";
    public string LlmKey { get; set; } = "";
    public string LlmModel { get; set; } = "llama-3.3-70b-versatile";

    public string Language { get; set; } = "";
    public int MicrophoneIndex { get; set; } = -1;
    public bool Sounds { get; set; } = true;
    public bool ShowBarWhenIdle { get; set; } = true;
    /// <summary>Screen edge for the bar, on whichever monitor has the active window.</summary>
    public BarEdge BarEdge { get; set; } = BarEdge.Bottom;
    /// <summary>Position along <see cref="BarEdge"/>, 0–1 (0.5 = middle). Set by dragging the bar.</summary>
    public double BarOffset { get; set; } = 0.5;
    public bool StartAtLogin { get; set; } = true;
    public bool LearnFromEdits { get; set; } = true;
    public bool KeepHistory { get; set; } = true;
    /// <summary>Save recordings that fail to send (encrypted, up to 7 days) so they can be retried.</summary>
    public bool KeepFailedRecordings { get; set; } = true;
    public bool RestoreClipboard { get; set; } = true;
    public string Theme { get; set; } = "light";
    public bool OnboardingDone { get; set; }
    public ShortcutSettings Shortcuts { get; set; } = new();

    public bool IsConfigured => Mode == ConnectionMode.Engine
        ? Uri.TryCreate(EngineUrl, UriKind.Absolute, out _)
        : Uri.TryCreate(SttBaseUrl, UriKind.Absolute, out _) && Uri.TryCreate(LlmBaseUrl, UriKind.Absolute, out _)
          && SttModel.Length > 0 && LlmModel.Length > 0;

    static readonly string[] SecretNames = { nameof(EngineToken), nameof(CfAccessClientSecret), nameof(SttKey), nameof(LlmKey) };

    public static AppSettings Load(string path, ISecretProtector protector)
    {
        if (!File.Exists(path)) return new AppSettings();
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json.Options) ?? new AppSettings();
            s.Shortcuts ??= new ShortcutSettings();
            s.MapSecrets(protector.Unprotect);
            return s;
        }
        catch (Exception e) when (e is JsonException or FormatException)
        {
            return new AppSettings();
        }
    }

    public void Save(string path, ISecretProtector protector)
    {
        var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, Json.Options), Json.Options)!;
        copy.MapSecrets(protector.Protect);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(copy, new JsonSerializerOptions(Json.Options)
        {
            WriteIndented = true,
            // Keep "Ctrl+Win" readable for people who edit the file by hand.
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
    }

    void MapSecrets(Func<string, string> f)
    {
        foreach (var name in SecretNames)
        {
            var p = typeof(AppSettings).GetProperty(name)!;
            var v = (string?)p.GetValue(this) ?? "";
            p.SetValue(this, v.Length == 0 ? "" : f(v));
        }
    }

    public IBackend CreateBackend(HttpClient http, string localStorePath) => Mode switch
    {
        ConnectionMode.Engine => new EngineBackend(http, EngineUrl, EngineToken, CfAccessClientId, CfAccessClientSecret),
        _ => new DirectBackend(CreateSpeechToText(http, localStorePath), SttModel, new OpenAiClient(http, LlmBaseUrl, LlmKey), LlmModel,
            new LocalStore(localStorePath) { KeepText = KeepHistory }),
    };

    ISpeechToText CreateSpeechToText(HttpClient http, string localStorePath) => LocalParakeet.IsLocal(SttBaseUrl)
        ? new LocalParakeet(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(localStorePath))!, "models"))
        : new OpenAiClient(http, SttBaseUrl, SttKey);
}

public interface ISecretProtector
{
    string Protect(string plain);
    string Unprotect(string stored);
}

public sealed class PlainProtector : ISecretProtector
{
    public string Protect(string plain) => plain;
    public string Unprotect(string stored) => stored;
}
