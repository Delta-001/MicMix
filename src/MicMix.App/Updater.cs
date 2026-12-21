using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace MicMix;

public sealed record UpdateInfo(Version Version, Uri Download, long Size, string Sha256);

/// <summary>Reading a GitHub release, downloading it and swapping the executable. No user interface here.</summary>
public static class UpdatePackage
{
    public const string LatestRelease = "https://api.github.com/repos/Delta-001/MicMix/releases/latest";
    private const string DownloadPrefix = "https://github.com/Delta-001/MicMix/releases/download/";
    private const string AssetName = "MicMix.exe";
    private const long MaxSize = 500_000_000;
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The release to install, or null when <paramref name="current"/> is already up to date.</summary>
    public static UpdateInfo? Parse(string json, Version current)
    {
        using var document = JsonDocument.Parse(json);
        var release = document.RootElement;
        if (!Version.TryParse(release.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version)) throw new InvalidDataException("numéro de version illisible.");
        if (Normalize(version) <= Normalize(current)) return null;
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != AssetName) continue;
            string url = asset.GetProperty("browser_download_url").GetString() ?? "";
            string digest = asset.TryGetProperty("digest", out var value) ? value.GetString() ?? "" : "";
            long size = asset.GetProperty("size").GetInt64();
            // Never run a file that cannot be checked or that comes from anywhere else.
            if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) throw new InvalidDataException("adresse de téléchargement inattendue.");
            if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71) throw new InvalidDataException("empreinte du fichier absente.");
            if (size is <= 0 or > MaxSize) throw new InvalidDataException("taille de fichier inattendue.");
            return new(Normalize(version), new Uri(url), size, digest[7..]);
        }
        throw new InvalidDataException("MicMix.exe est absent de la release.");
    }
    public static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));

    /// <summary>Downloads to <paramref name="target"/>. The file only remains there when size and SHA-256 both match.</summary>
    public static async Task DownloadAsync(HttpClient client, UpdateInfo update, string target, Action<double> progress)
    {
        try
        {
            using var response = await client.GetAsync(update.Download, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            using (var source = await response.Content.ReadAsStreamAsync())
            using (var file = File.Create(target))
            {
                var buffer = new byte[128 * 1024];
                while (true)
                {
                    using var stall = new CancellationTokenSource(StallTimeout);
                    int read = await source.ReadAsync(buffer, stall.Token);
                    if (read == 0) break;
                    total += read;
                    if (total > update.Size) break;
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read));
                    progress((double)total / update.Size);
                }
                file.Flush(true);
            }
            if (total != update.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("le fichier reçu ne correspond pas à celui de GitHub.");
        }
        catch { TryDelete(target); throw; }
    }
    /// <summary>Windows allows renaming a running executable, not overwriting it. The previous one is kept as .old.</summary>
    public static void Swap(string executable, string downloaded)
    {
        string old = executable + ".old";
        File.Delete(old);
        File.Move(executable, old);
        try { File.Move(downloaded, executable); }
        catch { File.Move(old, executable); throw; }
    }
    public static void Restore(string executable) => File.Move(executable + ".old", executable, true);
    public static void CleanUp(string executable) { TryDelete(executable + ".old"); TryDelete(executable + ".new"); }
    private static void TryDelete(string path) { try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
}

/// <summary>State behind the update button. Lives with the application, so closing the settings does not cancel anything.</summary>
public sealed class Updater(App app)
{
    public const string RestartArgument = "--after-update";
    public static Version Current { get; } = UpdatePackage.Normalize(typeof(App).Assembly.GetName().Version!);
    private static readonly HttpClient Client = CreateClient();
    private UpdateInfo? available;
    public bool Busy { get; private set; }
    public bool Ready => available != null && !Busy;
    public string Label { get; private set; } = "Mettre à jour";
    /// <summary>Empty until the button has been used.</summary>
    public string Message { get; private set; } = "";

    /// <summary>First click looks for a version, second click installs it: restarting cuts the voice for a moment.</summary>
    public async Task ClickAsync()
    {
        if (Busy) return;
        Busy = true;
        try { if (available == null) await CheckAsync(); else await InstallAsync(available); }
        catch (Exception ex)
        {
            Log.Write("Mise à jour : " + ex);
            available = null;
            Message = ex switch
            {
                HttpRequestException { StatusCode: null } or TaskCanceledException or OperationCanceledException => "GitHub est injoignable. Vérifiez votre connexion, puis réessayez.",
                UnauthorizedAccessException => "Dossier protégé en écriture. Déplacez MicMix.exe dans un dossier personnel, puis réessayez.",
                _ => "Mise à jour impossible : " + ex.Message
            };
        }
        finally { Busy = false; Label = available == null ? "Mettre à jour" : $"Installer la {available.Version}"; }
    }
    private async Task CheckAsync()
    {
        Label = "Recherche…"; Message = "Recherche d’une nouvelle version…";
        available = UpdatePackage.Parse(await Client.GetStringAsync(UpdatePackage.LatestRelease), Current);
        Message = available == null ? $"MicMix {Current} est à jour." : $"Version {available.Version} disponible. L’installation coupe le micro quelques secondes.";
    }
    private async Task InstallAsync(UpdateInfo update)
    {
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("emplacement de MicMix inconnu.");
        Label = "Installation…";
        await UpdatePackage.DownloadAsync(Client, update, executable + ".new", x => Message = $"Téléchargement de la {update.Version} : {x:P0}");
        Message = "Redémarrage de MicMix…";
        UpdatePackage.Swap(executable, executable + ".new");
        try { using var next = Process.Start(new ProcessStartInfo(executable, $"{RestartArgument} {Environment.ProcessId}") { UseShellExecute = false }) ?? throw new InvalidOperationException("la nouvelle version ne démarre pas."); }
        catch { UpdatePackage.Restore(executable); throw; }
        Log.Write($"Mise à jour {Current} → {update.Version}, redémarrage.");
        app.Quit();
    }
    /// <summary>Called by the new version: waits until the previous one has released the audio, the hotkey and its file.</summary>
    public static void WaitForPrevious(string[] args)
    {
        int index = Array.IndexOf(args, RestartArgument);
        if (index < 0 || index + 1 >= args.Length || !int.TryParse(args[index + 1], out int pid)) return;
        try { using var previous = Process.GetProcessById(pid); previous.WaitForExit(15000); }
        catch (ArgumentException) { } // Already gone.
    }
    public void Completed(string[] args)
    {
        if (Environment.ProcessPath is not { } executable) return;
        UpdatePackage.CleanUp(executable);
        if (!args.Contains(RestartArgument)) return;
        Message = $"MicMix a été mis à jour en version {Current}.";
        // Shortcuts and the taskbar keep the previous icon until Windows is told that the file changed.
        SHChangeNotify(0x2000, 5, executable, IntPtr.Zero); // SHCNE_UPDATEITEM, SHCNF_PATHW
        SHChangeNotify(0x08000000, 0, null, IntPtr.Zero); // SHCNE_ASSOCCHANGED
    }
    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MicMix"); // GitHub refuses requests without one.
        return client;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(int eventId, uint flags, string? item1, IntPtr item2);
}
