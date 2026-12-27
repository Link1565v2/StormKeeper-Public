using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace PlexBackupApp;

/// <summary>StormKeeper's own shortcuts, in the Start menu and on the desktop: a program has one icon whatever's behind it, so
/// these are given the black castle while Windows is light, and the program's own again when it's dark. One that isn't there,
/// opens something else or was given another icon by hand is left alone.</summary>
static class Shortcuts
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

    // (only what's used has its proper arguments, but every one has to be here, in this order)
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int room, IntPtr found, uint flags);
        void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription(); void GetWorkingDirectory(); void SetWorkingDirectory();
        void GetArguments(); void SetArguments(); void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd();
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int room, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath(); void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern void SHChangeNotify(int what, uint flags, string path, IntPtr other);

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>What one opens and its icon ("" for that program's own), or null if it can't be read.</summary>
    public static (string Opens, string Icon)? Read(string file)
    {
        var link = (IShellLink)new ShellLink();
        try { ((IPersistFile)link).Load(file, 0); return Read(link); }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { return null; }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    static (string, string) Read(IShellLink link)
    {
        var path = new StringBuilder(1024); var icon = new StringBuilder(1024);
        link.GetPath(path, path.Capacity, 0, 0);
        link.GetIconLocation(icon, icon.Capacity, out _);
        return (path.ToString(), icon.ToString());
    }

    /// <summary>For the tests: Setup makes the real ones.</summary>
    public static void Make(string file, string opens, string icon)
    {
        var link = (IShellLink)new ShellLink();
        try { link.SetPath(opens); if (icon != "") link.SetIconLocation(icon, 0); ((IPersistFile)link).Save(file, true); }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    /// <summary>Puts one right. True if it was changed.</summary>
    public static bool Set(string file, string program, string light, bool dark)
    {
        if (!File.Exists(file)) return false;
        var link = (IShellLink)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(file, 2);         // (to read and write)
            var (opens, icon) = Read(link);
            bool isLight = Same(icon, light);
            if (!Same(opens, program) || icon != "" && !isLight && !Same(icon, program) || isLight == !dark) return false;
            link.SetIconLocation(dark ? program : light, 0);
            ((IPersistFile)link).Save(file, true);
            SHChangeNotify(0x2000, 0x5, file, 0);       // (this file has changed, so it's drawn again)
            return true;
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    /// <summary>The installed StormKeeper's. A copy without its setup's light.ico beside it (a test's, or one from a build folder) has none.</summary>
    public static void Follow(bool dark)
    {
        string light = Path.Combine(AppContext.BaseDirectory, "light.ico");
        if (Env.IsTest || !File.Exists(light)) return;
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
        {
            string file = Path.Combine(Environment.GetFolderPath(folder), "StormKeeper.lnk");
            try { if (Set(file, Environment.ProcessPath, light, dark)) Log.Write($"The shortcut's icon is now for a {(dark ? "dark" : "light")} background: {file}"); }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { Log.Write($"The shortcut's icon couldn't be changed: {file}: {e.Message}"); }
        }
    }
}
