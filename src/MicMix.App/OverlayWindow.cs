using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Automation;
using Forms = System.Windows.Forms;

namespace MicMix;

public sealed class OverlayWindow : Window
{
    private readonly App app;
    private readonly Border shell;
    private readonly TextBlock state;
    private readonly Border dot;
    private readonly Border[] bars = new Border[3];
    private IntPtr hwnd;
    private Native.Point start;
    private Native.Rect initial;
    private bool dragging, pressed;
    private string previousVisual = "";
    public OverlayWindow(App owner)
    {
        app = owner;
        Title = "MicMix · PC Audio"; Width = 126; Height = 54;
        FontFamily = (FontFamily)app.FindResource("UiFont"); UseLayoutRounding = true;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = app.OverlayQa; ShowActivated = false; Topmost = true; Focusable = false;
        Cursor = Cursors.Hand;
        // The bars of the MicMix icon, the label over its state, and a dot only when something needs attention.
        var icon = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        double[] heights = [10, 20, 13];
        for (int i = 0; i < bars.Length; i++)
            icon.Children.Add(bars[i] = new Border { Width = 4, Height = heights[i], CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, i < 2 ? 3 : 0, 0), VerticalAlignment = VerticalAlignment.Center });
        state = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, LineHeight = 20, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = "Son PC", FontSize = 11, Foreground = Resource("MuteBrush"), LineHeight = 14, LineStackingStrategy = LineStackingStrategy.BlockLineHeight });
        text.Children.Add(state);
        dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Resource("WarningBrush"), VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel { Margin = new Thickness(14, 0, 12, 0) };
        DockPanel.SetDock(dot, Dock.Right); row.Children.Add(dot); row.Children.Add(icon); row.Children.Add(text);
        shell = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = row };
        Content = shell;
        AutomationProperties.SetAutomationId(this, "PcAudioOverlay");
        ContextMenu = app.CreateOverlayMenu();
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            var style = Native.GetWindowLongPtr(hwnd, -20).ToInt64();
            Native.SetWindowLongPtr(hwnd, -20, new IntPtr(app.OverlayQa ? (style | 0x08000000) & ~0x80L : style | 0x08000000 | 0x00000080));
            HwndSource.FromHwnd(hwnd)?.AddHook(Hook);
        };
        Loaded += (_, _) => RestorePosition();
        MouseLeftButtonDown += (_, e) =>
        {
            Native.GetCursorPos(out start); Native.GetWindowRect(hwnd, out initial);
            pressed = true; dragging = false; CaptureMouse(); e.Handled = true;
        };
        MouseMove += (_, _) =>
        {
            if (!pressed) return;
            Native.GetCursorPos(out var cursor);
            int dx = cursor.X - start.X, dy = cursor.Y - start.Y;
            if (Math.Abs(dx) + Math.Abs(dy) > 5) dragging = true;
            if (dragging) Native.SetWindowPos(hwnd, new IntPtr(-1), initial.Left + dx, initial.Top + dy, 0, 0, 0x0011);
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            pressed = false; ReleaseMouseCapture();
            if (dragging) { ClampPosition(); SavePosition(); } else app.Toggle();
            e.Handled = true;
        };
        LostMouseCapture += (_, _) => { if (pressed) { pressed = false; if (dragging) { ClampPosition(); SavePosition(); } } };
        Update();
    }
    private IntPtr Hook(IntPtr handle, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == 0x0021) { handled = true; return new IntPtr(3); } // MA_NOACTIVATE
        if (message == 0x007E) Dispatcher.BeginInvoke(new Action(ClampPosition)); // display topology changed
        return IntPtr.Zero;
    }
    private void RestorePosition()
    {
        var work = Forms.Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        int x = app.Settings.OverlayX ?? work.Right - 160, y = app.Settings.OverlayY ?? work.Top + 100;
        Native.SetWindowPos(hwnd, new IntPtr(-1), x, y, 0, 0, 0x0011);
        ClampPosition();
    }
    private void ClampPosition()
    {
        if (hwnd == IntPtr.Zero) return;
        Native.GetWindowRect(hwnd, out var r);
        var work = Forms.Screen.FromRectangle(new System.Drawing.Rectangle(r.Left, r.Top, r.Right-r.Left, r.Bottom-r.Top)).WorkingArea;
        int x = Math.Clamp(r.Left, work.Left, Math.Max(work.Left, work.Right - (r.Right-r.Left)));
        int y = Math.Clamp(r.Top, work.Top, Math.Max(work.Top, work.Bottom - (r.Bottom-r.Top)));
        Native.SetWindowPos(hwnd, new IntPtr(-1), x, y, 0, 0, 0x0011);
    }
    private void SavePosition()
    {
        Native.GetWindowRect(hwnd, out var r);
        app.Settings.OverlayX = r.Left; app.Settings.OverlayY = r.Top; app.Save();
    }
    public void Update()
    {
        bool on = app.Settings.PcEnabled;
        bool fault = app.Engine != null && (!app.Engine.Status.OutputRunning || !app.Engine.Status.MicrophoneRunning || (on && !app.Engine.Status.PcRunning));
        string visual = $"{on}|{fault}|{app.Settings.Hotkey}|{app.Engine?.Status.Message}";
        if (visual == previousVisual) return;
        previousVisual = visual;
        state.Text = on ? "ON" : "OFF";
        state.Foreground = Resource(on ? "LiveBrush" : "InkBrush");
        foreach (var bar in bars) bar.Background = Resource(on ? "LiveBrush" : "ControlLineBrush");
        dot.Visibility = fault ? Visibility.Visible : Visibility.Hidden;
        shell.Background = Resource(on ? "LiveSoftBrush" : "SurfaceBrush");
        shell.BorderBrush = Resource(on ? "LiveLineBrush" : "StrongLineBrush");
        ToolTip = $"{(on ? "Micro + son PC" : "Micro uniquement")} · {app.Settings.Hotkey}\nGlisser pour déplacer · Clic droit : paramètres\n{app.Engine?.Status.Message}";
        AutomationProperties.SetName(this, $"PC Audio {state.Text}");
    }
    private Brush Resource(string key) => (Brush)app.FindResource(key);
}
