using PlexBackupApp;

// The shortcuts' icons, for light and dark, on made-up shortcuts in the test's own folder. On its own:
//   dotnet run --project tests -- <an empty working folder> shortcuts
static partial class Tests
{
    static void ShortcutTests(string root)
    {
        Console.WriteLine("Shortcuts");
        Directory.CreateDirectory(root);
        string app = Path.Combine(root, "StormKeeper é.exe"), light = Path.Combine(root, "light.ico"), other = Path.Combine(root, "other.exe"), link = Path.Combine(root, "a.lnk");
        foreach (var f in new[] { app, light, other }) File.WriteAllText(f, "");
        Shortcuts.Make(link, app, "");
        Check("dark: one as Setup makes it is left as it is", !Shortcuts.Set(link, app, light, true) && Shortcuts.Read(link) == (app, ""));
        Check("light: it's given the black castle, and opens the same", Shortcuts.Set(link, app, light, false) && Shortcuts.Read(link) == (app, light));
        var when = File.GetLastWriteTimeUtc(link);
        Check("still light: it isn't written again", !Shortcuts.Set(link, app, light, false) && File.GetLastWriteTimeUtc(link) == when);
        Check("dark again: the program's own is back", Shortcuts.Set(link, app, light, true) && Shortcuts.Read(link) == (app, app));
        Check("and light again", Shortcuts.Set(link, app, light, false) && Shortcuts.Read(link) == (app, light));
        Shortcuts.Make(link, app, other);
        Check("an icon chosen by hand is left", !Shortcuts.Set(link, app, light, false) && !Shortcuts.Set(link, app, light, true) && Shortcuts.Read(link) == (app, other));
        Shortcuts.Make(link, other, "");
        Check("one that opens something else is left", !Shortcuts.Set(link, app, light, false) && Shortcuts.Read(link) == (other, ""));
        Check("one that isn't there isn't made", !Shortcuts.Set(link + "x.lnk", app, light, false) && !File.Exists(link + "x.lnk"));
    }
}
