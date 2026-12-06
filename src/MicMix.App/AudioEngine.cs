using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NAudio.CoreAudioApi.Interfaces;

namespace MicMix;

public sealed record AudioDevice(string Id, string Name, bool Virtual, string Format)
{
    public override string ToString() => Name;
}
public sealed record DeviceInventory(AudioDevice[] Microphones, AudioDevice[] Outputs, string DefaultMicrophone, string DefaultOutput);
public sealed record EngineStatus(bool OutputRunning, bool MicrophoneRunning, bool PcRunning, string Message, string Detail);

public static class Devices
{
    public static bool IsVirtual(string name) => new[] { "VB-Audio", "CABLE Input", "CABLE Output", "Voicemeeter", "Virtual Cable", "Virtual Audio Cable" }.Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase));
    public static DeviceInventory Read()
    {
        using var enumerator = new MMDeviceEnumerator();
        AudioDevice[] List(DataFlow flow)
        {
            var list = new List<AudioDevice>();
            foreach (var device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                using (device)
                {
                    try
                    {
                        // Reading MixFormat would activate every endpoint (and its APOs) each poll.
                        // The property-store blob detects format changes without opening audio clients.
                        var key = PropertyKeys.PKEY_AudioEngine_DeviceFormat;
                        string format = "format natif";
                        if (device.Properties.Contains(key) && device.Properties[key].Value is byte[] bytes && bytes.Length >= 16)
                            format = $"{BitConverter.ToInt32(bytes, 4)} Hz / {BitConverter.ToInt16(bytes, 2)} ch / {BitConverter.ToInt16(bytes, 14)} bit / {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..16]}";
                        list.Add(new(device.ID, device.FriendlyName, IsVirtual(device.FriendlyName), format));
                    }
                    catch (Exception ex) { Log.Write("Endpoint ignoré : " + ex.Message); }
                }
            }
            return list.ToArray();
        }
        string Default(DataFlow flow, Role role)
        {
            try { using var d = enumerator.GetDefaultAudioEndpoint(flow, role); return d.ID; }
            catch { return ""; }
        }
        return new(List(DataFlow.Capture), List(DataFlow.Render), Default(DataFlow.Capture, Role.Communications), Default(DataFlow.Render, Role.Multimedia));
    }
    public static AudioDevice? Resolve(AudioDevice[] devices, string requested, string fallback, bool physicalOnly)
    {
        if (!string.IsNullOrEmpty(requested)) return devices.FirstOrDefault(x => x.Id == requested && (!physicalOnly || !x.Virtual));
        var eligible = devices.Where(x => !physicalOnly || !x.Virtual).ToArray();
        return eligible.FirstOrDefault(x => x.Id == fallback) ?? eligible.FirstOrDefault();
    }
}

public sealed class AudioEngine : IDisposable
{
    public AudioMixer Mixer { get; } = new();
    private readonly Thread worker;
    private readonly AutoResetEvent wake = new(false);
    private Settings requested;
    private volatile bool stopping;
    private CaptureSession? microphone, pc;
    private ApplicationCapture? applicationCapture;
    private ApplicationCatalog? applicationCatalog;
    private ApplicationSnapshot? applications;
    private readonly object routingSync = new();
    public ApplicationSnapshot? Applications => Volatile.Read(ref applications);
    private WasapiOut? output;
    private MMDevice? outputDevice;
    private string outputKey = "";
    private int outputFailed;
    private string lastError = "";
    public string DiagnosticDetail { get; private set; } = "";
    private EngineStatus status = new(false, false, false, "Initialisation audio…", "");
    public EngineStatus Status => Volatile.Read(ref status);
    private DeviceInventory? inventory;
    private int inventoryDirty = 1;
    private DateTime nextInventoryCheck = DateTime.MinValue;
    public DeviceInventory? Inventory => Volatile.Read(ref inventory);
    public AudioEngine(Settings settings)
    {
        requested = settings.Snapshot();
        Update(settings);
        worker = new Thread(Run) { IsBackground = true, Name = "MicMix device recovery" };
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
    }
    public void Update(Settings settings)
    {
        var snapshot = settings.Snapshot();
        lock (routingSync)
        {
            var previous = requested;
            if (previous.FilterApplications != snapshot.FilterApplications || !previous.ExcludedApplications.SequenceEqual(snapshot.ExcludedApplications, StringComparer.OrdinalIgnoreCase))
                Mixer.SetPc(null); // Mute PC immediately while the new exclusion policy is applied.
            Volatile.Write(ref requested, snapshot);
        }
        Mixer.MicrophoneVolume = settings.MicrophoneVolume;
        Mixer.PcVolume = settings.PcVolume;
        Mixer.PcEnabled = settings.PcEnabled;
        wake.Set();
    }
    public void Retry() => InvalidateInventory();
    private int resetRequested;
    // After sleep, WASAPI clients can survive in an inconsistent state. Rebuild every stream from scratch.
    public void ResetAfterResume() { Interlocked.Exchange(ref resetRequested, 1); InvalidateInventory(); }
    private void InvalidateInventory()
    {
        if (stopping) return;
        Interlocked.Exchange(ref inventoryDirty, 1);
        try { wake.Set(); } catch (ObjectDisposedException) { }
    }
    private void Run()
    {
        MMDeviceEnumerator? notifications = null;
        var listener = new DeviceNotifications(InvalidateInventory);
        bool registered = false;
        try
        {
            try { notifications = new MMDeviceEnumerator(); notifications.RegisterEndpointNotificationCallback(listener); registered = true; }
            catch (Exception ex) { Log.Write("Notifications audio indisponibles : " + ex.Message); }
            while (!stopping)
            {
                try { Reconcile(); }
                catch (Exception ex) { Error(ex); Publish("Audio Windows indisponible — nouvelle tentative automatique."); }
                wake.WaitOne(1800);
            }
        }
        finally
        {
            try { if (registered) notifications?.UnregisterEndpointNotificationCallback(listener); notifications?.Dispose(); }
            catch (Exception ex) { Log.Write(ex.Message); }
            StopOutput(); microphone?.Dispose(); StopPc(); applicationCatalog?.Dispose();
        }
    }
    private void Reconcile()
    {
        if (Interlocked.Exchange(ref resetRequested, 0) != 0)
        {
            Log.Write("Sortie de veille : réinitialisation complète des flux audio.");
            StopOutput(); StopCapture(ref microphone, true); StopPc();
            applicationCatalog?.Dispose(); applicationCatalog = null;
        }
        TrackSync();
        var settings = Volatile.Read(ref requested);
        var devices = Inventory;
        bool inventoryChanged = Interlocked.Exchange(ref inventoryDirty, 0) != 0;
        if (devices == null || inventoryChanged || DateTime.UtcNow >= nextInventoryCheck)
        {
            devices = Devices.Read();
            Volatile.Write(ref inventory, devices);
            nextInventoryCheck = DateTime.UtcNow.AddSeconds(30);
        }
        var micDevice = Devices.Resolve(devices.Microphones, settings.MicrophoneId, devices.DefaultMicrophone, true);
        var systemDevice = Devices.Resolve(devices.Outputs, settings.SystemDeviceId, devices.DefaultOutput, true);
        var destination = string.IsNullOrEmpty(settings.OutputDeviceId)
            ? devices.Outputs.FirstOrDefault(x => x.Name.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase)) ?? devices.Outputs.FirstOrDefault(x => x.Virtual && x.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase))
            : devices.Outputs.FirstOrDefault(x => x.Id == settings.OutputDeviceId);
        if (settings.FilterApplications)
        {
            applicationCatalog ??= new ApplicationCatalog();
            Volatile.Write(ref applications, applicationCatalog.Read(devices.Outputs));
        }
        if (!settings.FilterApplications && destination != null && destination.Id == systemDevice?.Id)
        { StopOutput(); Publish("Boucle audio bloquée : la source PC et la sortie doivent être différentes."); return; }
        if (destination == null)
        {
            StopOutput(); StopCapture(ref microphone, true); StopPc();
            Publish(string.IsNullOrEmpty(settings.OutputDeviceId) ? "Câble virtuel absent — installez VB-CABLE pour commencer." : "Sortie déconnectée — reconnexion automatique en attente.");
            return;
        }
        var newOutputKey = destination.Id + "|" + destination.Format;
        if (outputKey != newOutputKey || Interlocked.Exchange(ref outputFailed, 0) != 0 || output?.PlaybackState != PlaybackState.Playing)
        {
            StopOutput();
            // Purge buffers after a render interruption.
            StopCapture(ref microphone, true); StopPc();
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                outputDevice = enumerator.GetDevice(destination.Id);
                output = new WasapiOut(outputDevice, AudioClientShareMode.Shared, true, 30);
                output.PlaybackStopped += (_, e) => { if (e.Exception != null) Error(e.Exception); Interlocked.Exchange(ref outputFailed, 1); };
                output.Init(new SampleToWaveProvider(Mixer));
                output.Play(); outputKey = newOutputKey;
            }
            catch (Exception ex) { Error(ex); StopOutput(); Publish("Sortie WASAPI indisponible — nouvelle tentative automatique."); return; }
        }
        EnsureCapture(ref microphone, micDevice, true);
        if (settings.FilterApplications)
        {
            if (pc != null) StopCapture(ref pc, false);
            if (!ProcessLoopbackCapture.IsSupported)
            {
                StopPc(); Publish("Microphone actif · exclusion par application non prise en charge par ce Windows."); return;
            }
            applicationCapture ??= new ApplicationCapture();
            applicationCapture.Reconcile(Applications!, settings.ExcludedApplications);
            lock (routingSync)
                if (ReferenceEquals(settings, Volatile.Read(ref requested))) Mixer.SetPc(applicationCapture);
        }
        else
        {
            if (applicationCapture != null) StopPc();
            applicationCatalog?.Dispose(); applicationCatalog = null;
            EnsureCapture(ref pc, systemDevice, false);
            lock (routingSync)
                if (ReferenceEquals(settings, Volatile.Read(ref requested))) Mixer.SetPc(pc?.Buffer);
        }
        if (microphone == null) Publish("Microphone indisponible — vérifiez la connexion et l’accès Windows.");
        else if (settings.FilterApplications)
        {
            var apps = applicationCapture!;
            if (apps.Failing > 0) { lastError = apps.Detail; Publish($"Microphone actif · {apps.Count} flux capturé(s), {apps.Failing} application(s) en échec — nouvel essai automatique."); }
            else if (!apps.Healthy) { lastError = ""; Publish("Microphone actif · initialisation des applications, exclusions conservées."); }
            else { lastError = ""; Publish($"Microphone actif · {apps.Count} flux d’application capturé(s)"); }
        }
        else if (pc == null) Publish("Microphone actif · source PC indisponible, reconnexion en cours.");
        else { lastError = ""; Publish("Microphone actif · mixage prêt"); }
    }
    /// <summary>Microphone clock tracking, for the settings window. Null when no microphone is open.</summary>
    public (double LatencyMs, double TargetMs, double CorrectionPpm, long Glitches)? MicrophoneSync
    {
        get
        {
            var buffer = Volatile.Read(ref microphone)?.Buffer;
            return buffer == null ? null : (buffer.LatencyMs, buffer.TargetLatencyMs, buffer.CorrectionPpm, buffer.DroppedBlocks + buffer.Underruns);
        }
    }
    private CaptureBuffer? trackedBuffer;
    private long loggedGlitches;
    private DateTime nextGlitchLog;
    private void TrackSync()
    {
        var buffer = microphone?.Buffer;
        if (!ReferenceEquals(buffer, trackedBuffer)) { trackedBuffer = buffer; loggedGlitches = 0; }
        if (buffer == null) return;
        long glitches = buffer.DroppedBlocks + buffer.Underruns;
        if (glitches <= loggedGlitches || DateTime.UtcNow < nextGlitchLog) return;
        Log.Write($"Micro : {glitches - loggedGlitches} resynchronisation(s) · coupures {buffer.Underruns}, surcharges {buffer.DroppedBlocks} · tampon {buffer.LatencyMs:0} ms (cible {buffer.TargetLatencyMs:0}) · compensation {buffer.CorrectionPpm:+0;-0;0} ppm");
        loggedGlitches = glitches; nextGlitchLog = DateTime.UtcNow.AddMinutes(1);
    }
    private void EnsureCapture(ref CaptureSession? session, AudioDevice? device, bool isMic)
    {
        string key = device == null ? "" : device.Id + "|" + device.Format;
        if (session != null && session.Key == key && !session.Failed) return;
        StopCapture(ref session, isMic);
        if (device == null) return;
        try
        {
            session = new CaptureSession(device.Id, key, !isMic, Error);
            if (isMic) Mixer.SetMicrophone(session.Buffer);
        }
        catch (Exception ex) { Error(ex); StopCapture(ref session, isMic); }
    }
    private void StopCapture(ref CaptureSession? session, bool isMic)
    {
        if (isMic) Mixer.SetMicrophone(null); else Mixer.SetPc(null);
        session?.Dispose(); session = null;
    }
    private void StopPc()
    {
        StopCapture(ref pc, false);
        applicationCapture?.Dispose(); applicationCapture = null;
    }
    private void StopOutput()
    {
        if (output != null) { try { output.Dispose(); } catch (Exception ex) { Error(ex); } output = null; }
        outputDevice?.Dispose(); outputDevice = null; outputKey = "";
        Interlocked.Exchange(ref outputFailed, 0);
    }
    private void Error(Exception ex)
    {
        DiagnosticDetail = ex.ToString();
        string message = $"{ex.GetType().Name} (0x{ex.HResult:X8}) : {ex.Message}";
        if (lastError != message) Log.Write(DiagnosticDetail);
        lastError = message;
    }
    private void Publish(string message) => Volatile.Write(ref status, new(output?.PlaybackState == PlaybackState.Playing, microphone is { Failed: false }, applicationCapture?.Operational ?? (pc is { Failed: false }), message, lastError));
    public void Dispose()
    {
        stopping = true; wake.Set();
        if (worker.Join(4000)) wake.Dispose();
    }

    private sealed class CaptureSession : IDisposable
    {
        private readonly MMDevice device;
        private readonly WasapiCapture capture;
        private volatile bool disposed;
        public bool Failed { get; private set; }
        public string Key { get; }
        public CaptureBuffer Buffer { get; }
        public CaptureSession(string id, string key, bool loopback, Action<Exception> error)
        {
            Key = key;
            using var enumerator = new MMDeviceEnumerator();
            device = enumerator.GetDevice(id);
            capture = new NativeCapture(device, loopback);
            try
            {
                // Preserve the driver's native mix format. Conversion is done by our managed pipeline.
                Buffer = new(capture.WaveFormat);
                capture.DataAvailable += (_, e) =>
                {
                    if (disposed) return;
                    try { Buffer.Add(e.Buffer, e.BytesRecorded); }
                    catch (Exception ex) { Failed = true; error(ex); }
                };
                capture.RecordingStopped += (_, e) => { if (!disposed) { Failed = true; if (e.Exception != null) error(e.Exception); } };
                capture.StartRecording();
            }
            catch { capture.Dispose(); device.Dispose(); throw; }
        }
        public void Dispose()
        {
            disposed = true;
            try { capture.Dispose(); } catch (Exception ex) { Log.Write(ex.Message); }
            device.Dispose(); Buffer.Clear();
        }
    }

    private sealed class NativeCapture(MMDevice device, bool loopback) : WasapiCapture(device, !loopback, 20)
    {
        protected override AudioClientStreamFlags GetAudioClientStreamFlags() => loopback ? AudioClientStreamFlags.Loopback : AudioClientStreamFlags.None;
    }

    private sealed class DeviceNotifications(Action changed) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string id, DeviceState state) => changed();
        public void OnDeviceAdded(string id) => changed();
        public void OnDeviceRemoved(string id) => changed();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id) => changed();
        public void OnPropertyValueChanged(string id, PropertyKey key)
        {
            if (key.Equals(PropertyKeys.PKEY_AudioEngine_DeviceFormat) || key.Equals(PropertyKeys.PKEY_Device_FriendlyName)) changed();
        }
    }
}

internal static class Log
{
    private static readonly object Sync = new();
    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicMix");
    public static void Write(string message)
    {
        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, "micmix.log");
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".old", true);
                File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
            }
            catch { /* Logging must never break capture or shutdown. */ }
        }
    }
}
