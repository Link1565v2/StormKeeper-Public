namespace PlexBackupApp;

/// <summary>Puts a backup back. It's copied beside Plex's folder and checked first, with Plex still running; only then is
/// Plex stopped and the two swapped. The folder that was there is kept, never deleted, and goes back if the swap fails.</summary>
public static class RestoreJob
{
    /// <summary>Where the backup holds what's to be restored, or null if it doesn't.</summary>
    public static string Source(BackupItem b, bool everything)
    {
        string root = Path.Combine(b.Path, "Plex Media Server");
        string dir = everything ? root : Path.Combine(Directory.Exists(root) ? root : b.Path, Plex.DatabasesPart);
        string lib = everything ? Path.Combine(dir, Plex.DatabasesPart, Plex.LibraryDb) : Path.Combine(dir, Plex.LibraryDb);
        return File.Exists(lib) ? dir : null;
    }

    public record Result(string KeptOld, string Warning);

    /// <summary>What was there couldn't be put back, so Plex mustn't be started: it'd make an empty library.</summary>
    public class LostException(string message) : BackupException(message);

    /// <summary>On disk while the folders are being swapped, so a power cut in between is put right, or at least said, at the next start.</summary>
    public class Swapping { public string Target { get; set; } public string Old { get; set; } public string Staging { get; set; } public bool Ran { get; set; } public bool Lost { get; set; } }
    public const string SwapFile = "restore-swapping.json";
    /// <summary>Whether something else is doing a restore just now, whose note that is (on Linux, its own service).</summary>
    public static Func<bool> Elsewhere = () => false;

    /// <summary>What's to be swapped. (Where a person has put it on another disk with a link, that's the folder itself.)</summary>
    public static string Target(bool everything) => Os.Behind(everything ? Plex.DataFolder : Plex.Databases);
    public static string Staging(bool everything) => Target(everything) + ".restoring";

    public static Result Run(BackupItem b, bool everything, bool registry, Progress p, CancellationToken ct, bool anyway = false)
    {
        try
        {
            string warning = Copy(b, everything, registry, p, ct, anyway);
            return Swap(b, everything, registry, warning, p);
        }
        finally { Clear(everything); }
    }

    public static void Clear(bool everything)
    {
        string staging = Staging(everything);
        if (Directory.Exists(staging))
            try { Directory.Delete(staging, true); } catch (Exception e) { Log.Write($"The restore's working copy couldn't be cleared: {staging}: {e.Message}"); }
    }

    /// <summary>The first part, with Plex still running: copied beside Plex's folder, and checked. A warning to pass on, or null.</summary>
    public static string Copy(BackupItem b, bool everything, bool registry, Progress p, CancellationToken ct, bool anyway)
    {
        string from = Source(b, everything) ?? throw new BackupException("That backup has no Plex library database in it, so it can't be restored.");
        string target = Target(everything), staging = Staging(everything);
        string regFile = Path.Combine(b.Path, Backups.RegFile), warning = null;
        registry &= everything;
        if (registry && !File.Exists(regFile)) throw new BackupException("That backup has no registry settings. Untick them to restore without.");

        p.Start("Looking at the backup…");
        var list = new DirectoryInfo(from).EnumerateFiles("*", Files.Everything).Select(f => new Files.Entry(Path.GetRelativePath(from, f.FullName), f.Length)).ToList();
        long total = list.Sum(e => e.Length);
        string parent = Path.GetDirectoryName(target);
        Directory.CreateDirectory(parent);
        Files.NeedSpace(parent, total, "the restore (what's there now is kept until you delete it)");
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        p.Start("Copying the backup…", total);
        foreach (var d in new DirectoryInfo(from).EnumerateDirectories("*", Files.Everything)) Directory.CreateDirectory(Path.Combine(staging, Path.GetRelativePath(from, d.FullName)));
        var (files, _, _, failed) = Files.Copy(from, staging, list, p, ct);
        if (failed.Count > 0 || files != list.Count) throw new BackupException("The backup couldn't all be read, so nothing was changed. " + failed.FirstOrDefault());

        p.Start("Checking the databases…");
        string dbDir = everything ? Path.Combine(staging, Plex.DatabasesPart) : staging;
        foreach (var db in Directory.GetFiles(dbDir, "*.db").Where(Sqlite.IsDatabase))
        {
            ct.ThrowIfCancellationRequested();
            string bad = Plex.CheckDatabase(db, ct);
            if (bad == null) continue;
            if (!Plex.IsLibrary(db)) { Log.Write($"Note: {Path.GetFileName(db)} in the backup has a fault; Plex can make it afresh: {bad}"); continue; }
            if (bad[0] != '?' && !anyway) throw new BackupException($"The backup's {Path.GetFileName(db)} is damaged, so nothing was changed: {bad}");
            warning = bad[0] == '?' ? "The databases couldn't be checked first: " + bad[1..] : $"Restored as you asked, though {Path.GetFileName(db)} has a fault: {bad}";
        }
        ct.ThrowIfCancellationRequested();
        return warning;
    }

    /// <summary>The second part. It isn't cancelled: it's quick, and half done is the worst of both.</summary>
    public static Result Swap(BackupItem b, bool everything, bool registry, string warning, Progress p)
    {
        string target = Target(everything), staging = Staging(everything), old;
        for (var at = DateTime.Now; Directory.Exists(old = target + $".before-restore-{at:yyMMdd-HHmmss}"); at = at.AddSeconds(1)) { }
        string regFile = Path.Combine(b.Path, Backups.RegFile);
        registry &= everything;
        bool wasRunning = Plex.IsRunning, lost = false;
        p.Start("Stopping Plex and swapping the folders…");
        try
        {
            KeepPlexPause.Begin();
            Store.Save(SwapFile, new Swapping { Target = target, Old = old, Staging = staging, Ran = wasRunning });
            Plex.Stop();
            if (Directory.Exists(target)) Move(target, old); else old = null;
            try { Move(staging, target); }
            catch (Exception e)
            {
                if (old == null) throw;
                try { Move(old, target); }
                catch (Exception back)
                {
                    // (Plex started now would find no data folder, and make an empty library)
                    lost = true;
                    // (the working copy goes now, and that's otherwise what tells that it never took the folder's place)
                    try { Store.Save(SwapFile, new Swapping { Target = target, Old = old, Staging = staging, Ran = wasRunning, Lost = true }); } catch (Exception no) when (no is IOException or UnauthorizedAccessException) { Log.Write("Restore: " + no.Message); }
                    throw new LostException($"The restore stopped part way ({e.Message}), and what was there couldn't be put back ({back.Message}). Nothing is lost: Plex's data is in {old}. Plex has been left stopped: don't start it yet. Rename that folder back to {Path.GetFileName(target)} first, or start StormKeeper again, and it tries once more.");
                }
                throw;
            }
            if (registry)
            {
                try
                {
                    Directory.CreateDirectory(Env.Data);
                    Plex.ExportRegistry(Store.PathOf($"registry-before-restore-{DateTime.Now:yyMMdd-HHmmss}.reg"));
                    Plex.ImportRegistry(regFile);
                }
                catch (Exception e) { warning = "The files are restored, but not the registry settings: " + e.Message; }
            }
        }
        finally
        {
            // (lost: Keep Plex Running stays paused too, and the note stays for the next start)
            if (!lost)
            {
                if (wasRunning) try { Plex.Start(); } catch (Exception e) { warning = "Plex couldn't be started again: " + e.Message; }
                KeepPlexPause.End();
                Forget();
            }
        }
        return new Result(old, warning);
    }

    static void Forget() { try { File.Delete(Store.PathOf(SwapFile)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Restore: its note couldn't be cleared: " + e.Message); } }

    /// <summary>At the start: a swap that was cut short. What there is to say about it, or null; and whether Plex mustn't be started yet.</summary>
    public static (string said, bool lost) Resume()
    {
        if (!File.Exists(Store.PathOf(SwapFile)) || Elsewhere()) return (null, false);
        var n = Store.Load<Swapping>(SwapFile);
        string said = null;
        if (n.Target != null)
        {
            const string Short = "A restore was cut short while the folders were being swapped";
            bool there = Directory.Exists(n.Target), old = n.Old != null && Directory.Exists(n.Old), copy = Directory.Exists(n.Staging);
            if (!there && !old && !Directory.Exists(Path.GetDirectoryName(n.Target))) return ($"{Short}, and {Path.GetDirectoryName(n.Target)} isn't there now. Is its drive attached? Start StormKeeper again once it is.", true);
            if (!there && old)
            {
                try { Move(n.Old, n.Target); said = $"{Short}, so what was there before has been put back. Nothing was restored."; }
                catch (BackupException e) { return ($"{Short}, and what was there couldn't be put back ({e.Message}). Nothing is lost: Plex's data is in {n.Old}. Rename that folder back to {Path.GetFileName(n.Target)} before starting Plex.", true); }
            }
            // (the copy never took its place, so what's there now was made by Plex since)
            else if (old && (copy || n.Lost)) said = $"{Short}, and Plex has made a new, empty folder since. Nothing is lost: Plex's data is in {n.Old}. To have it back, close Plex, rename {n.Target} to something else, then rename that folder to {Path.GetFileName(n.Target)}.";
            else if (old) said = $"A restore was cut short just after the folders were swapped. The backup is in place, but Plex's settings may not be: if anything's wrong, restore it again. What was there before is kept in {n.Old}.";
            if (copy) try { Directory.Delete(n.Staging, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"The restore's working copy couldn't be cleared: {n.Staging}: {e.Message}"); }
        }
        if (n.Ran) try { Plex.Start(); } catch (Exception e) { Log.Write("Plex had been stopped for a restore that was cut short, and couldn't be started again: " + e.Message); }
        Forget();
        return (said, false);
    }

    /// <summary>How long something's waited for that has a folder in use. (Changed only by the tests.)</summary>
    public static TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>Something may still have a file open for a moment after Plex goes (StormAmp reading the library, say).</summary>
    static void Move(string from, string to)
    {
        for (var until = DateTime.UtcNow + Patience; ;)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= until) throw new BackupException($"{from} is in use by another program, so it couldn't be swapped: {e.Message}");
                Thread.Sleep(500);
            }
        }
    }
}
