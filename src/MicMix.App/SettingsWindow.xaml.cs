using System.Diagnostics;
using System.Windows.Input;

namespace MicMix;

public partial class SettingsWindow : Window
{
    private readonly App app;
    private bool loading = true;
    private string inventoryKey = "";
    private bool refreshing;
    private EngineStatus? previousStatus;
    private bool? previousEnabled;
    private ExclusionsWindow? exclusionsWindow;
    public SettingsWindow(App app)
    {
        this.app = app; InitializeComponent();
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        MicVolume.Value = app.Settings.MicrophoneVolume * 100; PcVolume.Value = app.Settings.PcVolume * 100;
        DuckWhileSpeaking.IsChecked = app.Settings.DuckWhileSpeaking; DuckLevel.Value = app.Settings.DuckingLevel * 100;
        HotkeyText.Text = app.Settings.Hotkey; ApplicationFilter.Text = app.Settings.ApplicationFilter;
        Startup.IsChecked = app.Settings.StartWithWindows;
        FilterApplications.IsChecked = app.Settings.FilterApplications;
        Closed += (_, _) => exclusionsWindow?.Close();
        OverlayMode.SelectedIndex = app.Settings.OverlayMode == "Hidden" ? 1 : app.Settings.OverlayMode == "Applications" ? 2 : 0;
        loading = false; RefreshDevices(); Update();
    }
    public void RefreshDevices()
    {
        if (refreshing) return;
        refreshing = true;
        try
        {
            var inventory = app.Engine.Inventory;
            if (inventory == null) return;
            var key = string.Join("|", inventory.Microphones.Concat(inventory.Outputs).Select(x => x.Id + x.Name));
            if (key == inventoryKey && Microphone.Items.Count > 0) return;
            inventoryKey = key; loading = true;
            Populate(Microphone, inventory.Microphones.Where(x => !x.Virtual), app.Settings.MicrophoneId, "Automatique · micro de communication Windows");
            Populate(SystemDevice, inventory.Outputs.Where(x => !x.Virtual), app.Settings.SystemDeviceId, "Automatique · sortie Windows");
            Populate(OutputDevice, inventory.Outputs, app.Settings.OutputDeviceId, "Automatique · câble virtuel détecté");
        }
        catch (Exception ex) { SaveStatus.Text = "Actualisation impossible : " + ex.Message; }
        finally { loading = false; refreshing = false; }
    }
    private static void Populate(ComboBox combo, IEnumerable<AudioDevice> devices, string selected, string automatic)
    {
        var items = new List<AudioDevice> { new("", automatic, false, "") };
        items.AddRange(devices);
        if (selected.Length > 0 && items.All(x => x.Id != selected)) items.Add(new(selected, "Périphérique déconnecté · en attente", false, ""));
        combo.ItemsSource = items; combo.SelectedItem = items.FirstOrDefault(x => x.Id == selected) ?? items[0];
    }
    public void Update()
    {
        var s = app.Engine.Status;
        SystemDevice.IsEnabled = !app.Settings.FilterApplications;
        SystemSourceLabel.Text = app.Settings.FilterApplications ? "Son PC · capture des applications sur toutes les sorties" : "Son PC · sortie à capturer";
        ExclusionsButton.IsEnabled = app.Settings.FilterApplications;
        ExclusionsSummary.Text = app.Settings.FilterApplications ? "Exclues : " + (app.Settings.ExcludedApplications.Length == 0 ? "aucune" : string.Join(", ", app.Settings.ExcludedApplications)) : "Filtrage désactivé : les appels peuvent être renvoyés dans le micro.";
        if (OutputDevice.SelectedItem is AudioDevice destination)
            RoutingHelp.Text = destination.Name.Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase)
                ? "Voicemeeter doit être lancé et router cette entrée vers un bus B. Choisissez le micro de ce bus dans Discord (ex. Voicemeeter Out B1)."
                : "Dans Discord et les jeux : choisissez CABLE Output comme micro.\nDans Windows : gardez votre casque comme sortie sonore.";
        if (previousStatus != s)
        {
            previousStatus = s;
            StatusText.Text = s.Message;
            StatusText.Foreground = new SolidColorBrush(s.OutputRunning && s.MicrophoneRunning ? Color.FromRgb(91, 224, 180) : Color.FromRgb(255, 190, 105));
            ErrorText.Text = s.Detail; ErrorText.Visibility = s.Detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        if (previousEnabled != app.Settings.PcEnabled)
        {
            previousEnabled = app.Settings.PcEnabled;
            ToggleButton.Content = app.Settings.PcEnabled ? "PC AUDIO  ON" : "PC AUDIO  OFF";
            ToggleButton.Background = new SolidColorBrush(app.Settings.PcEnabled ? Color.FromRgb(35, 96, 77) : Color.FromRgb(40, 51, 66));
        }
        MicPercent.Text = $"{MicVolume.Value:0} %"; PcPercent.Text = $"{PcVolume.Value:0} %";
        MicMeter.Value = s.MicrophoneRunning ? app.Engine.Mixer.MicrophonePeak : 0;
        PcMeter.Value = s.PcRunning ? app.Engine.Mixer.PcPeak : 0;
        DuckPercent.Text = $"{DuckLevel.Value:0} %"; DuckLevel.IsEnabled = app.Settings.DuckWhileSpeaking;
        DuckHelp.Text = app.Engine.Mixer.Ducking ? "Voix détectée · son PC baissé" : "Concerne le son envoyé dans le micro virtuel. Votre casque ne change pas.";
        var sync = app.Engine.MicrophoneSync;
        LimiterText.Text = (app.Engine.Mixer.Limiting ? "Limiteur en action · réduisez les volumes si nécessaire" : "Protection anti-saturation active")
            + (sync is { } m ? $"\nMicro synchronisé · tampon {m.LatencyMs:0} ms (cible {m.TargetMs:0}) · compensation d’horloge {m.CorrectionPpm:+0;-0;0} ppm{(m.Glitches > 0 ? $" · {m.Glitches} resynchronisation(s)" : "")}" : "");
    }
    private void Persist() { app.Save(); SaveStatus.Text = app.Store.LastError ?? "Paramètres enregistrés automatiquement"; }
    private void RoutingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        if (Microphone.SelectedItem is AudioDevice mic) app.Settings.MicrophoneId = mic.Id;
        if (SystemDevice.SelectedItem is AudioDevice pc) app.Settings.SystemDeviceId = pc.Id;
        if (OutputDevice.SelectedItem is AudioDevice output) app.Settings.OutputDeviceId = output.Id;
        app.Engine.Update(app.Settings); Persist();
    }
    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (loading) return;
        app.Settings.MicrophoneVolume = (float)MicVolume.Value / 100; app.Settings.PcVolume = (float)PcVolume.Value / 100;
        app.Engine.Update(app.Settings); app.SaveDebounced(); Update();
    }
    private void DuckingClick(object sender, RoutedEventArgs e)
    { app.Settings.DuckWhileSpeaking = DuckWhileSpeaking.IsChecked == true; app.Engine.Update(app.Settings); Persist(); Update(); }
    private void DuckLevelChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (loading) return;
        app.Settings.DuckingLevel = (float)DuckLevel.Value / 100;
        app.Engine.Update(app.Settings); app.SaveDebounced(); Update();
    }
    private void ToggleClick(object sender, RoutedEventArgs e) => app.Toggle();
    private void FilterApplicationsClick(object sender, RoutedEventArgs e)
    { app.Settings.FilterApplications = FilterApplications.IsChecked == true; app.Engine.Update(app.Settings); Persist(); Update(); }
    private void ExclusionsClick(object sender, RoutedEventArgs e)
    {
        if (exclusionsWindow == null)
        {
            exclusionsWindow = new ExclusionsWindow(app) { Owner = this };
            exclusionsWindow.Closed += (_, _) => exclusionsWindow = null;
        }
        exclusionsWindow.Show(); exclusionsWindow.Activate();
    }
    private void RefreshClick(object sender, RoutedEventArgs e) { inventoryKey = ""; RefreshDevices(); app.Engine.Retry(); }
    private void CableClick(object sender, RoutedEventArgs e)
    { try { Process.Start(new ProcessStartInfo("https://vb-audio.com/Cable/") { UseShellExecute = true }); } catch (Exception ex) { SaveStatus.Text = ex.Message; } }
    private bool CommitHotkey()
    {
        if (app.Hotkey.TrySet(HotkeyText.Text.Trim(), out string error))
        { app.HotkeyError = ""; app.Settings.Hotkey = HotkeyText.Text.Trim(); Persist(); return true; }
        SaveStatus.Text = error; return false;
    }
    private void HotkeyCommit(object sender, KeyboardFocusChangedEventArgs e) => CommitHotkey();
    private void HotkeyKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { CommitHotkey(); e.Handled = true; } }
    private void FilterCommit(object sender, KeyboardFocusChangedEventArgs e) { app.Settings.ApplicationFilter = ApplicationFilter.Text.Trim(); Persist(); app.ApplyVisibility(); }
    private void OverlayChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || OverlayMode.SelectedItem is not ComboBoxItem selected) return;
        app.Settings.OverlayMode = (string)selected.Tag; Persist(); app.ApplyVisibility();
    }
    private void StartupClick(object sender, RoutedEventArgs e)
    {
        try { StartupRegistration.Set(Startup.IsChecked == true); app.Settings.StartWithWindows = Startup.IsChecked == true; Persist(); }
        catch (Exception ex) { Startup.IsChecked = app.Settings.StartWithWindows; SaveStatus.Text = "Démarrage automatique : " + ex.Message; }
    }
    private void DoneClick(object sender, RoutedEventArgs e) { if (CommitHotkey()) Close(); }
}
