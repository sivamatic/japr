namespace Japr.Core;

public static class WavEncoder
{
    public const int SampleRate = 16000;

    public static byte[] Encode(ReadOnlySpan<short> samples, int sampleRate = SampleRate)
    {
        var dataLen = samples.Length * 2;
        var buf = new byte[44 + dataLen];
        using var ms = new MemoryStream(buf);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8.ToArray()); w.Write(36 + dataLen); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(sampleRate); w.Write(sampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(dataLen);
        foreach (var s in samples) w.Write(s);
        return buf;
    }

    /// <summary>0..1 loudness for the waveform, roughly perceptual.</summary>
    public static double Level(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return 0;
        double sum = 0;
        foreach (var s in samples) sum += (double)s * s;
        var rms = Math.Sqrt(sum / samples.Length) / 32768.0;
        var db = 20 * Math.Log10(Math.Max(rms, 1e-6));
        return Math.Clamp((db + 55) / 45, 0, 1);
    }

    public static double Peak(ReadOnlySpan<short> samples)
    {
        int peak = 0;
        foreach (var s in samples) peak = Math.Max(peak, Math.Abs((int)s));
        return peak / 32768.0;
    }
}
