using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PlexBackupApp;

/// <summary>The small icons: just the castle and the bolt, white on a dark taskbar or title bar and black on a light one, and
/// the picture made for the size it's shown at. With a high contrast theme it's the program's own, which shows on anything.</summary>
static class AppIcon
{
    const int SmallWidth = 49, LargeWidth = 11, SetIcon = 0x80, ForTitle = 0, ForTaskbar = 1;
    [DllImport("user32")] static extern int GetSystemMetricsForDpi(int what, uint dpi);
    [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string title);
    [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    /// <summary>The taskbar has its own light or dark, apart from the one for apps.</summary>
    static bool DarkTaskbar
    {
        get
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("SystemUsesLightTheme") is not int n || n == 0; }
            catch (Exception) { return true; }
        }
    }

    static uint TaskbarDpi { get { uint d = GetDpiForWindow(FindWindow("Shell_TrayWnd", null)); return d != 0 ? d : (uint)SystemInformation.SmallIconSize.Width * 6; } }

    static Stream Open(string name) => typeof(AppIcon).Assembly.GetManifestResourceStream(name);
    public static string Name(bool dark, bool contrast) => contrast ? "app.ico" : dark ? "small.ico" : "small-dark.ico";
    public static Icon Get(string name, int size) { using var s = Open(name); return new Icon(s, size, size); }
    public static Icon Whole() { using var s = Open("app.ico"); return new Icon(s); }

    static (string Name, int Size) TrayNow => (Name(DarkTaskbar, SystemInformation.HighContrast), GetSystemMetricsForDpi(SmallWidth, TaskbarDpi));
    public static Icon ForTray() { var t = TrayNow; return Get(t.Name, t.Size); }

    static NotifyIcon tray;
    static Form window;
    static (string, int) trayIs;
    static (string, int, string, int) windowIs;
    static Icon title, taskbar;
    static bool? shortcutsAre;

    /// <summary>The window's: one for its title bar, one for its button on the taskbar.</summary>
    public static void On(Form f)
    {
        window = f;
        f.HandleCreated += (_, _) => Dress(true);
        f.VisibleChanged += (_, _) => Dress(true);          // (Windows Forms gives it its own again as it's shown)
        f.DpiChanged += (_, _) => f.BeginInvoke(() => Dress(true));
        Theme.Changed += () => Dress(false);
    }

    /// <summary>Keeps the tray's right when the taskbar changes: its colour, or the scale.</summary>
    public static void Watch(Control ui, NotifyIcon icon)
    {
        tray = icon;
        void Soon() { try { ui.BeginInvoke(Look); } catch (InvalidOperationException) { } }
        SystemEvents.UserPreferenceChanged += (_, _) => Soon();
        SystemEvents.DisplaySettingsChanged += (_, _) => Soon();
        Look();
    }

    public static void Look()
    {
        var now = TrayNow;
        if (tray != null && now != trayIs)
        {
            var old = tray.Icon;
            tray.Icon = Get(now.Name, now.Size);
            trayIs = now;
            old?.Dispose();
        }
        Dress(false);
        bool dark = DarkTaskbar || SystemInformation.HighContrast;
        if (dark == shortcutsAre) return;
        shortcutsAre = dark;
        Shortcuts.Follow(dark);
    }

    static void Dress(bool again)
    {
        if (window is not { IsHandleCreated: true }) return;
        bool contrast = SystemInformation.HighContrast;
        uint dpi = (uint)window.DeviceDpi;
        var now = (Name(Theme.Dark, contrast), GetSystemMetricsForDpi(SmallWidth, dpi), Name(DarkTaskbar, contrast), GetSystemMetricsForDpi(LargeWidth, dpi));
        if (!again && now == windowIs) return;
        var (oldTitle, oldTaskbar) = (title, taskbar);
        (title, taskbar) = (Get(now.Item1, now.Item2), Get(now.Item3, now.Item4));
        // (the taskbar only looks again when the title bar's changes, so that goes last)
        SendMessage(window.Handle, SetIcon, ForTaskbar, taskbar.Handle);
        SendMessage(window.Handle, SetIcon, ForTitle, 0);
        SendMessage(window.Handle, SetIcon, ForTitle, title.Handle);
        windowIs = now;
        oldTitle?.Dispose();
        oldTaskbar?.Dispose();
    }
}
