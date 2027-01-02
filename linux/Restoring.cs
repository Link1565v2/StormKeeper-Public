using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PlexBackupApp;

/// <summary>Putting back a backup of Plex's databases, or of everything. StormKeeper's own service can only read Plex's folder,
/// and stopping Plex takes more than its user may do. So it's done in steps by something else, only while it's asked for:
///   installed: native/stormkeeper-restore.service, which begins when StormKeeper writes down what's wanted;
///   in Docker: the setup (RestoreDocker.cs), in short-lived containers with Plex's folders.
/// The steps are `restore-copy` (Plex still running), then Plex is stopped, `restore-swap`, then Plex is started again. Each runs
/// as the user who owns Plex's files. Nothing but stopping and starting Plex is done as root.</summary>
public static class Restoring
{
    public const string WantedFile = "restore-wanted.json", StateFile = "restore-state.json", CancelFile = "restore-cancel", Service = "stormkeeper-restore.service";
    /// <summary>How a step ends when Plex must be left stopped (RestoreJob.LostException).</summary>
    public const int Lost = 3;

    /// <summary>What a person asked for. The name is only ever looked for among the backups that are there.</summary>
    public class Wanted { public string Id { get; set; } public string Name { get; set; } public bool Everything { get; set; } public bool Settings { get; set; } = true; public bool Anyway { get; set; } }

    /// <summary>How far it's got, for StormKeeper's page.</summary>
    public class Doing
    {
        public Wanted Wanted { get; set; }
        public string Stage { get; set; } = ""; public long Done { get; set; } public long Total { get; set; }
        public bool PlexRan { get; set; }
        public bool Copied { get; set; }
        public string Warning { get; set; }
        public bool Finished { get; set; } public bool Good { get; set; } public bool Swapped { get; set; } public bool Lost { get; set; } public bool Told { get; set; }
        public string Text { get; set; }
    }

    // ------------------------------------------------------------ what can be known before anything's copied
    /// <summary>Why this can't be put back, or null.</summary>
    public static string WhyNot(bool everything)
    {
        string target = RestoreJob.Target(everything), parent = Path.GetDirectoryName(target);
        // (a folder that's a disk or a share of its own can't be renamed, and one inside would go along with the old folder)
        var inside = Mounts.All().Select(m => m.Top).FirstOrDefault(m => m == target || m.StartsWith(target + "/", StringComparison.Ordinal));
        if (inside != null) return $"{inside} is a disk or a shared folder of its own, inside what would be swapped, so StormKeeper can't put this back by itself." + (everything && !UnderDatabases(inside) ? " Restoring only the databases would still work." : "");
        if (!Directory.Exists(parent)) return $"Plex's folder isn't there: {parent}. Start Plex once first, so that it makes it.";
        if (!CanMakeIn(parent)) return $"StormKeeper isn't allowed to write in {parent}, which has to belong to the user Plex runs as.";
        if (Directory.Exists(target) && !CanMakeIn(target)) return $"StormKeeper isn't allowed to change {target}, which has to belong to the user Plex runs as.";
        return null;
    }
    /// <summary>Found out by trying: in Docker this may be let past what the folder's own permissions say (start.sh), which asking doesn't tell.</summary>
    static bool CanMakeIn(string folder)
    {
        string d = Path.Combine(folder, ".stormkeeper-try-" + Guid.NewGuid().ToString("N")[..8]);
        try { Directory.CreateDirectory(d); Directory.Delete(d); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
    static bool UnderDatabases(string path) => path == RestoreJob.Target(false) || path.StartsWith(RestoreJob.Target(false) + "/", StringComparison.Ordinal);

    /// <summary>Every Plex running here as this user, outside a container: the service it's in, or null for one that isn't in a service of Plex's
    /// (as native/stormkeeper.sh finds them when it stops them).</summary>
    public static List<string> Running()
    {
        var all = new List<string>();
        foreach (var d in Directory.GetDirectories("/proc").Where(d => int.TryParse(Path.GetFileName(d), out _)))
            try
            {
                if (File.ReadAllText(d + "/comm").Trim() != "Plex Media Serv" || new FileInfo(d + "/ns/pid").LinkTarget != new FileInfo("/proc/self/ns/pid").LinkTarget) continue;
                all.Add(Unit(File.ReadAllText(d + "/cgroup")));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return all;
    }

    public static string Unit(string cgroup) => cgroup.Split('\n').Select(l => l.Split('/').Last().Trim()).FirstOrDefault(u => Regex.IsMatch(u, @"^[A-Za-z0-9:_.@\\-]*plex[A-Za-z0-9:_.@\\-]*\.service$", RegexOptions.IgnoreCase));

    // ------------------------------------------------------------ the steps
    /// <summary>`restore-copy`, `restore-swap` and `restore-end`: 0 when all's well, 1 when it's over and why was said, Lost when Plex mustn't be started.</summary>
    public static int Step(string step)
    {
        var said = Os.InContainer ? null : Store.Load<Doing>(StateFile);
        var settings = Settings.Load();
        Env.PlexUrl = Store.Load<Web.Server>(Web.ServerFile).PlexUrl ?? Env.PlexUrl;
        Doing s;
        if (step == "restore-list") return List(settings);
        if (Os.InContainer)
        {
            s = JsonSerializer.Deserialize<Doing>(Environment.GetEnvironmentVariable("STORMKEEPER_RESTORE") ?? "{}");
            // (its own folder is only borrowed here, to read)
            Env.Data = Path.Combine(Path.GetTempPath(), "stormkeeper-restore"); Directory.CreateDirectory(Env.Data);
        }
        else if (step == "restore-copy")
        {
            if (!File.Exists(Store.PathOf(WantedFile))) return 1;
            s = new Doing { Wanted = Store.Load<Wanted>(WantedFile) };
            // (gone before anything else: while it's there, systemd would begin this again)
            File.Delete(Store.PathOf(WantedFile)); File.Delete(Store.PathOf(CancelFile));
        }
        else s = said;
        if (step == "restore-end") return End(s);
        if (step == "restore-clear") { if (s?.Wanted != null) RestoreJob.Clear(s.Wanted.Everything); return 0; }
        if (s?.Wanted == null || step == "restore-swap" && !s.Copied) return 1;

        var p = new Progress();
        var stop = new CancellationTokenSource();
        using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; stop.Cancel(); });
        using var int_ = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; stop.Cancel(); });
        var gate = new object();
        void Tell() { lock (gate) { if (!s.Finished) { s.Stage = p.Stage; s.Done = p.Done; s.Total = p.Total; } Save(s); } }
        using var clock = new Timer(_ =>
        {
            if (!Os.InContainer && File.Exists(Store.PathOf(CancelFile))) stop.Cancel();
            try { Tell(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }, null, 0, 1000);
        void Over(string text, bool good) { lock (gate) { s.Finished = true; s.Good = good; s.Text = text; s.Stage = ""; } }
        int ends = 1;
        try
        {
            var folders = settings.Ready ? settings : new Settings { Folder = Os.InContainer ? "/backups" : null };
            var b = Backups.List(folders).FirstOrDefault(b => b.Kind != Kind.Playlists && Path.GetFileName(b.Path) == s.Wanted.Name) ?? throw new BackupException("That backup isn't there any more.");
            if (step == "restore-copy")
            {
                if (WhyNot(s.Wanted.Everything) is string no) throw new BackupException(no);
                if (!Os.InContainer)
                {
                    var plexes = Running();
                    if (plexes.Contains(null)) throw new BackupException("Plex is running, but not as a service, so StormKeeper can't stop and start it. Stop Plex yourself, then restore.");
                    s.PlexRan = plexes.Count > 0;
                }
                s.Warning = RestoreJob.Copy(b, s.Wanted.Everything, false, p, stop.Token, s.Wanted.Anyway);
                stop.Token.ThrowIfCancellationRequested();
                s.Copied = true;
                p.Start("Stopping Plex…");
            }
            else
            {
                p.Start("Waiting for Plex to stop…");
                Plex.Stop();
                if (s.Wanted.Everything) KeepSettings(s);
                var r = RestoreJob.Swap(b, s.Wanted.Everything, false, s.Warning, p);
                s.Swapped = true;
                Over("Restored." + (r.Warning == null ? "" : "\n\n" + r.Warning) + (r.KeptOld == null ? "" : $"\n\nWhat was there before is kept in:\n{r.KeptOld}{(Os.InContainer ? "\n(as Plex's container has it)" : "")}\n\nDelete it yourself once you're happy with Plex."), r.Warning == null);
            }
            ends = 0;
        }
        catch (OperationCanceledException) { Over("Cancelled. Nothing was changed.", false); }
        catch (Exception e)
        {
            Over("The restore didn't work.\n\n" + e.Message, false);
            if (e is not BackupException) Console.WriteLine(e);
            if (e is RestoreJob.LostException) { s.Lost = true; ends = Lost; }
        }
        if (ends != 0 || step == "restore-swap") RestoreJob.Clear(s.Wanted.Everything);
        clock.Change(Timeout.Infinite, Timeout.Infinite);
        Tell();
        return ends;
    }

    /// <summary>Plex's settings, with its sign-in and its name, are a file in its data folder. They stay as they are now when that's
    /// what was asked for, or when the backup has none (one made on Windows, where they're in the registry).</summary>
    static void KeepSettings(Doing s)
    {
        string now = RestoreJob.Target(true), next = RestoreJob.Staging(true);
        bool has = File.Exists(Path.Combine(next, Plex.PreferencesFile)) || File.Exists(Path.Combine(next, Plex.PreferencesToo));
        if (s.Wanted.Settings && has) return;
        foreach (var f in new[] { Plex.PreferencesFile, Plex.PreferencesToo })
        {
            string from = Path.Combine(now, f), to = Path.Combine(next, f);
            File.Delete(to);
            if (!File.Exists(from)) continue;
            File.Copy(from, to);
            Os.SameAccess(from, to);
        }
        if (s.Wanted.Settings) s.Warning = (s.Warning == null ? "" : s.Warning + "\n\n") + "That backup has none of Plex's settings for Linux in it, so they've been left as they were.";
    }

    /// <summary>Whatever happened, even if a step was ended from outside: nothing's left half said, or lying about.</summary>
    static int End(Doing s)
    {
        File.Delete(Store.PathOf(WantedFile)); File.Delete(Store.PathOf(CancelFile));
        if (s?.Wanted == null || s.Finished) return 0;
        // (ended between the two renames: this may write there, which StormKeeper itself may not)
        var (said, _) = RestoreJob.Resume();
        try { RestoreJob.Clear(s.Wanted.Everything); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        s.Finished = true; s.Stage = "";
        s.Text = "The restore didn't work.\n\n" + (said != null ? said : (s.Copied ? "Plex couldn't be stopped, or something ended it part way. " : "It was ended before the backup was all copied. ") + "Nothing was changed.") + " The reason is in: stormkeeper log";
        Save(s);
        return 0;
    }

    const string Mark = "RESTORE ";
    static void Save(Doing s) { if (Os.InContainer) Console.WriteLine(Mark + JsonSerializer.Serialize(s)); else Store.Save(StateFile, s); }
    /// <summary>The last that a step in a container said.</summary>
    public static Doing Read(string log) => log.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith(Mark) && l.EndsWith('}')) is string l ? JsonSerializer.Deserialize<Doing>(l[Mark.Length..]) : null;

    public record Choice(string Name, string When, string Size, bool Good, string Status, bool Everything, bool Databases, bool Settings);
    /// <summary>What there is to put back.</summary>
    public static List<Choice> Choices(Settings s) => Backups.List(s).Where(b => b.Kind != Kind.Playlists).Select(Of).Where(c => c.Databases).ToList();
    public static Choice Of(BackupItem b)
    {
        string all = RestoreJob.Source(b, true);
        return new(Path.GetFileName(b.Path), Text.When(b.When), b.Info == null ? "" : Text.Size(b.Info.Bytes), b.Info is { Warnings.Count: 0 }, b.Status, all != null, RestoreJob.Source(b, false) != null, all != null && File.Exists(Path.Combine(all, Plex.PreferencesFile)));
    }
    static int List(Settings s)
    {
        Console.WriteLine("BACKUPS " + JsonSerializer.Serialize(Choices(s.Ready ? s : new Settings { Folder = "/backups" })));
        return 0;
    }

    // ------------------------------------------------------------ StormKeeper's side of it, installed
    /// <summary>StormKeeper is being closed: whatever's being restored goes on without it.</summary>
    public static volatile bool Leaving;

    static string Systemctl(params string[] say)
    {
        try
        {
            var i = new ProcessStartInfo("systemctl") { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in say) i.ArgumentList.Add(a);
            using var p = Process.Start(i);
            string o = p.StandardOutput.ReadToEnd(); p.WaitForExit();
            return o.Trim();
        }
        catch (System.ComponentModel.Win32Exception) { return ""; }
    }
    /// <summary>Whether the restore's service is at work now.</summary>
    public static Func<bool> AtWork = () => Systemctl("is-active", Service) is "activating" or "active" or "deactivating" or "reloading";
    public static Func<string> Missing = () => Systemctl("is-active", "stormkeeper-restore.path") == "active" ? null : "The part that restores isn't installed. Run StormKeeper's installer again, then try once more.";

    /// <summary>One that was going, or that ended without anybody being told, when StormKeeper was started again.</summary>
    public static Doing Unsaid() => Store.Load<Doing>(StateFile) is { Wanted: not null, Told: false } s ? s : null;

    /// <summary>Asks for it (or goes on watching one that's going), and says how it went.</summary>
    public static bool Start(Runner runner, Wanted want, Action<string, bool> done) => runner.Work("Restore", (p, ct) =>
    {
        string id = want?.Id;
        // (at StormKeeper's start: what the last run left is cleared up first, as ever)
        string tidied = want == null ? runner.Tidy() : null;
        if (want != null)
        {
            Log.Write($"Restore started: {want.Name} ({(want.Everything ? "everything" : "databases only")})");
            p.Start("Starting…");
            Store.Save(WantedFile, want);
        }
        var began = DateTime.UtcNow;
        Doing s = null; bool asked = false;
        while (true)
        {
            Thread.Sleep(700);
            if (Leaving) return;
            if (ct.IsCancellationRequested && !asked) { asked = true; File.WriteAllText(Store.PathOf(CancelFile), ""); }
            bool working = AtWork();
            s = Store.Load<Doing>(StateFile);
            bool mine = s.Wanted != null && (id == null || s.Wanted.Id == id);
            if (mine && !s.Finished && s.Stage != "" && (s.Stage != p.Stage || s.Total != p.Total)) p.Start(s.Stage, s.Total);
            if (mine) p.Set(s.Done);
            if (working) continue;
            if (mine && s.Finished) break;
            if (DateTime.UtcNow - began < TimeSpan.FromSeconds(20)) continue;
            File.Delete(Store.PathOf(WantedFile)); File.Delete(Store.PathOf(CancelFile));
            s = mine ? s : new Doing { Wanted = want };
            s.Text = "The restore didn't work.\n\n" + (mine ? "It ended part way. " : "It didn't begin. ") + "The reason is in: stormkeeper log";
            break;
        }
        if (s.PlexRan && s.Swapped)
        {
            p.Start("Waiting for Plex to answer…");
            for (int i = 0; i < 90 && !Plex.IsRunning && !Leaving; i++) Thread.Sleep(1000);
            if (Leaving) return;
            if (!Plex.IsRunning) { s.Good = false; s.Text += "\n\nPlex hasn't answered since it was started again. It may still be busy. If it doesn't come back, look at: systemctl status plexmediaserver"; }
        }
        if (tidied != null) s.Text += "\n\n" + tidied;
        s.Told = true;
        Store.Save(StateFile, s);
        Log.Write("Restore: " + s.Text.Replace("\n\n", " ").Replace("\n", " "));
        done(s.Text, s.Good);
    });
}
