using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MicMix;

public sealed record RunningAudioApplication(string Name, bool HasAudio, int ProcessCount);
public sealed record ApplicationSnapshot(Dictionary<int, ProcessNode> Processes, int[] AudioPids, RunningAudioApplication[] Applications);

public sealed class ApplicationCatalog : IDisposable
{
    private sealed class Endpoint(MMDevice device)
    {
        public MMDevice Device { get; } = device;
        public int Dirty = 1;
    }
    private readonly Dictionary<string, Endpoint> endpoints = [];
    public ApplicationSnapshot Read(AudioDevice[] outputs)
    {
        var active = outputs.Select(x => x.Id).ToHashSet();
        foreach (string id in endpoints.Keys.Where(id => !active.Contains(id)).ToArray()) Remove(id);
        var pids = new HashSet<int>();
        using var enumerator = new MMDeviceEnumerator();
        foreach (var output in outputs)
        {
            try
            {
                if (!endpoints.TryGetValue(output.Id, out var entry))
                {
                    entry = new Endpoint(enumerator.GetDevice(output.Id));
                    endpoints.Add(output.Id, entry);
                    entry.Device.AudioSessionManager.OnSessionCreated += (_, _) => Interlocked.Exchange(ref entry.Dirty, 1);
                }
                var manager = entry.Device.AudioSessionManager;
                if (Interlocked.Exchange(ref entry.Dirty, 0) != 0) manager.RefreshSessions();
                var sessions = manager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    using var session = sessions[i];
                    if (!session.IsSystemSoundsSession && session.GetProcessID > 0) pids.Add((int)session.GetProcessID);
                }
            }
            catch { Remove(output.Id); } // Device disappeared during enumeration; try next cycle.
        }
        var processes = ProcessTree.Read();
        pids.RemoveWhere(pid => !processes.ContainsKey(pid));
        var apps = processes.Values.Where(x => x.Id != Environment.ProcessId && x.Id > 4)
            .GroupBy(x => ApplicationRules.NormalizeName(x.Name)).Where(x => x.Key.Length > 0)
            .Select(group => new RunningAudioApplication(group.Key, group.Any(p => pids.Contains(p.Id)), group.Count()))
            .OrderByDescending(x => x.HasAudio).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(processes, pids.ToArray(), apps);
    }
    private void Remove(string id)
    {
        if (!endpoints.Remove(id, out var entry)) return;
        try { entry.Device.AudioSessionManager.Dispose(); } catch { }
        entry.Device.Dispose();
    }
    public void Dispose() { foreach (string id in endpoints.Keys.ToArray()) Remove(id); }
}

public static class ProcessTree
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public uint Size, Usage, Pid;
        public UIntPtr Heap;
        public uint Module, Threads, ParentPid;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Process32FirstW(IntPtr snapshot, ref Entry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Process32NextW(IntPtr snapshot, ref Entry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    public static Dictionary<int, ProcessNode> Read()
    {
        var handle = CreateToolhelp32Snapshot(2, 0);
        if (handle == new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>(), Name = "" };
            var nodes = new Dictionary<int, ProcessNode>();
            if (!Process32FirstW(handle, ref entry)) throw new Win32Exception(Marshal.GetLastWin32Error());
            do { nodes[(int)entry.Pid] = new((int)entry.Pid, (int)entry.ParentPid, entry.Name); } while (Process32NextW(handle, ref entry));
            return nodes;
        }
        finally { CloseHandle(handle); }
    }
}

public sealed class ApplicationCapture(int? ownerPid = null) : ISampleProvider, IDisposable
{
    private sealed record Entry(long Started, ProcessLoopbackCapture Capture);
    private readonly Dictionary<int, Entry> captures = [];
    private ISampleProvider[] sources = [];
    private float[] scratch = [];
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    public int Count => captures.Count;
    public bool Healthy => retry.Count == 0 && captures.Values.All(x => x.Capture.Ready && !x.Capture.Failed);
    /// <summary>Applications whose capture failed and is waiting for an automatic retry.</summary>
    public int Failing => retry.Count;
    /// <summary>One failing application must not mark the whole PC branch as down.</summary>
    public bool Operational => captures.Count == 0 ? retry.Count == 0 : captures.Values.Any(x => x.Capture.Ready && !x.Capture.Failed);
    public string Detail => string.Join(" · ", captures.Where(x => x.Value.Capture.Failed).Select(x => $"PID {x.Key} : {x.Value.Capture.Error}")
        .Concat(retry.Where(x => !captures.ContainsKey(x.Key)).Select(x => $"PID {x.Key} : {x.Value.Reason}")));
    private readonly Dictionary<int, (DateTime After, int Failures, string Reason)> retry = [];
    public void Reconcile(ApplicationSnapshot snapshot, string[] excludedNames)
    {
        var now = DateTime.UtcNow;
        var roots = ApplicationRules.SelectRoots(snapshot.AudioPids, snapshot.Processes, excludedNames, ownerPid ?? Environment.ProcessId).ToHashSet();
        foreach (int pid in captures.Keys.Where(pid => !roots.Contains(pid)).ToArray()) Remove(pid);
        foreach (int pid in roots)
        {
            // Back-off is checked BEFORE touching the process, so a failing PID costs nothing between attempts.
            if (retry.TryGetValue(pid, out var pending) && now < pending.After) continue;
            try
            {
                if (!snapshot.Processes.TryGetValue(pid, out var node)) continue;
                using var process = Process.GetProcessById(pid);
                if (ApplicationRules.NormalizeName(process.ProcessName) != ApplicationRules.NormalizeName(node.Name)) continue;
                long started = StartTicks(process);
                if (captures.TryGetValue(pid, out var current))
                {
                    if (current.Started == started && !current.Capture.Failed) { if (current.Capture.Ready) retry.Remove(pid); continue; }
                    bool failed = current.Capture.Failed;
                    string error = current.Capture.Error;
                    Remove(pid);
                    if (failed) { Backoff(pid, now, error); continue; }
                }
                captures[pid] = new(started, new ProcessLoopbackCapture(pid));
            }
            catch (ArgumentException) { } // Exited between the snapshot and the query.
            catch (Exception ex) { Backoff(pid, now, ex.Message); }
        }
        foreach (int stale in retry.Keys.Where(pid => !roots.Contains(pid)).ToArray()) retry.Remove(stale);
        Volatile.Write(ref sources, captures.Values.Select(x => (ISampleProvider)x.Capture.Buffer).ToArray());
    }
    // Protected / anti-cheat processes deny the start-time query. PID + executable name still identify them.
    private static long StartTicks(Process process)
    {
        try { return process.StartTime.ToUniversalTime().Ticks; }
        catch (Win32Exception) { return 0; }
    }
    private void Backoff(int pid, DateTime now, string reason)
    {
        int failures = retry.TryGetValue(pid, out var previous) ? previous.Failures + 1 : 1;
        retry[pid] = (now.AddSeconds(Math.Min(60, 5 << Math.Min(failures - 1, 4))), failures, reason);
        if (failures == 1 || failures % 20 == 0) Log.Write($"Application {pid} : {reason} (échec n°{failures}, prochaine tentative différée)");
    }
    public int Read(float[] buffer, int offset, int count)
    {
        Array.Clear(buffer, offset, count);
        if (scratch.Length < count) scratch = new float[count];
        foreach (var source in Volatile.Read(ref sources))
        {
            int read = source.Read(scratch, 0, count);
            for (int i = 0; i < read; i++) buffer[offset + i] += scratch[i];
        }
        return count;
    }
    private void Remove(int pid)
    {
        if (!captures.Remove(pid, out var entry)) return;
        Volatile.Write(ref sources, captures.Values.Select(x => (ISampleProvider)x.Capture.Buffer).ToArray());
        entry.Capture.Dispose();
    }
    public void Dispose()
    {
        Volatile.Write(ref sources, []);
        foreach (var entry in captures.Values) entry.Capture.RequestStop();
        foreach (var entry in captures.Values) entry.Capture.Dispose();
        captures.Clear();
    }
}
