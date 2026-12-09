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

    /// <summary>Reads a PCM16 WAV (any channel count, first channel kept) into floats in -1..1.</summary>
    public static (int SampleRate, float[] Samples) DecodePcm16(byte[] wav)
    {
        if (wav.Length < 12 || wav[0] != 'R' || wav[1] != 'I' || wav[8] != 'W') throw new FormatException("not a WAV file");
        int rate = SampleRate, channels = 1, bits = 16, pos = 12;
        while (pos + 8 <= wav.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(wav, pos, 4);
            var len = BitConverter.ToInt32(wav, pos + 4);
            var body = pos + 8;
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(wav, body + 2);
                rate = BitConverter.ToInt32(wav, body + 4);
                bits = BitConverter.ToInt16(wav, body + 14);
            }
            else if (id == "data")
            {
                if (bits != 16) throw new FormatException($"expected 16-bit PCM, got {bits}-bit");
                len = Math.Min(len, wav.Length - body);
                var frames = len / (2 * channels);
                var samples = new float[frames];
                for (var i = 0; i < frames; i++) samples[i] = BitConverter.ToInt16(wav, body + i * 2 * channels) / 32768f;
                return (rate, samples);
            }
            pos = body + len + (len & 1);
        }
        throw new FormatException("WAV has no data chunk");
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
