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
    public Settings Snapshot() => this with { ExcludedApplications = (string[])ExcludedApplications.Clone() };
    public void Normalize()
    {
        MicrophoneVolume = float.IsFinite(MicrophoneVolume) ? Math.Clamp(MicrophoneVolume, 0, 2) : 1;
        PcVolume = float.IsFinite(PcVolume) ? Math.Clamp(PcVolume, 0, 2) : .35f;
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
            try
            {
                var settings = File.Exists(Path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path)) ?? new() : new();
                settings.Normalize(); LastError = null; return settings;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            { LastError = "Paramètres illisibles : " + ex.Message; return new(); }
        }
    }
    public bool Save(Settings settings)
    {
        lock (sync)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
                File.WriteAllText(Path + ".tmp", JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(Path + ".tmp", Path, true); LastError = null; return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { LastError = "Sauvegarde impossible : " + ex.Message; return false; }
        }
    }
}
