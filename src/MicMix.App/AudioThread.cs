using System.Runtime.InteropServices;
using NAudio.Wave;

namespace MicMix;

// NAudio runs its render and capture threads at normal priority: a busy game can delay them past the
// audio cushion, which is heard as a gap. MMCSS is the Windows service meant for such threads.
public static class AudioThread
{
    [ThreadStatic] private static IntPtr handle;
    [ThreadStatic] private static bool attempted;
    /// <summary>Raises the CURRENT thread once. A refusal is harmless: the thread keeps its normal priority.</summary>
    public static bool Boost(string task)
    {
        if (attempted) return handle != IntPtr.Zero;
        attempted = true;
        uint index = 0;
        try { handle = AvSetMmThreadCharacteristicsW(task, ref index); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { handle = IntPtr.Zero; }
        if (handle == IntPtr.Zero) Log.Write($"Priorité audio Windows refusée ({task}, erreur {Marshal.GetLastWin32Error()}).");
        return handle != IntPtr.Zero;
    }
    /// <summary>Must run on the boosted thread, before it ends.</summary>
    public static void Restore()
    {
        if (handle != IntPtr.Zero) AvRevertMmThreadCharacteristics(handle);
        handle = IntPtr.Zero; attempted = false;
    }
    [DllImport("avrt.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr AvSetMmThreadCharacteristicsW(string task, ref uint index);
    [DllImport("avrt.dll")] private static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
}

/// <summary>Raises the render thread on its first read; NAudio does not expose that thread.</summary>
internal sealed class BoostedProvider(ISampleProvider source) : ISampleProvider
{
    public WaveFormat WaveFormat => source.WaveFormat;
    public int Read(float[] buffer, int offset, int count) { AudioThread.Boost("Pro Audio"); return source.Read(buffer, offset, count); }
}
