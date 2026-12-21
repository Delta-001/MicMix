using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace MicMix;

// Official Windows process-loopback API (Windows build 20348+). No injection,
// no device volume changes, no subtraction of unsynchronised audio streams.
public sealed class ProcessLoopbackCapture : IDisposable
{
    private readonly Thread thread;
    private readonly ManualResetEvent stop = new(false);
    private volatile bool ready, failed;
    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);
    public CaptureBuffer Buffer { get; } = new(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
    public bool Ready => ready;
    public bool Failed => failed;
    public string Error { get; private set; } = "";
    public ProcessLoopbackCapture(int processId)
    {
        if (!IsSupported) throw new PlatformNotSupportedException("L’exclusion audio nécessite Windows 11 ou Windows build 20348 minimum.");
        thread = new Thread(() => Run(processId)) { IsBackground = true, Name = $"MicMix app audio {processId}" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }
    private void Run(int pid)
    {
        AudioClient? client = null;
        bool started = false;
        using var samplesReady = new AutoResetEvent(false);
        try
        {
            AudioThread.Boost("Audio");
            client = Activate(pid);
            if (stop.WaitOne(0)) return;
            var format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm, 0, 0, format, Guid.Empty);
            client.SetEventHandle(samplesReady.SafeWaitHandle.DangerousGetHandle());
            var capture = client.AudioCaptureClient;
            byte[] bytes = new byte[Math.Max(1, client.BufferSize) * format.BlockAlign];
            WaitHandle[] handles = [stop, samplesReady];
            client.Start(); started = true; ready = true;
            while (WaitHandle.WaitAny(handles, 1000) != 0)
            {
                // Bounded drain: this thread must never spin, even when the engine reports a packet it cannot deliver.
                for (int packet = 0; packet < 64 && !stop.WaitOne(0) && capture.GetNextPacketSize() > 0; packet++)
                {
                    var data = capture.GetBuffer(out int frames, out var flags);
                    // AUDCLNT_S_BUFFER_EMPTY (observed after resume from sleep): no buffer acquired. Wait for the next event.
                    if (frames == 0) { if (data != IntPtr.Zero) capture.ReleaseBuffer(0); break; }
                    try
                    {
                        int count = checked(frames * format.BlockAlign);
                        if (bytes.Length < count) bytes = new byte[count];
                        if ((flags & AudioClientBufferFlags.Silent) != 0 || data == IntPtr.Zero) Array.Clear(bytes, 0, count);
                        else Marshal.Copy(data, bytes, 0, count);
                        Buffer.Add(bytes, count);
                    }
                    finally { capture.ReleaseBuffer(frames); }
                }
            }
        }
        catch (Exception ex) { Error = $"{ex.Message} (0x{ex.HResult:X8})"; failed = true; Log.Write($"Process loopback {pid}: {ex}"); }
        finally
        {
            ready = false;
            try { if (started) client?.Stop(); } catch (Exception ex) { Log.Write(ex.Message); }
            client?.Dispose();
            AudioThread.Restore();
        }
    }
    public void RequestStop() => stop.Set();
    public void Dispose()
    {
        stop.Set();
        if (thread.Join(3500)) stop.Dispose();
        Buffer.Clear();
    }

    private static AudioClient Activate(int pid)
    {
        var completion = new ProcessActivationCompletion(pid);
        IProcessActivationOperation? operation = null;
        bool submitted = false;
        try
        {
            var iid = typeof(IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, completion.Parameters, completion, out operation));
            submitted = true;
            if (!completion.Result.Task.Wait(TimeSpan.FromSeconds(3))) throw new TimeoutException("Windows ne répond pas à la capture par application.");
            return new AudioClient(completion.Result.Task.GetAwaiter().GetResult());
        }
        catch { completion.Abandon(!submitted); throw; }
        finally { if (operation != null) Marshal.ReleaseComObject(operation); }
    }
    [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string device, ref Guid iid, IntPtr activationParams, IProcessActivationCompletion completion, out IProcessActivationOperation operation);
}

[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IProcessActivationOperation
{
    [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object audioInterface);
}
[ComVisible(true), Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IProcessActivationCompletion
{
    [PreserveSig] int ActivateCompleted(IProcessActivationOperation operation);
}
[ComVisible(true), Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IProcessAgileObject { }

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class ProcessActivationCompletion : IProcessActivationCompletion, IProcessAgileObject
{
    [StructLayout(LayoutKind.Sequential)] private struct Activation { public int Type, Pid, Mode; }
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] private struct Variant { public ushort Type, Reserved1, Reserved2, Reserved3; public Blob Blob; }
    private readonly object sync = new();
    private IntPtr data, parameters;
    private bool abandoned;
    public IntPtr Parameters => parameters;
    public TaskCompletionSource<IAudioClient> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ProcessActivationCompletion(int pid)
    {
        data = Marshal.AllocCoTaskMem(Marshal.SizeOf<Activation>());
        Marshal.StructureToPtr(new Activation { Type = 1, Pid = pid, Mode = 0 }, data, false);
        parameters = Marshal.AllocCoTaskMem(Marshal.SizeOf<Variant>());
        Marshal.StructureToPtr(new Variant { Type = 65, Blob = new Blob { Size = Marshal.SizeOf<Activation>(), Data = data } }, parameters, false);
    }
    public int ActivateCompleted(IProcessActivationOperation operation)
    {
        lock (sync)
        {
            object? result = null;
            try
            {
                Marshal.ThrowExceptionForHR(operation.GetActivateResult(out int hr, out result));
                Marshal.ThrowExceptionForHR(hr);
                if (abandoned) { if (result != null) Marshal.ReleaseComObject(result); }
                else Result.TrySetResult((IAudioClient)result);
            }
            catch (Exception ex) { if (result != null) Marshal.ReleaseComObject(result); Result.TrySetException(ex); }
            finally { FreeParameters(); }
        }
        return 0;
    }
    public void Abandon(bool notSubmitted)
    {
        lock (sync)
        {
            abandoned = true;
            if (Result.Task.IsCompletedSuccessfully) Marshal.ReleaseComObject(Result.Task.Result);
            if (notSubmitted) FreeParameters();
            // Parameters remain alive until the asynchronous callback; the API may still use them.
        }
    }
    private void FreeParameters()
    { if (parameters != IntPtr.Zero) Marshal.FreeCoTaskMem(parameters); if (data != IntPtr.Zero) Marshal.FreeCoTaskMem(data); parameters = data = IntPtr.Zero; }
}
