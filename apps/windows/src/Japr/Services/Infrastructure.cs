using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Japr.Core;
using Japr.Interop;

namespace Japr.Services;

public static class Paths
{
    public static readonly string Root = Environment.GetEnvironmentVariable("JAPR_HOME") is { Length: > 0 } home
        ? home
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Japr");
    public static string Settings => Path.Combine(Root, "settings.json");
    public static string LocalStore => Path.Combine(Root, "local-store.json");
    public static string Pending => Path.Combine(Root, "pending");
    public static string LogFile => Path.Combine(Root, "logs", "japr.log");
}

public static class Log
{
    static readonly object Gate = new();

    public static void Info(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Paths.LogFile)!);
                var fi = new FileInfo(Paths.LogFile);
                if (fi.Exists && fi.Length > 2_000_000) File.Move(Paths.LogFile, Paths.LogFile + ".1", true);
                File.AppendAllText(Paths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
    }
}

/// <summary>Encrypts keys, tokens and unsent recordings with Windows DPAPI for the current user.</summary>
public sealed class DpapiProtector : ISecretProtector, IDataProtector
{
    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);

    public string Protect(string plain) =>
        "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));

    public string Unprotect(string stored)
    {
        if (!stored.StartsWith("dpapi:")) return stored;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored[6..]), null, DataProtectionScope.CurrentUser)); }
        catch (CryptographicException) { return ""; }
    }
}

/// <summary>Short synthesized start/stop/error chimes, played from memory.</summary>
public static class Sounds
{
    static readonly IntPtr StartPtr = Pin(Tone(new[] { 660.0, 880.0 }, 55, 0.18));
    static readonly IntPtr StopPtr = Pin(Tone(new[] { 880.0, 660.0 }, 55, 0.18));
    static readonly IntPtr ErrorPtr = Pin(Tone(new[] { 300.0, 220.0 }, 90, 0.2));

    public static bool Enabled { get; set; } = true;
    public static void Start() => Play(StartPtr);
    public static void Stop() => Play(StopPtr);
    public static void Error() => Play(ErrorPtr);

    static void Play(IntPtr p)
    {
        if (Enabled) Native.PlaySound(p, IntPtr.Zero, Native.SND_MEMORY | Native.SND_ASYNC | Native.SND_NODEFAULT);
    }

    static IntPtr Pin(byte[] wav)
    {
        var p = Marshal.AllocHGlobal(wav.Length); // lives for the process lifetime
        Marshal.Copy(wav, 0, p, wav.Length);
        return p;
    }

    static byte[] Tone(double[] freqs, int msEach, double volume)
    {
        const int rate = 16000;
        var n = rate * msEach / 1000;
        var samples = new short[n * freqs.Length];
        for (var f = 0; f < freqs.Length; f++)
            for (var i = 0; i < n; i++)
            {
                var env = Math.Min(1, Math.Min(i, n - i) / (n * 0.15));
                samples[f * n + i] = (short)(Math.Sin(2 * Math.PI * freqs[f] * i / rate) * env * volume * short.MaxValue);
            }
        return WavEncoder.Encode(samples, rate);
    }
}

public static class StartupRegistration
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "Japr";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (key is null) return;
            if (enabled && Environment.ProcessPath is { } exe) key.SetValue(Name, $"\"{exe}\" --background");
            else key.DeleteValue(Name, false);
        }
        catch (Exception e) { Log.Info($"startup registration: {e.Message}"); }
    }
}
