using System.Diagnostics;
using System.Security.Cryptography;
using SherpaOnnx;

namespace Japr.Core;

/// <summary>NVIDIA Parakeet TDT 0.6B v3 (int8 ONNX) running inside the app through sherpa-onnx: free, offline, no server.
/// The same model the Spark serves, so on-device and server transcripts match. 25 European languages, auto-detected.</summary>
public sealed class LocalParakeet : ISpeechToText
{
    public const string Scheme = "local";
    public const string ModelName = "parakeet-tdt-0.6b-v3-int8";
    public const string BaseUrl = Scheme + "://parakeet";
    const string Repo = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/ed5d745623472f97cfc2e6c2916ee248798fc5a8/";

    public sealed record ModelFile(string Name, long Size, string Sha256);

    // Pinned to one Hugging Face commit so a re-upload can't change what runs on users' PCs.
    public static readonly ModelFile[] Files =
    {
        new("encoder.int8.onnx", 652_282_294, "1afbe69c1ffdabee94755f42e4daf1d93549131a3da11356bda84fcef0f2c479"),
        new("decoder.int8.onnx", 11_845_274, "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5"),
        new("joiner.int8.onnx", 6_355_277, "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98"),
        new("tokens.txt", 93_939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d"),
    };

    public static long DownloadBytes => Files.Sum(f => f.Size);

    // One recognizer per process: it holds ~700 MB, and the app rebuilds its backend whenever settings are saved.
    static readonly SemaphoreSlim Gate = new(1, 1);
    static OfflineRecognizer? _recognizer;
    static string? _loadedDir;

    static readonly HttpClient Downloader = new() { Timeout = Timeout.InfiniteTimeSpan };

    public string ModelDir { get; }

    public LocalParakeet(string modelsRoot) => ModelDir = Path.Combine(modelsRoot, ModelName);

    public static bool IsLocal(string baseUrl) => baseUrl.StartsWith(Scheme + "://", StringComparison.OrdinalIgnoreCase);

    public bool IsDownloaded => Files.All(f => new FileInfo(Path.Combine(ModelDir, f.Name)) is { Exists: true } fi && fi.Length == f.Size);

    /// <summary>Downloads the model files that are missing, checking size and SHA-256. Progress is 0..1 over all bytes.</summary>
    public async Task DownloadAsync(IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(ModelDir);
        long done = 0, total = DownloadBytes;
        foreach (var f in Files)
        {
            var target = Path.Combine(ModelDir, f.Name);
            if (new FileInfo(target) is { Exists: true } fi && fi.Length == f.Size) { done += f.Size; progress?.Report((double)done / total); continue; }
            var part = target + ".part";
            try
            {
                using var res = await Downloader.GetAsync(Repo + f.Name, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!res.IsSuccessStatusCode) throw new BackendException($"speech model download: HTTP {(int)res.StatusCode} for {f.Name}", (int)res.StatusCode);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long got = 0;
                await using (var src = await res.Content.ReadAsStreamAsync(ct))
                await using (var dst = File.Create(part))
                {
                    var buf = new byte[1 << 20];
                    int n;
                    while ((n = await src.ReadAsync(buf, ct)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n), ct);
                        sha.AppendData(buf, 0, n);
                        got += n;
                        progress?.Report((double)(done + got) / total);
                    }
                }
                var hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                if (got != f.Size || (f.Sha256.Length > 0 && hash != f.Sha256))
                    throw new BackendException($"speech model download: {f.Name} failed its integrity check; try again");
                File.Move(part, target, overwrite: true);
                done += f.Size;
            }
            catch (HttpRequestException e)
            {
                throw new BackendException($"speech model download: cannot reach huggingface.co ({e.Message})", null, e);
            }
            finally
            {
                if (File.Exists(part)) File.Delete(part);
            }
        }
    }

    /// <summary>Loads the model so the first dictation doesn't pay for it.</summary>
    public Task WarmUpAsync() => IsDownloaded ? Task.Run(async () =>
    {
        await Gate.WaitAsync();
        try { Load(); }
        finally { Gate.Release(); }
    }) : Task.CompletedTask;

    public async Task<(string Text, double Ms)> TranscribeAsync(byte[] wav, string model, string? language, CancellationToken ct = default)
    {
        if (!IsDownloaded)
            throw new BackendException($"The built-in speech model isn't downloaded yet. Open Settings and click Save and test to download it ({DownloadBytes / 1_000_000} MB).");
        var (rate, samples) = WavEncoder.DecodePcm16(wav);
        var sw = Stopwatch.StartNew();
        await Gate.WaitAsync(ct);
        try
        {
            return await Task.Run(() =>
            {
                var recognizer = Load();
                using var stream = recognizer.CreateStream();
                stream.AcceptWaveform(rate, samples);
                recognizer.Decode(stream);
                return (stream.Result.Text.Trim(), sw.Elapsed.TotalMilliseconds);
            }, ct);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new BackendException($"built-in speech-to-text could not start on this PC ({e.Message})", null, e);
        }
        finally
        {
            Gate.Release();
        }
    }

    OfflineRecognizer Load()
    {
        if (_recognizer != null && _loadedDir == ModelDir) return _recognizer;
        _recognizer?.Dispose();
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = WavEncoder.SampleRate;
        config.FeatConfig.FeatureDim = 128;
        config.ModelConfig.Transducer.Encoder = Path.Combine(ModelDir, "encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = Path.Combine(ModelDir, "decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = Path.Combine(ModelDir, "joiner.int8.onnx");
        config.ModelConfig.Tokens = Path.Combine(ModelDir, "tokens.txt");
        config.ModelConfig.ModelType = "nemo_transducer";
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        config.ModelConfig.Debug = 0;
        config.DecodingMethod = "greedy_search";
        _recognizer = new OfflineRecognizer(config);
        _loadedDir = ModelDir;
        return _recognizer;
    }
}
