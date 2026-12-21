using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;

namespace MicMix;

internal static class Native
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    internal static void UseDarkTitleBar(IntPtr hwnd)
    {
        int enabled = 1, canvas = 0x0A0807; // Window colour as BGR; the caption colour is ignored before Windows 11.
        DwmSetWindowAttribute(hwnd, 20, ref enabled, 4); DwmSetWindowAttribute(hwnd, 35, ref canvas, 4);
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] internal static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] internal static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}

public sealed class GlobalHotkey : IDisposable
{
    private readonly HwndSource source;
    private int id = 100;
    private bool registered;
    private string current = "";
    public event Action? Pressed;
    public GlobalHotkey()
    {
        source = new HwndSource(new HwndSourceParameters("MicMix hotkey") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 });
        source.AddHook(Hook);
    }
    public bool TrySet(string text, out string error)
    {
        error = "";
        try
        {
            var gesture = (KeyGesture?)new KeyGestureConverter().ConvertFromInvariantString(text);
            if (gesture == null || gesture.Key is Key.None or Key.System) throw new ArgumentException();
            string canonical = gesture.GetDisplayStringForCulture(System.Globalization.CultureInfo.InvariantCulture);
            if (registered && canonical == current) return true;
            var mods = gesture.Modifiers;
            uint nativeMods = 0x4000;
            if (mods.HasFlag(ModifierKeys.Alt)) nativeMods |= 1;
            if (mods.HasFlag(ModifierKeys.Control)) nativeMods |= 2;
            if (mods.HasFlag(ModifierKeys.Shift)) nativeMods |= 4;
            if (mods.HasFlag(ModifierKeys.Windows)) nativeMods |= 8;
            int next = id == 100 ? 101 : 100;
            if (!Native.RegisterHotKey(source.Handle, next, nativeMods, (uint)KeyInterop.VirtualKeyFromKey(gesture.Key)))
            { error = "Ce raccourci est déjà utilisé. Essayez Ctrl+Shift+F8."; return false; }
            if (registered) Native.UnregisterHotKey(source.Handle, id);
            id = next; registered = true; current = canonical;
            return true;
        }
        catch { error = "Raccourci invalide. Exemples : F8, Ctrl+Shift+F8."; return false; }
    }
    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam.ToInt32() == id) { Pressed?.Invoke(); handled = true; }
        return IntPtr.Zero;
    }
    public void Dispose() { if (registered) Native.UnregisterHotKey(source.Handle, id); source.Dispose(); }
}

internal static class StartupRegistration
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        if (enabled) key.SetValue("MicMix", $"\"{Environment.ProcessPath}\" --background");
        else key.DeleteValue("MicMix", false);
    }
}
