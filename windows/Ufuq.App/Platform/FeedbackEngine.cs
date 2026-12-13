using System.Runtime.InteropServices;

namespace Ufuq.App.Platform;

internal enum FeedbackKind
{
    SoftClick,
    Toggle,
    Chime,
}

/// <summary>
/// Lightweight synthesized tactile UI micro-sounds for Windows (zero external audio files).
/// Buffers are allocated in unmanaged memory so PlaySound(SND_MEMORY | SND_ASYNC) is 100% GC-safe.
/// </summary>
internal static class FeedbackEngine
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

    private static readonly IntPtr SoftClickPtr = AllocPinned(SynthesizeTone(860, 0.018, 0.12));
    private static readonly IntPtr TogglePtr = AllocPinned(SynthesizeDualTone(640, 880, 0.032, 0.13));
    private static readonly IntPtr ChimePtr = AllocPinned(SynthesizeDualTone(784, 1046.5, 0.11, 0.16));

    public static void Play(FeedbackKind kind, bool enabled)
    {
        if (!enabled) return;
        try
        {
            var ptr = kind switch
            {
                FeedbackKind.Toggle => TogglePtr,
                FeedbackKind.Chime => ChimePtr,
                _ => SoftClickPtr,
            };
            if (ptr != IntPtr.Zero)
            {
                PlaySound(ptr, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
            }
        }
        catch { }
    }

    private static IntPtr AllocPinned(byte[] wav)
    {
        try
        {
            var ptr = Marshal.AllocHGlobal(wav.Length);
            Marshal.Copy(wav, 0, ptr, wav.Length);
            return ptr;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private static byte[] SynthesizeTone(double freqHz, double durationSec, double amplitude)
    {
        const int sampleRate = 22050;
        var count = Math.Max(64, (int)(sampleRate * durationSec));
        var samples = new short[count];
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)sampleRate;
            var env = Math.Sin(Math.PI * i / count);
            var val = Math.Sin(2.0 * Math.PI * freqHz * t) * env * amplitude;
            samples[i] = (short)Math.Clamp(val * short.MaxValue, short.MinValue, short.MaxValue);
        }
        return EncodeWav(samples, sampleRate);
    }

    private static byte[] SynthesizeDualTone(double freq1Hz, double freq2Hz, double durationSec, double amplitude)
    {
        const int sampleRate = 22050;
        var count = Math.Max(128, (int)(sampleRate * durationSec));
        var samples = new short[count];
        var half = count / 2;
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)sampleRate;
            var freq = i < half ? freq1Hz : freq2Hz;
            var localI = i < half ? i : i - half;
            var localLen = Math.Max(1, i < half ? half : count - half);
            var env = Math.Sin(Math.PI * localI / localLen);
            var val = Math.Sin(2.0 * Math.PI * freq * t) * env * amplitude;
            samples[i] = (short)Math.Clamp(val * short.MaxValue, short.MinValue, short.MaxValue);
        }
        return EncodeWav(samples, sampleRate);
    }

    private static byte[] EncodeWav(short[] samples, int sampleRate)
    {
        var dataBytes = samples.Length * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms);
        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(dataBytes);
        foreach (var s in samples) bw.Write(s);
        return ms.ToArray();
    }
}
