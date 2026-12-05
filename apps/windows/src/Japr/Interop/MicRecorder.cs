using System.Runtime.InteropServices;
using Japr.Core;
using static Japr.Interop.Native;

namespace Japr.Interop;

/// <summary>16 kHz mono 16-bit microphone capture through winmm waveIn (no external packages).
/// The device is opened only while recording, so the Windows mic indicator is off when idle.</summary>
public sealed class MicRecorder : IDisposable
{
    const int BufferMs = 50, BufferCount = 8;
    const int BufferBytes = WavEncoder.SampleRate * 2 * BufferMs / 1000;

    IntPtr _h;
    readonly List<(IntPtr Hdr, IntPtr Data)> _buffers = new();
    readonly List<short> _samples = new();
    Thread? _pump;
    volatile bool _running;
    double _peak;

    public event Action<double>? Level;
    public bool Recording => _running;

    public static List<string> Devices()
    {
        var list = new List<string>();
        for (var i = 0; i < waveInGetNumDevs(); i++)
        {
            var caps = new WAVEINCAPS();
            list.Add(waveInGetDevCaps(i, ref caps, Marshal.SizeOf<WAVEINCAPS>()) == MMSYSERR_NOERROR ? caps.szPname : $"Microphone {i + 1}");
        }
        return list;
    }

    public void Start(int device)
    {
        if (_running) return;
        lock (_samples) _samples.Clear();
        _peak = 0;
        var fmt = new WAVEFORMATEX
        {
            wFormatTag = 1, nChannels = 1, nSamplesPerSec = WavEncoder.SampleRate, wBitsPerSample = 16,
            nBlockAlign = 2, nAvgBytesPerSec = WavEncoder.SampleRate * 2,
        };
        var dev = device >= 0 && device < waveInGetNumDevs() ? device : WAVE_MAPPER;
        var err = waveInOpen(out _h, dev, ref fmt, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL);
        if (err != MMSYSERR_NOERROR)
        {
            _h = IntPtr.Zero;
            throw new InvalidOperationException(err == 2 ? "No microphone found"
                : $"Could not open the microphone (winmm error {err}). Check Settings > Privacy > Microphone.");
        }

        var hdrSize = Marshal.SizeOf<WAVEHDR>();
        for (var i = 0; i < BufferCount; i++)
        {
            var data = Marshal.AllocHGlobal(BufferBytes);
            var hdr = Marshal.AllocHGlobal(hdrSize);
            Marshal.StructureToPtr(new WAVEHDR { lpData = data, dwBufferLength = BufferBytes }, hdr, false);
            waveInPrepareHeader(_h, hdr, hdrSize);
            waveInAddBuffer(_h, hdr, hdrSize);
            _buffers.Add((hdr, data));
        }
        _running = true;
        waveInStart(_h);
        _pump = new Thread(Pump) { IsBackground = true, Name = "mic", Priority = ThreadPriority.AboveNormal };
        _pump.Start();
    }

    void Pump()
    {
        var hdrSize = Marshal.SizeOf<WAVEHDR>();
        var next = 0;
        var chunk = new short[BufferBytes / 2];
        while (_running)
        {
            var (hdr, data) = _buffers[next];
            var h = Marshal.PtrToStructure<WAVEHDR>(hdr);
            if ((h.dwFlags & WHDR_DONE) == 0)
            {
                Thread.Sleep(5);
                continue;
            }
            var n = (int)h.dwBytesRecorded / 2;
            Marshal.Copy(data, chunk, 0, n);
            lock (_samples) _samples.AddRange(chunk.Take(n));
            _peak = Math.Max(_peak, WavEncoder.Peak(chunk.AsSpan(0, n)));
            Level?.Invoke(WavEncoder.Level(chunk.AsSpan(0, n)));
            h.dwFlags &= ~(uint)WHDR_DONE;
            h.dwBytesRecorded = 0;
            Marshal.StructureToPtr(h, hdr, false);
            if (!_running) break;
            waveInAddBuffer(_h, hdr, hdrSize);
            next = (next + 1) % BufferCount;
        }
    }

    /// <summary>Stops and returns the samples plus the loudest peak (0..1), used to detect silence.</summary>
    public (short[] Samples, double Peak) Stop()
    {
        if (_h == IntPtr.Zero) return (Array.Empty<short>(), 0);
        _running = false;
        _pump?.Join(500);
        var hdrSize = Marshal.SizeOf<WAVEHDR>();
        waveInReset(_h);
        // waveInReset returns queued buffers; partly filled ones hold the last few milliseconds of speech.
        var tails = new List<short>();
        foreach (var (hdr, data) in _buffers)
        {
            var h = Marshal.PtrToStructure<WAVEHDR>(hdr);
            if ((h.dwFlags & WHDR_DONE) != 0 && h.dwBytesRecorded > 0)
            {
                var tail = new short[h.dwBytesRecorded / 2];
                Marshal.Copy(data, tail, 0, tail.Length);
                tails.AddRange(tail);
            }
            waveInUnprepareHeader(_h, hdr, hdrSize);
            Marshal.FreeHGlobal(data);
            Marshal.FreeHGlobal(hdr);
        }
        _buffers.Clear();
        waveInClose(_h);
        _h = IntPtr.Zero;
        lock (_samples)
        {
            _samples.AddRange(tails);
            return (_samples.ToArray(), _peak);
        }
    }

    public void Dispose() => Stop();
}
