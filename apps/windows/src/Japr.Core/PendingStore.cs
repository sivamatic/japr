using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Japr.Core;

/// <summary>Encrypts bytes at rest (DPAPI in the app, identity in tests).</summary>
public interface IDataProtector
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
}

public sealed class PlainDataProtector : IDataProtector
{
    public byte[] Protect(byte[] data) => data;
    public byte[] Unprotect(byte[] data) => data;
}

/// <summary>A recording that couldn't be sent. Audio and context are kept encrypted next to this metadata.</summary>
public sealed class PendingRecording
{
    public string Id { get; set; } = "";
    public DateTimeOffset When { get; set; }
    public bool Command { get; set; }
    public string App { get; set; } = "";
    public double Seconds { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

/// <summary>
/// Keeps recordings that failed to send so they survive restarts and can be retried.
/// Each item is <c>{id}.json</c> (metadata) plus <c>{id}.bin</c> (encrypted context + WAV).
/// </summary>
public sealed class PendingStore
{
    public const int MaxItems = 50;
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    readonly string _dir;
    readonly IDataProtector _protector;
    readonly object _lock = new();

    public PendingStore(string dir, IDataProtector protector) => (_dir, _protector) = (dir, protector);

    string Meta(string id) => Path.Combine(_dir, id + ".json");
    string Blob(string id) => Path.Combine(_dir, id + ".bin");

    public PendingRecording Add(byte[] wav, DictationContext ctx, bool command, string? error, DateTimeOffset? now = null)
    {
        var when = now ?? DateTimeOffset.Now;
        var item = new PendingRecording
        {
            Id = $"{when.UtcDateTime:yyyyMMddTHHmmssfff}-{Guid.NewGuid():N}"[..27],
            When = when, Command = command, App = Categorizer.NormaliseApp(ctx.App),
            Seconds = Math.Max(0, wav.Length - 44) / (WavEncoder.SampleRate * 2.0),
            Attempts = 1, LastError = error,
        };
        var ctxBytes = JsonSerializer.SerializeToUtf8Bytes(ctx, Json.Options);
        var payload = new byte[4 + ctxBytes.Length + wav.Length];
        BinaryPrimitives.WriteInt32LittleEndian(payload, ctxBytes.Length);
        ctxBytes.CopyTo(payload, 4);
        wav.CopyTo(payload, 4 + ctxBytes.Length);
        lock (_lock)
        {
            Directory.CreateDirectory(_dir);
            WriteAtomic(Blob(item.Id), _protector.Protect(payload));
            WriteMeta(item);
            PruneLocked(when);
        }
        return item;
    }

    /// <summary>Newest first.</summary>
    public List<PendingRecording> List()
    {
        lock (_lock)
        {
            if (!Directory.Exists(_dir)) return new();
            var items = new List<PendingRecording>();
            foreach (var f in Directory.EnumerateFiles(_dir, "*.json"))
            {
                var item = ReadMeta(f);
                if (item != null && File.Exists(Blob(item.Id))) items.Add(item);
            }
            return items.OrderByDescending(i => i.When).ToList();
        }
    }

    public int Count => List().Count;

    public (byte[] Wav, DictationContext Context, PendingRecording Info)? Load(string id)
    {
        lock (_lock)
        {
            if (!IsSafeId(id) || !File.Exists(Blob(id)) || ReadMeta(Meta(id)) is not { } info) return null;
            try
            {
                var payload = _protector.Unprotect(File.ReadAllBytes(Blob(id)));
                var n = BinaryPrimitives.ReadInt32LittleEndian(payload);
                var ctx = JsonSerializer.Deserialize<DictationContext>(payload.AsSpan(4, n), Json.Options) ?? new();
                return (payload[(4 + n)..], ctx, info);
            }
            catch (Exception e) when (e is IOException or JsonException or ArgumentException or System.Security.Cryptography.CryptographicException)
            {
                return null;
            }
        }
    }

    public void MarkFailed(string id, string error)
    {
        lock (_lock)
        {
            if (!IsSafeId(id) || ReadMeta(Meta(id)) is not { } item) return;
            item.Attempts++;
            item.LastError = error;
            WriteMeta(item);
        }
    }

    public bool Remove(string id)
    {
        lock (_lock)
        {
            if (!IsSafeId(id)) return false;
            var existed = File.Exists(Blob(id));
            File.Delete(Blob(id));
            File.Delete(Meta(id));
            return existed;
        }
    }

    /// <summary>Drops items older than <see cref="MaxAge"/> and keeps at most <see cref="MaxItems"/>. Returns how many were removed.</summary>
    public int Prune(DateTimeOffset? now = null)
    {
        lock (_lock) return PruneLocked(now ?? DateTimeOffset.Now);
    }

    int PruneLocked(DateTimeOffset now)
    {
        if (!Directory.Exists(_dir)) return 0;
        var removed = 0;
        var metas = Directory.EnumerateFiles(_dir, "*.json").Select(f => (File: f, Item: ReadMeta(f))).ToList();
        // Orphans and unreadable metadata.
        foreach (var (f, item) in metas.Where(m => m.Item is null || !File.Exists(Blob(m.Item.Id))))
        {
            File.Delete(f);
            if (item != null) removed++;
        }
        var live = metas.Where(m => m.Item != null && File.Exists(Blob(m.Item.Id))).Select(m => m.Item!).OrderByDescending(i => i.When).ToList();
        foreach (var (item, i) in live.Select((x, i) => (x, i)))
            if (i >= MaxItems || now - item.When > MaxAge) { File.Delete(Blob(item.Id)); File.Delete(Meta(item.Id)); removed++; }
        foreach (var bin in Directory.EnumerateFiles(_dir, "*.bin"))
            if (!File.Exists(Path.ChangeExtension(bin, ".json"))) File.Delete(bin);
        return removed;
    }

    static bool IsSafeId(string id) => id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    static PendingRecording? ReadMeta(string path)
    {
        try { return JsonSerializer.Deserialize<PendingRecording>(File.ReadAllText(path), Json.Options); }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    void WriteMeta(PendingRecording item) =>
        WriteAtomic(Meta(item.Id), Encoding.UTF8.GetBytes(JsonSerializer.Serialize(item, Json.Options)));

    static void WriteAtomic(string path, byte[] data)
    {
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, true);
    }
}
