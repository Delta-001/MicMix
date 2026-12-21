using System.Diagnostics;
using System.Windows.Automation;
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
    private string[]? previousExclusions;
    private string updateMessage = "";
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
        SaveStatus.Text = $"MicMix {Updater.Current} · enregistrement automatique";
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
        bool filter = app.Settings.FilterApplications;
        SystemDevice.IsEnabled = !filter;
        SystemSourceLabel.Text = filter ? "Toutes les sorties, par application" : "Sortie à capturer";
        ExclusionsPanel.Visibility = Show(filter);
        ExclusionsSummary.Text = filter ? "Gardez Discord exclu pour éviter l’écho en vocal." : "Tout le son de la sortie choisie est envoyé, y compris les voix de vos appels.";
        if (!ReferenceEquals(previousExclusions, app.Settings.ExcludedApplications)) ExclusionChips.ItemsSource = previousExclusions = app.Settings.ExcludedApplications;
        ApplicationFilterRow.Visibility = Show(app.Settings.OverlayMode == "Applications");
        if (OutputDevice.SelectedItem is AudioDevice destination)
            RoutingHelp.Text = destination.Name.Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase)
                ? "Voicemeeter doit être lancé et router cette entrée vers un bus B. Choisissez le micro de ce bus dans Discord (ex. Voicemeeter Out B1)."
                : "Dans Discord et les jeux, choisissez CABLE Output comme micro.\nDans Windows, gardez votre casque comme sortie sonore.";
        if (previousStatus != s)
        {
            previousStatus = s;
            StatusText.Text = s.Message;
            StatusDot.Fill = (Brush)FindResource(s.OutputRunning && s.MicrophoneRunning ? "LiveBrush" : "WarningBrush");
            ErrorText.Text = s.Detail; ErrorText.Visibility = Show(s.Detail.Length > 0);
            CableButton.Visibility = Show(!s.OutputRunning);
        }
        if (previousEnabled != app.Settings.PcEnabled)
        {
            previousEnabled = app.Settings.PcEnabled;
            ToggleLabel.Text = app.Settings.PcEnabled ? "Son PC activé" : "Activer le son PC";
            ToggleButton.Style = (Style)FindResource(app.Settings.PcEnabled ? "LiveButton" : "PrimaryButton");
            AutomationProperties.SetName(ToggleButton, app.Settings.PcEnabled ? "Couper le son PC" : "Activer le son PC");
        }
        ToggleKey.Text = app.Settings.Hotkey;
        UpdateButton.Content = app.Updater.Label; UpdateButton.IsEnabled = !app.Updater.Busy;
        if (updateMessage != app.Updater.Message) SaveStatus.Text = updateMessage = app.Updater.Message;
        MicPercent.Text = $"{MicVolume.Value:0} %"; PcPercent.Text = $"{PcVolume.Value:0} %";
        MicMeter.Value = s.MicrophoneRunning ? app.Engine.Mixer.MicrophonePeak : 0;
        PcMeter.Value = s.PcRunning ? app.Engine.Mixer.PcPeak : 0;
        DuckPercent.Text = $"{DuckLevel.Value:0} %"; DuckRow.Visibility = Show(app.Settings.DuckWhileSpeaking);
        DuckHelp.Text = app.Engine.Mixer.Ducking ? "Voix détectée, son PC baissé." : "Concerne le son envoyé, pas celui de votre casque.";
        LimiterText.Text = app.Engine.Mixer.Limiting ? "Limiteur en action. Baissez les volumes si cela dure."
            : app.Engine.Mixer.PcLowered ? "Son PC trop fort, ramené au niveau de la voix." : "Protection anti-saturation active.";
        var sync = app.Engine.MicrophoneSync;
        SyncText.Text = sync is { } m ? $"Micro : tampon {m.LatencyMs:0} ms (cible {m.TargetMs:0}), horloge {m.CorrectionPpm:+0;-0;0} ppm, {m.Glitches} resynchronisation(s)." : "";
        SyncText.Visibility = Show(sync != null);
    }
    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    private void Persist() { app.Save(); SaveStatus.Text = app.Store.LastError ?? "Enregistré"; }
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
    private async void UpdateClick(object sender, RoutedEventArgs e) { var click = app.Updater.ClickAsync(); Update(); await click; Update(); }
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
        app.Settings.OverlayMode = (string)selected.Tag; Persist(); app.ApplyVisibility(); Update();
    }
    private void StartupClick(object sender, RoutedEventArgs e)
    {
        try { StartupRegistration.Set(Startup.IsChecked == true); app.Settings.StartWithWindows = Startup.IsChecked == true; Persist(); }
        catch (Exception ex) { Startup.IsChecked = app.Settings.StartWithWindows; SaveStatus.Text = "Démarrage automatique : " + ex.Message; }
    }
    private void DoneClick(object sender, RoutedEventArgs e) { if (CommitHotkey()) Close(); }
}
