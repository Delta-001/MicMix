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
    private readonly TextBlock dot;
    private IntPtr hwnd;
    private Native.Point start;
    private Native.Rect initial;
    private bool dragging, pressed;
    private string previousVisual = "";
    public OverlayWindow(App owner)
    {
        app = owner;
        Title = "MicMix · PC Audio"; Width = 126; Height = 62;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = app.OverlayQa; ShowActivated = false; Topmost = true; Focusable = false;
        Cursor = Cursors.Hand;
        var grid = new Grid { Margin = new Thickness(12, 7, 12, 7) };
        grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock { Text = "PC AUDIO", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Color("#C4CCDA"), VerticalAlignment = VerticalAlignment.Center };
        dot = new TextBlock { Text = "●", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(dot, 1);
        state = new TextBlock { FontSize = 19, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(state, 1);
        var grip = new TextBlock { Text = "⠿", Foreground = Color("#8893A6"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(grip, 1); Grid.SetColumn(grip, 1);
        grid.Children.Add(label); grid.Children.Add(dot); grid.Children.Add(state); grid.Children.Add(grip);
        shell = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = grid };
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
        state.Foreground = Color(on ? "#5BE0B4" : "#E8EDF7");
        dot.Foreground = Color(fault ? "#FFBE69" : on ? "#5BE0B4" : "#7F8A9C");
        shell.Background = Color(on ? "#152C29" : "#1B212B");
        shell.BorderBrush = Color(on ? "#3C9E82" : "#435067");
        ToolTip = $"{(on ? "Micro + son PC" : "Micro uniquement")} · {app.Settings.Hotkey}\nGlisser pour déplacer · Clic droit : paramètres\n{app.Engine?.Status.Message}";
        AutomationProperties.SetName(this, $"PC Audio {state.Text}");
    }
    private static SolidColorBrush Color(string hex) { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); brush.Freeze(); return brush; }
}
