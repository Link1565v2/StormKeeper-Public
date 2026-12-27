using System.Security.Cryptography;

namespace PlexBackupApp;

/// <summary>What the page asks for to put a backup back.</summary>
public static class RestoreWeb
{
    record Which(string Name);
    record Ask(string Name, bool Everything, bool Settings, bool Anyway);
    record Picked(string Id, List<string> Files);
    record Chosen(string Id, Dictionary<string, string> Choices);

    /// <summary>The playlists being put back, between the page's steps.</summary>
    class Lists { public string Id = RandomNumberGenerator.GetHexString(16); public List<SavedPlaylist> Read; public FoundAll Found; }

    public static void Map(WebApplication app, Runner runner, Action<string, string, bool> tell)
    {
        BackupItem Find(string name) => Backups.List(runner.Settings).FirstOrDefault(b => Path.GetFileName(b.Path) == name) ?? throw new BackupException("That backup isn't there any more.");
        const string Busy = "Something is running already.";

        app.MapPost("/api/restore-look", (Which w) =>
        {
            var c = Restoring.Of(Find(w.Name));
            if (!c.Databases) return Web.No("That backup has no Plex library database in it, so it can't be restored.");
            return Results.Ok(new { container = Os.InContainer, c.Everything, c.Settings, c.When, missing = Os.InContainer ? null : Restoring.Missing() });
        });
        app.MapPost("/api/restore", (Ask a) =>
        {
            if (Os.InContainer) return Web.No("In Docker, a backup is put back with the setup page.");
            var b = Find(a.Name);
            if (b.Kind == Kind.Playlists || RestoreJob.Source(b, a.Everything) == null) return Web.No("That backup doesn't have that in it.");
            if (Restoring.Missing() is string no) return Web.No(no);
            var want = new Restoring.Wanted { Id = RandomNumberGenerator.GetHexString(16), Name = a.Name, Everything = a.Everything, Settings = a.Settings, Anyway = a.Anyway };
            return Restoring.Start(runner, want, (text, good) => tell("Restore", text, good)) ? Results.Ok(new { }) : Web.No(Busy);
        });

        // ---- playlists, which Plex itself makes: nothing's stopped, and Plex's folder isn't touched
        Lists now = null;
        // (an answer waits here until the job is done, and the Status tab shows how far it is meanwhile)
        async Task<T> Wait<T>(string what, Func<CancellationToken, T> work) where T : class
        {
            var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!runner.Ask(what, work, (got, wrong) => { if (got != null) t.SetResult(got); else t.SetException(new BackupException(wrong ?? "Cancelled.")); })) throw new BackupException(Busy);
            var said = await t.Task;
            await Free();
            return said;
        }
        async Task Free() { for (int i = 0; i < 100 && runner.Busy != null; i++) await Task.Delay(50); }
        Lists Mine(string id) => now is Lists l && l.Id == id ? l : throw new BackupException("That was a while ago. Choose Restore… again.");

        app.MapPost("/api/playlists-in", async (Which w) =>
        {
            var b = Find(w.Name);
            if (b.Kind != Kind.Playlists) throw new BackupException("That isn't a backup of playlists.");
            var l = new Lists { Read = await Wait("Restoring playlists", ct => PlaylistRestore.In(b, ct)) };
            now = l;
            return new { l.Id, lists = l.Read.Select(x => new { file = Path.GetFileName(x.File), x.Title, x.Type, x.Items, x.Error, x.Smart }) };
        });
        app.MapPost("/api/playlists-find", async (Picked p) =>
        {
            var l = Mine(p.Id);
            var pick = l.Read.Where(x => x.Error == null && p.Files?.Contains(Path.GetFileName(x.File)) == true).ToList();
            if (pick.Count == 0) throw new BackupException("Tick at least one playlist.");
            var found = l.Found = await Wait("Restoring playlists", ct => PlaylistRestore.Find(pick, runner.Progress, ct));
            return new
            {
                lists = found.Lists.Select(f => new { f.List.Title, sure = f.Entries.Count(e => e.Choice != null), ask = f.Entries.Count(e => e.Status == "review"), none = f.Entries.Count(e => e.Status == "none") }),
                ask = found.Lists.SelectMany((f, i) => f.Entries.Select((e, j) => (f, i, e, j)).Where(x => x.e.Status == "review")
                    .Select(x => new { at = $"{x.i}/{x.j}", list = x.f.List.Title, x.e.Display, x.e.Path, options = x.e.Candidates.Select(k => new { key = k, name = found.Names.GetValueOrDefault(k, k) }) }))
            };
        });
        app.MapPost("/api/playlists-make", async (Chosen c) =>
        {
            var l = Mine(c.Id);
            if (l.Found == null) throw new BackupException("Find the playlists' songs first.");
            for (int i = 0; i < l.Found.Lists.Count; i++)
                for (int j = 0; j < l.Found.Lists[i].Entries.Count; j++)
                    if (l.Found.Lists[i].Entries[j] is { Status: "review" } e) e.Choice = c.Choices?.GetValueOrDefault($"{i}/{j}") is string k && e.Candidates.Contains(k) ? k : null;
            now = null;
            var t = new TaskCompletionSource<(string text, bool good)>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!runner.MakePlaylists(l.Found, (text, good) => { tell("Restoring playlists", text, good); t.SetResult((text, good)); })) { now = l; throw new BackupException(Busy); }
            var (said, well) = await t.Task;
            await Free();
            // (the list is in StormKeeper's own folder, where nobody else can look: so it's shown)
            const string listed = "\n\nWhat was left out is listed in:\n";
            var parts = said.Split(listed);
            string left = null;
            if (parts.Length == 2) try { left = File.ReadAllText(parts[1]).Trim(); } catch (IOException) { }
            return new { text = left == null ? said : parts[0], good = well, left };
        });
    }
}
