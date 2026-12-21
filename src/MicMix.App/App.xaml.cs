using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MicMix;

public partial class App : Application
{
    public Settings Settings { get; private set; } = new();
    public SettingsStore Store { get; private set; } = null!;
    public AudioEngine Engine { get; private set; } = null!;
    public GlobalHotkey Hotkey { get; private set; } = null!;
    public Updater Updater { get; private set; } = null!;
    public string HotkeyError { get; set; } = "";
    public bool OverlayQa { get; private set; }
    private OverlayWindow? overlay;
    private SettingsWindow? settingsWindow;
    private Forms.NotifyIcon? tray;
    private Forms.ToolStripMenuItem? trayToggle;
    private Icon? onIcon, offIcon;
    private Mutex? instance;
    private EventWaitHandle? showRequest;
    private RegisteredWaitHandle? showWait;
    private EventWaitHandle? quitRequest;
    private RegisteredWaitHandle? quitWait;
    private DispatcherTimer? timer, saveTimer;
    private int ticks;
    private bool exiting;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        OverlayQa = e.Args.Contains("--qa-overlay");
        DispatcherUnhandledException += (_, args) => { Log.Write(args.Exception.ToString()); MessageBox.Show(args.Exception.Message, "MicMix — erreur", MessageBoxButton.OK, MessageBoxImage.Error); args.Handled = true; };
        if (e.Args.Length >= 2 && e.Args[0] == "--diagnose")
        {
            try { File.WriteAllText(e.Args[1], JsonSerializer.Serialize(Devices.Read(), new JsonSerializerOptions { WriteIndented = true })); Shutdown(0); }
            catch (Exception ex) { File.WriteAllText(e.Args[1], ex.ToString()); Shutdown(1); }
            return;
        }
        if (e.Args.Contains("--quit"))
        {
            try { using var quit = EventWaitHandle.OpenExisting(@"Local\MicMix.Quit." + Environment.UserName); quit.Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown(); return;
        }
        Updater.WaitForPrevious(e.Args);
        instance = new Mutex(true, @"Local\MicMix.V1." + Environment.UserName, out bool first);
        showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MicMix.Show." + Environment.UserName);
        if (!first) { showRequest.Set(); Shutdown(); return; }
        showWait = ThreadPool.RegisterWaitForSingleObject(showRequest, (_, _) => Dispatcher.BeginInvoke(new Action(ShowSettings)), null, -1, false);
        quitRequest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MicMix.Quit." + Environment.UserName);
        quitWait = ThreadPool.RegisterWaitForSingleObject(quitRequest, (_, _) => Dispatcher.BeginInvoke(new Action(Quit)), null, -1, false);
        Updater = new Updater(this);
        Store = new SettingsStore(Path.Combine(Log.Folder, "settings.json"));
        bool firstRun = !File.Exists(Store.Path);
        Settings = Store.Load();
        if (Store.LastError != null) Log.Write(Store.LastError);
        Hotkey = new GlobalHotkey();
        if (!Hotkey.TrySet(Settings.Hotkey, out var error)) HotkeyError = error;
        Hotkey.Pressed += Toggle;
        Engine = new AudioEngine(Settings);
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        overlay = new OverlayWindow(this);
        onIcon = CreateIcon(true); offIcon = CreateIcon(false);
        var menu = new Forms.ContextMenuStrip { Renderer = new DarkMenuRenderer(), ForeColor = System.Drawing.Color.FromArgb(244, 244, 246), ShowImageMargin = false, ShowCheckMargin = true };
        trayToggle = new Forms.ToolStripMenuItem("Activer le son PC", null, (_, _) => Toggle());
        menu.Items.Add(trayToggle);
        menu.Items.Add("Paramètres", null, (_, _) => ShowSettings());
        menu.Items.Add("Afficher / masquer l’overlay", null, (_, _) => ToggleVisibility());
        menu.Items.Add(new Forms.ToolStripSeparator()); menu.Items.Add("Quitter", null, (_, _) => Quit());
        tray = new Forms.NotifyIcon { Icon = offIcon, Text = "MicMix · Micro uniquement", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => ShowSettings();
        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Save(); };
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        timer.Tick += (_, _) =>
        {
            overlay.Update(); settingsWindow?.Update();
            if (++ticks % 13 == 0) { ApplyVisibility(); settingsWindow?.RefreshDevices(); }
        };
        timer.Start(); ApplyVisibility(); RefreshState();
        Updater.Completed(e.Args);
        if (!e.Args.Contains("--background") || firstRun || HotkeyError.Length > 0) ShowSettings();
        if (HotkeyError.Length > 0) tray.ShowBalloonTip(5000, "MicMix · raccourci indisponible", HotkeyError, Forms.ToolTipIcon.Warning);
        Log.Write("MicMix démarré.");
    }
    public void Toggle()
    {
        if (exiting) return;
        Settings.PcEnabled = !Settings.PcEnabled; Engine.Mixer.PcEnabled = Settings.PcEnabled;
        SaveDebounced(); RefreshState();
    }
    private void RefreshState()
    {
        overlay?.Update(); settingsWindow?.Update();
        if (trayToggle != null) { trayToggle.Text = Settings.PcEnabled ? "Couper le son PC" : "Activer le son PC"; trayToggle.Checked = Settings.PcEnabled; }
        if (tray != null) { tray.Icon = Settings.PcEnabled ? onIcon : offIcon; tray.Text = "MicMix · " + (Settings.PcEnabled ? "Micro + PC" : "Micro uniquement"); }
    }
    public void Save() { Store.Save(Settings); }
    public void SaveDebounced() { saveTimer?.Stop(); saveTimer?.Start(); }
    public void ShowSettings()
    {
        if (exiting) return;
        if (settingsWindow == null)
        {
            settingsWindow = new SettingsWindow(this);
            settingsWindow.Closed += (_, _) => { settingsWindow = null; Save(); };
        }
        settingsWindow.Show(); if (settingsWindow.WindowState == WindowState.Minimized) settingsWindow.WindowState = WindowState.Normal;
        settingsWindow.Activate();
    }
    public ContextMenu CreateOverlayMenu()
    {
        var menu = new ContextMenu();
        void Add(string label, Action action) { var item = new MenuItem { Header = label }; item.Click += (_, _) => action(); menu.Items.Add(item); }
        Add("Activer / couper le son PC", Toggle); Add("Paramètres", ShowSettings);
        Add("Masquer l’overlay", ToggleVisibility); menu.Items.Add(new Separator()); Add("Quitter MicMix", Quit);
        return menu;
    }
    private void ToggleVisibility() { Settings.OverlayMode = overlay?.IsVisible == true ? "Hidden" : "Always"; Save(); ApplyVisibility(); }
    public void ApplyVisibility()
    {
        if (overlay == null) return;
        bool show = Settings.OverlayMode == "Always";
        if (Settings.OverlayMode == "Applications")
        {
            var filters = Settings.ApplicationFilter.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var process in Process.GetProcesses())
            {
                using (process) { try { if (filters.Contains(process.ProcessName)) show = true; } catch { } }
            }
        }
        if (show && !overlay.IsVisible) overlay.Show(); else if (!show && overlay.IsVisible) overlay.Hide();
    }
    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    { if (e.Mode == Microsoft.Win32.PowerModes.Resume && !exiting) Engine?.ResetAfterResume(); }
    public void Quit() { if (exiting) return; exiting = true; Save(); Shutdown(); }
    protected override void OnExit(ExitEventArgs e)
    {
        exiting = true; Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged; timer?.Stop(); saveTimer?.Stop(); showWait?.Unregister(null); showRequest?.Dispose(); quitWait?.Unregister(null); quitRequest?.Dispose();
        Engine?.Dispose(); Hotkey?.Dispose(); tray?.Dispose(); onIcon?.Dispose(); offIcon?.Dispose(); instance?.Dispose();
        base.OnExit(e);
    }
    private static Icon CreateIcon(bool enabled)
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.Clear(System.Drawing.Color.Transparent);
        // MicMix.ico in small: a dark tile stays visible on light and dark taskbars, only the bars change colour.
        using var tile = new System.Drawing.Drawing2D.GraphicsPath();
        foreach (var (x, y, angle) in new[] { (1, 1, 180), (17, 1, 270), (17, 17, 0), (1, 17, 90) }) tile.AddArc(x, y, 14, 14, angle, 90);
        tile.CloseFigure();
        using var background = new SolidBrush(System.Drawing.Color.FromArgb(13, 13, 13));
        using var border = new System.Drawing.Pen(System.Drawing.Color.FromArgb(106, 107, 108), 2);
        graphics.FillPath(background, tile); graphics.DrawPath(border, tile);
        using var bars = new System.Drawing.Pen(enabled ? System.Drawing.Color.FromArgb(91, 224, 180) : System.Drawing.Color.FromArgb(205, 205, 205), 4) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        graphics.DrawLine(bars, 9, 13, 9, 19); graphics.DrawLine(bars, 16, 8, 16, 24); graphics.DrawLine(bars, 23, 11, 23, 21);
        var handle = bitmap.GetHicon();
        try { using var icon = Icon.FromHandle(handle); return (Icon)icon.Clone(); }
        finally { DestroyIcon(handle); }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
