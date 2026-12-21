using System.Text.Json;

namespace MicMix.Core;

public sealed record Settings
{
    public string MicrophoneId { get; set; } = "";
    public string SystemDeviceId { get; set; } = "";
    public string OutputDeviceId { get; set; } = "";
    public float MicrophoneVolume { get; set; } = 1f;
    public float PcVolume { get; set; } = .35f;
    public bool PcEnabled { get; set; }
    public string Hotkey { get; set; } = "F8";
    public int? OverlayX { get; set; }
    public int? OverlayY { get; set; }
    public string OverlayMode { get; set; } = "Always";
    public string ApplicationFilter { get; set; } = "Discord, RobloxPlayerBeta";
    public bool StartWithWindows { get; set; }
    public bool FilterApplications { get; set; } = true;
    public string[] ExcludedApplications { get; set; } = ["discord", "discordcanary", "discordptb"];
    public bool DuckWhileSpeaking { get; set; } = true;
    public float DuckingLevel { get; set; } = .3f;
    public Settings Snapshot() => this with { ExcludedApplications = (string[])ExcludedApplications.Clone() };
    public void Normalize()
    {
        MicrophoneVolume = float.IsFinite(MicrophoneVolume) ? Math.Clamp(MicrophoneVolume, 0, 2) : 1;
        PcVolume = float.IsFinite(PcVolume) ? Math.Clamp(PcVolume, 0, 2) : .35f;
        DuckingLevel = float.IsFinite(DuckingLevel) ? Math.Clamp(DuckingLevel, 0, 1) : .3f;
        MicrophoneId ??= ""; SystemDeviceId ??= ""; OutputDeviceId ??= "";
        Hotkey = string.IsNullOrWhiteSpace(Hotkey) ? "F8" : Hotkey;
        ApplicationFilter ??= "";
        ExcludedApplications = ApplicationRules.NormalizeNames(ExcludedApplications);
        if (OverlayMode is not ("Always" or "Hidden" or "Applications")) OverlayMode = "Always";
    }
}

public sealed class SettingsStore(string path)
{
    public string Path { get; } = path;
    public string? LastError { get; private set; }
    private readonly object sync = new();
    public Settings Load()
    {
        lock (sync)
        {
            LastError = null;
            // No file means a first run or a deliberate reset: defaults, never the backup.
            try { return File.Exists(Path) ? ReadFile(Path) : new(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                LastError = "Paramètres illisibles : " + ex.Message;
                // Set the damaged file aside: the next save must neither erase it nor turn it into the backup.
                if (ex is JsonException) try { File.Move(Path, Path + ".corrupt", true); } catch (Exception move) when (move is IOException or UnauthorizedAccessException) { }
            }
            try
            {
                if (!File.Exists(BackupPath)) return new();
                var restored = ReadFile(BackupPath);
                if (!File.Exists(Path)) File.Copy(BackupPath, Path);
                LastError += " — dernière sauvegarde restaurée.";
                return restored;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            { LastError += " — sauvegarde illisible : " + ex.Message; return new(); }
        }
    }
    private string BackupPath => Path + ".bak";
    private static Settings ReadFile(string file)
    {
        var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)) ?? throw new JsonException("fichier vide");
        settings.Normalize(); return settings;
    }
    public bool Save(Settings settings)
    {
        lock (sync)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
                using (var file = File.Create(Path + ".tmp"))
                {
                    JsonSerializer.Serialize(file, settings, new JsonSerializerOptions { WriteIndented = true });
                    file.Flush(true); // On disk before the swap: a power cut must not leave an empty file.
                }
                if (File.Exists(Path)) File.Replace(Path + ".tmp", Path, BackupPath, true); else File.Move(Path + ".tmp", Path);
                LastError = null; return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { LastError = "Sauvegarde impossible : " + ex.Message; return false; }
        }
    }
}
