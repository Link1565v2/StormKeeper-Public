using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using PlexBackupApp;

// Restoring on Linux: the steps as the service and the Docker setup run them, without a Plex, and the playlists with a stand-in for it.
static partial class Tests
{
    static void Library(string plex, string says)
    {
        string db = Path.Combine(plex, Plex.DatabasesPart, Plex.LibraryDb);
        Directory.CreateDirectory(Path.GetDirectoryName(db));
        DbMake(db, $"PRAGMA journal_mode=wal; CREATE TABLE t(a); INSERT INTO t VALUES('{says}'); PRAGMA wal_checkpoint(TRUNCATE);");
    }
    static void DbMake(string db, string sql) { File.WriteAllBytes(db, Array.Empty<byte>()); DbCheck.Ask(db, sql); }
    static string Says() => DbCheck.Ask(Path.Combine(Plex.Databases, Plex.LibraryDb), "SELECT a FROM t;").Single();
    static string Prefs() => File.ReadAllText(Path.Combine(Plex.DataFolder, Plex.PreferencesFile));

    static void RestoreTests(string root)
    {
        Console.WriteLine("Restoring");
        var was = (Env.Data, Env.PlexData, Env.PlexUrl);
        string plex = Path.Combine(root, "lib", "Plex Media Server"), to = Path.Combine(root, "backups");
        Directory.CreateDirectory(plex); Directory.CreateDirectory(to);
        Env.Data = Path.Combine(root, "app"); Env.PlexData = plex; Env.PlexUrl = "http://127.0.0.1:18799";
        // (these are the steps of an installed one, also when they're run in the image to try it)
        string container = Environment.GetEnvironmentVariable("STORMKEEPER_CONTAINER");
        Environment.SetEnvironmentVariable("STORMKEEPER_CONTAINER", null);
        try
        {
            Library(plex, "old"); File.WriteAllText(Path.Combine(plex, Plex.PreferencesFile), "<Preferences FriendlyName=\"old\"/>");
            File.SetUnixFileMode(Path.Combine(plex, Plex.PreferencesFile), UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Directory.CreateDirectory(Path.Combine(plex, "Metadata", "empty")); File.WriteAllText(Path.Combine(plex, "Metadata", "poster"), "old");
            var s = new Settings { Folder = to }; Store.Save("settings.json", s);
            string full = Path.GetFileName(BackupJob.Run(Kind.Full, s, new Progress(), default).Folder), dbs = Path.GetFileName(BackupJob.Run(Kind.Database, s, new Progress(), default).Folder);
            void Newer() { DbCheck.Ask(Path.Combine(Plex.Databases, Plex.LibraryDb), "UPDATE t SET a='new';"); File.WriteAllText(Path.Combine(plex, "Metadata", "poster"), "new"); File.WriteAllText(Path.Combine(plex, Plex.PreferencesFile), "<Preferences FriendlyName=\"new\"/>"); }
            Restoring.Doing Go(string name, bool all, bool settings = true, bool anyway = false, Action between = null)
            {
                Store.Save(Restoring.WantedFile, new Restoring.Wanted { Id = "x", Name = name, Everything = all, Settings = settings, Anyway = anyway });
                int a = Restoring.Step("restore-copy"); between?.Invoke();
                if (a == 0) Restoring.Step("restore-swap");
                Restoring.Step("restore-end");
                return Store.Load<Restoring.Doing>(Restoring.StateFile);
            }
            string[] Beside(string of) => Directory.GetDirectories(Path.GetDirectoryName(of), Path.GetFileName(of) + "*").Select(Path.GetFileName).Where(n => n != Path.GetFileName(of)).ToArray();

            Check("what there is to put back is listed", string.Join("|", Restoring.Choices(s).OrderBy(c => c.Name).Select(c => $"{c.Everything},{c.Databases},{c.Settings},{c.Good}").Order()) == "False,True,False,True|True,True,True,True", string.Join("|", Restoring.Choices(s)));
            Newer();
            var r = Go(dbs, false);
            Check("the databases are put back, and only those", r.Good && r.Finished && Says() == "old" && Prefs().Contains("new") && File.ReadAllText(Path.Combine(plex, "Metadata", "poster")) == "new", r.Text);
            string kept = Beside(Plex.Databases).SingleOrDefault();
            Check("...what was there is kept, and nothing else is left over", kept?.Contains(".before-restore-") == true && DbCheck.Ask(Path.Combine(Plex.Databases, "..", kept, Plex.LibraryDb), "SELECT a FROM t;").Single() == "new" && !File.Exists(Store.PathOf(Restoring.WantedFile)));
            Directory.Delete(Path.Combine(Plex.Databases, "..", kept), true);

            Newer(); r = Go(full, true);
            Check("everything is put back, with Plex's settings, still only for their owner", r.Good && Says() == "old" && Prefs().Contains("old") && File.ReadAllText(Path.Combine(plex, "Metadata", "poster")) == "old" && Directory.Exists(Path.Combine(plex, "Metadata", "empty")) && (int)File.GetUnixFileMode(Path.Combine(plex, Plex.PreferencesFile)) == 0x180, r.Text);
            Newer(); r = Go(full, true, settings: false);
            Check("...or without its settings", r.Good && Says() == "old" && Prefs().Contains("new"), r.Text);
            string without = "20-01-01_050000_PlexFullBackup"; Process.Start("cp", new[] { "-a", Path.Combine(to, full), Path.Combine(to, without) }).WaitForExit(); File.Delete(Path.Combine(to, without, "Plex Media Server", Plex.PreferencesFile));
            Newer(); r = Go(without, true);
            Check("...a backup that has none keeps those there are, and says so", !r.Good && r.Swapped && Says() == "old" && Prefs().Contains("new") && r.Text.Contains("none of Plex's settings"), r.Text);

            string bad = "20-01-02_050000_PlexDBBackup"; Process.Start("cp", new[] { "-a", Path.Combine(to, dbs), Path.Combine(to, bad) }).WaitForExit();
            using (var f = File.OpenWrite(Path.Combine(to, bad, Plex.DatabasesPart, Plex.LibraryDb))) { f.Position = 4096; f.Write(Enumerable.Repeat((byte)0xEE, 4096).ToArray()); }
            Newer(); r = Go(bad, false);
            Check("a damaged one is refused, and nothing's changed", !r.Good && !r.Swapped && Says() == "new" && r.Text.Contains("damaged") && !Beside(Plex.Databases).Any(x => x.EndsWith(".restoring")), r.Text);
            r = Go("../../etc", false); Check("a name that isn't one of the backups is refused", !r.Good && r.Text.Contains("isn't there any more"), r.Text);
            r = Go(dbs, false, between: () => File.Delete(Store.PathOf("nothing"))); Newer();
            Store.Save(Restoring.WantedFile, new Restoring.Wanted { Id = "y", Name = dbs }); Restoring.Step("restore-copy"); Restoring.Step("restore-end"); r = Store.Load<Restoring.Doing>(Restoring.StateFile);
            Check("one that Plex couldn't be stopped for changes nothing, and is cleared away", r.Finished && !r.Good && Says() == "new" && r.Text.Contains("couldn't be stopped") && !Beside(Plex.Databases).Any(x => x.EndsWith(".restoring")), r.Text);

            // ---- ended between the two renames: by something that left the service to tidy, or by a power cut
            void Half()
            {
                Store.Save(Restoring.WantedFile, new Restoring.Wanted { Id = "z", Name = dbs }); Restoring.Step("restore-copy");
                string at = RestoreJob.Target(false), old = at + ".before-restore-270101-000000";
                Store.Save(RestoreJob.SwapFile, new RestoreJob.Swapping { Target = at, Old = old, Staging = RestoreJob.Staging(false) }); Directory.Move(at, old);
            }
            Newer(); Half(); Restoring.Step("restore-end"); r = Store.Load<Restoring.Doing>(Restoring.StateFile);
            Check("ended between the two renames: the service puts back what was there, and says so", r.Finished && !r.Good && Says() == "new" && r.Text.Contains("has been put back") && !r.Text.Contains("Nothing was changed") && !Beside(Plex.Databases).Any(x => x.EndsWith("270101-000000") || x.EndsWith(".restoring")) && !File.Exists(Store.PathOf(RestoreJob.SwapFile)), r.Text);
            Half(); AtStart();
            Check("...a power cut there: StormKeeper does, where it may, at its next start", Says() == "new" && !Beside(Plex.Databases).Any(x => x.EndsWith("270101-000000") || x.EndsWith(".restoring")));

            Console.WriteLine("  while something has the database open");
            using (var hold = Process.Start(new ProcessStartInfo("python3", new[] { "-c", "import sqlite3,sys\nc=sqlite3.connect(sys.argv[1]);c.execute('select * from t').fetchall();print('open',flush=True);sys.stdin.read()", Path.Combine(Plex.Databases, Plex.LibraryDb) }) { RedirectStandardOutput = true, RedirectStandardInput = true }))
            {
                hold.StandardOutput.ReadLine();
                r = Go(dbs, false); hold.StandardInput.Close(); hold.WaitForExit();
                Check("...it's never swapped", !r.Good && !r.Swapped && Says() == "new" && r.Text.Contains("still running"), r.Text);
            }

            string elsewhere = Path.Combine(root, "quick disk"); Directory.Move(Plex.Databases, elsewhere); Directory.CreateSymbolicLink(Plex.Databases, elsewhere);
            r = Go(dbs, false);
            Check("databases that are a link to another folder are swapped there, and the link stays", r.Good && Says() == "old" && new DirectoryInfo(Plex.Databases).LinkTarget == elsewhere && Beside(elsewhere).Length == 1, r.Text);
            File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            string no = Restoring.WhyNot(false); File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Check("a folder that can't be written in is said before anything's copied", no?.Contains("isn't allowed to write") == true, no);
            Check("the service Plex runs in is told, and only Plex's", Restoring.Unit("0::/system.slice/plexmediaserver.service\n") == "plexmediaserver.service" && Restoring.Unit("0::/system.slice/snap.plexmediaserver.plexmediaserver.service") == "snap.plexmediaserver.plexmediaserver.service" && Restoring.Unit("0::/user.slice/user-1000.slice/session-2.scope") == null && Restoring.Unit("0::/system.slice/ssh.service") == null && Restoring.Unit("0::/system.slice/plex;reboot.service") == null);
            var last = Restoring.Read("x\r\nRESTORE {\"Stage\":\"a\"}\r\nRESTORE {\"Stage\":\"b\",\"Copied\":true}\r\nRESTORE {\"Sta"); Check("what a container said last is read, even when cut short", last?.Stage == "b" && last.Copied);

            Watching(dbs);
            PlaylistsBack(Path.Combine(root, "lists"));
        }
        finally { (Env.Data, Env.PlexData, Env.PlexUrl) = was; Environment.SetEnvironmentVariable("STORMKEEPER_CONTAINER", container); }
    }

    /// <summary>StormKeeper started again with a restore nobody was told the end of: that's said, and the usual clearing up isn't skipped for it.</summary>
    static void AtStart()
    {
        var (at, runner) = (Restoring.AtWork, new Runner());
        try
        {
            Restoring.AtWork = () => false;
            var s = Store.Load<Restoring.Doing>(Restoring.StateFile); s.Finished = true; s.Text = "It ended."; Store.Save(Restoring.StateFile, s);
            string left = Store.PathOf("stereo-hash-test.txt"), text = null; File.WriteAllText(left, "");
            var done = new ManualResetEvent(false);
            Restoring.Start(runner, null, (t, g) => { text = t; done.Set(); });
            Check("a restore that ended unsaid is said at the next start, and the clearing up is done too", done.WaitOne(60_000) && text.StartsWith("It ended.") && text.Contains("has been put back") && !File.Exists(left), text);
            for (int i = 0; i < 100 && runner.Busy != null; i++) Thread.Sleep(50);
        }
        finally { Restoring.AtWork = at; }
    }

    /// <summary>StormKeeper's side: what it says when the service does its work, and when it never begins.</summary>
    static void Watching(string name)
    {
        var (at, runner) = (Restoring.AtWork, new Runner());
        try
        {
            Thread service = null; string text = null; bool good = false; var done = new ManualResetEvent(false);
            Restoring.AtWork = () =>
            {
                if (service == null && File.Exists(Store.PathOf(Restoring.WantedFile))) { service = new Thread(() => { if (Restoring.Step("restore-copy") == 0) Restoring.Step("restore-swap"); Restoring.Step("restore-end"); }); service.Start(); }
                return service?.IsAlive == true;
            };
            Restoring.Start(runner, new Restoring.Wanted { Id = "w1", Name = name }, (t, g) => { text = t; good = g; done.Set(); });
            Check("asked for on the page, it's done and said", done.WaitOne(60_000) && good && text.StartsWith("Restored.") && Restoring.Unsaid() == null, text);
            for (int i = 0; i < 100 && runner.Busy != null; i++) Thread.Sleep(50);
            Restoring.AtWork = () => false; done.Reset(); text = null;
            Restoring.Start(runner, new Restoring.Wanted { Id = "w2", Name = name }, (t, g) => { text = t; good = g; done.Set(); });
            Check("a service that never begins is said, and isn't left waiting", done.WaitOne(60_000) && !good && text.Contains("didn't begin") && !File.Exists(Store.PathOf(Restoring.WantedFile)), text);
        }
        finally { Restoring.AtWork = at; }
    }

    static void PlaylistsBack(string root)
    {
        Console.WriteLine("  playlists");
        File.WriteAllText(Path.Combine(Env.PlexData, Plex.PreferencesFile), "<Preferences PlexOnlineToken=\"not-a-real-token\"/>");
        var asked = new List<string>(); var web = new HttpListener(); web.Prefixes.Add("http://127.0.0.1:18799/"); web.Start();
        object Track(string key, string title, string file) => new { ratingKey = key, title, grandparentTitle = "Artist", parentTitle = "Album", duration = 64000, type = "track", Media = new[] { new { Part = new[] { new { file } } } } };
        new Thread(() =>
        {
            try
            {
                while (true)
                {
                    var c = web.GetContext(); string path = c.Request.Url.AbsolutePath; lock (asked) asked.Add(c.Request.HttpMethod + " " + c.Request.Url.PathAndQuery);
                    object said = path switch
                    {
                        "/identity" => new { machineIdentifier = "m" }, "/" => new { machineIdentifier = "m" },
                        "/library/sections" => new { Directory = new[] { new { key = "1", type = "artist", title = "Music" } } },
                        "/library/sections/1/all" => new { totalSize = 2, Metadata = new[] { Track("11", "First Tune", "/srv/music/Artist/Album/01 First Tune.flac"), Track("12", "Second Tune", "/srv/music/Artist/Album/02 Second Tune.flac") } },
                        "/playlists" when c.Request.HttpMethod == "POST" => new { Metadata = new[] { new { ratingKey = "99" } } },
                        "/playlists/99/items" => new { totalSize = 2, Metadata = new[] { new { ratingKey = "12" }, new { ratingKey = "11" } } },
                        _ => new { totalSize = 0 }
                    };
                    c.Response.OutputStream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { MediaContainer = said }))); c.Response.Close();
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
        }) { IsBackground = true }.Start();
        try
        {
            string folder = Path.Combine(root, "26-12-01_040000_PlexPlaylistBackup"); Directory.CreateDirectory(folder);
            File.WriteAllLines(Path.Combine(folder, "Mine.csv"), new[] { "playlist_order,metadata_id,title,metadata_type,duration_ms,file_path", "1,5,Second Tune,track,64000,/srv/music/Artist/Album/02 Second Tune.flac", "2,5,First Tune,track,64000,/srv/music/Artist/Album/01 First Tune.flac" });
            var lists = PlaylistRestore.In(new BackupItem(folder, Kind.Playlists, DateTime.Now, null), default);
            Check("a backup's playlists are read with this machine's Python", lists.Count == 1 && lists[0].Title == "Mine" && lists[0].Items == 2 && lists[0].Error == null, lists.FirstOrDefault()?.Error);
            var found = PlaylistRestore.Find(lists, new Progress(), default);
            Check("...found in Plex", found.Lists[0].Entries.All(e => e.Status == "exact") && string.Join(",", found.Lists[0].Entries.Select(e => e.Choice)) == "12,11", string.Join(",", found.Lists[0].Entries.Select(e => e.Status)));
            var made = PlaylistRestore.Make(found, new Progress(), default);
            Check("...and made as a new one", made[0].Problem == null && made[0].Added == 2 && made[0].Note == null && !asked.Any(a => a.StartsWith("DELETE")), made[0].Problem ?? made[0].Note);
        }
        finally { web.Stop(); }
    }
}
