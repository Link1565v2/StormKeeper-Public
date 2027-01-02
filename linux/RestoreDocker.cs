using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PlexBackupApp;

/// <summary>Putting a backup back, from the setup page: only the setup has Docker's socket, so only it can stop and start Plex's
/// container. The copying is done in containers made for it, with this image, StormKeeper's folders to read and Plex's as Plex has them.</summary>
public class RestoreDocker(Docker docker, string name, Func<string> image)
{
    static string S(JsonNode n) => n?.GetValue<string>() ?? "";
    readonly object gate = new();
    Restoring.Doing now;
    string worker;
    bool cancel, swapping;
    Thread job;

    /// <summary>StormKeeper's container and Plex's, or why it can't be done.</summary>
    (JsonNode keeper, JsonNode plex) Both()
    {
        var k = docker.Look(name) ?? throw new BackupException("Set StormKeeper up first, with the folder your backups are in. Then they can be put back here.");
        string from = S(k["HostConfig"]?["VolumesFrom"]?.AsArray().FirstOrDefault());
        if (from == "") throw new BackupException($"StormKeeper's container, {name}, doesn't borrow its folders from Plex's, so which Plex to restore can't be told. Set StormKeeper up again.");
        return (k, docker.Look(from.Split(':')[0]) ?? throw new BackupException("Plex's container was made again since StormKeeper's was. Set StormKeeper up again first."));
    }

    static bool Runs(JsonNode c) => c["State"]?["Running"]?.GetValue<bool>() == true;

    /// <summary>One made for a step. Plex's folders come last, so that where both have a folder, it's as Plex has it.</summary>
    string Make(JsonNode keeper, JsonNode plex, string step, Restoring.Doing s, bool write)
    {
        var env = new JsonArray();
        foreach (var e in keeper["Config"]?["Env"]?.AsArray().Select(S) ?? Array.Empty<string>())
            if (Regex.IsMatch(e, "^(TZ|PUID|PGID|PLEX_DATA|PLEX_URL)=")) env.Add(e);
        if (s != null) env.Add("STORMKEEPER_RESTORE=" + JsonSerializer.Serialize(s));
        var from = new JsonArray(S(keeper["Id"]) + ":ro");
        if (write) from.Add(S(plex["Id"]) + ":rw");
        return docker.Create($"{name}-restore-{Guid.NewGuid().ToString("N")[..8]}", new JsonObject
        {
            ["Image"] = image(), ["Env"] = env, ["Cmd"] = new JsonArray(step), ["Tty"] = true, ["Labels"] = new JsonObject { ["stormkeeper.made-by-setup"] = "restore" },
            ["HostConfig"] = new JsonObject { ["VolumesFrom"] = from, ["ExtraHosts"] = new JsonArray("host.docker.internal:host-gateway") }
        });
    }

    public object List()
    {
        if (docker.Look(name) == null) return new { ready = false };
        var (keeper, plex) = Both();
        string id = Make(keeper, plex, "restore-list", null, false);
        try
        {
            docker.Start(id); docker.Wait(id);
            string said = docker.Said(id);
            var m = Regex.Match(said, @"BACKUPS (\[.*\])");
            if (!m.Success) throw new BackupException("The backups couldn't be listed: " + said.Trim());
            return new { ready = true, plex = S(plex["Name"]).TrimStart('/'), all = JsonSerializer.Deserialize<List<Restoring.Choice>>(m.Groups[1].Value) };
        }
        finally { docker.Remove(id); }
    }

    /// <summary>Runs a step to its end, and what it said last.</summary>
    Restoring.Doing Run(JsonNode keeper, JsonNode plex, string step, Restoring.Doing s)
    {
        string id = Make(keeper, plex, step, s, true);
        lock (gate) worker = id;
        try
        {
            docker.Start(id);
            while (true)
            {
                Thread.Sleep(700);
                bool runs = Runs(docker.Look(id) ?? throw new BackupException("The container doing it has gone."));
                string log = docker.Said(id, runs ? 20 : 200);
                if (Restoring.Read(log) is { } said) lock (gate) now = s = said;
                bool asked; lock (gate) asked = cancel && !swapping;
                if (runs && asked) { docker.Stop(id); continue; }
                if (runs) continue;
                if (!s.Finished && step == "restore-swap" || !s.Finished && !s.Copied) throw new BackupException("It ended early: " + log.Trim());
                return s;
            }
        }
        finally { lock (gate) worker = null; docker.Remove(id); }
    }

    public void Start(Restoring.Wanted want)
    {
        lock (gate)
        {
            if (job?.IsAlive == true) throw new BackupException("A backup is being put back already.");
            var (keeper, plex) = Both();
            want.Id = RandomNumberGenerator.GetHexString(16);
            now = new Restoring.Doing { Wanted = want, Stage = "Starting…" };
            cancel = swapping = false;
            job = new Thread(() => Go(keeper, plex)) { IsBackground = true };
            job.Start();
        }
    }

    void Go(JsonNode keeper, JsonNode plex)
    {
        string k = S(keeper["Id"]), x = S(plex["Id"]), warning = null;
        bool keeperRan = false, stopped = false, swapStarted = false;
        Restoring.Doing s; lock (gate) s = now;
        void Stage(string what) { lock (gate) now = s = new Restoring.Doing { Wanted = s.Wanted, Copied = s.Copied, Warning = s.Warning, PlexRan = s.PlexRan, Stage = what }; }
        try
        {
            // (it might be making a backup of what's about to be swapped, or clearing away the one that's wanted)
            if (Runs(docker.Look(k))) { keeperRan = true; docker.Stop(k); }
            s = Run(keeper, plex, "restore-copy", s);
            if (!s.Finished)
            {
                lock (gate) { if (cancel) throw new OperationCanceledException(); swapping = true; }
                Stage("Stopping Plex…");
                // (as it is now: it may have been started or stopped since)
                if (Runs(docker.Look(x))) { stopped = true; docker.Stop(x, 90); }
                Stage("Swapping the folders…");
                swapStarted = true;
                s = Run(keeper, plex, "restore-swap", s);
            }
        }
        catch (OperationCanceledException) { s = new Restoring.Doing { Wanted = s.Wanted, Finished = true, Text = "Cancelled. Nothing was changed." }; Tidy(keeper, plex, s); }
        catch (Exception e)
        {
            Console.WriteLine("Restore: " + e.Message);
            s = new Restoring.Doing { Wanted = s.Wanted, Finished = true, Text = "The restore didn't work.\n\n" + e.Message + (swapStarted ? "\n\nLook at Plex before you try again." : "\n\nNothing was changed.") };
            if (!swapStarted) Tidy(keeper, plex, s);
        }
        if (stopped && !s.Lost) try { docker.Start(x); } catch (BackupException e) { warning = "Plex's container couldn't be started again. " + e.Message; }
        if (keeperRan) try { docker.Start(k); } catch (BackupException e) { warning = (warning == null ? "" : warning + "\n\n") + "StormKeeper's container couldn't be started again. " + e.Message; }
        if (warning != null) { s.Good = false; s.Text += "\n\n" + warning; }
        s.Finished = true;
        Console.WriteLine("Restore: " + s.Text.Replace("\n\n", " ").Replace("\n", " "));
        lock (gate) now = s;
    }

    /// <summary>Takes away the copy that was being made, when what made it couldn't.</summary>
    void Tidy(JsonNode keeper, JsonNode plex, Restoring.Doing s)
    {
        string id = null;
        try { id = Make(keeper, plex, "restore-clear", new Restoring.Doing { Wanted = s.Wanted }, true); docker.Start(id); docker.Wait(id); }
        catch (BackupException e) { Console.WriteLine("Restore: its working copy couldn't be cleared: " + e.Message); }
        finally { if (id != null) try { docker.Remove(id); } catch (BackupException) { } }
    }

    public object Now()
    {
        // (a step says it's finished before Plex's container and StormKeeper's are started again)
        lock (gate) return now == null ? new { none = true } : new
        {
            busy = !now.Finished || Busy, stage = now.Finished ? "Starting Plex again…" : cancel && !swapping ? "Cancelling…" : now.Stage, amounts = now.Total > 0 ? $"{Text.Size(now.Done)} of {Text.Size(now.Total)}" : "",
            part = now.Total > 0 ? Math.Clamp(now.Done / (double)now.Total, 0, 1) : (double?)null, canCancel = !swapping && !cancel, now.Good, now.Text
        };
    }

    public void Cancel() { lock (gate) cancel = true; }

    /// <summary>For closing the setup: one that's copying is cancelled, and one that's swapping is seen through, so Plex is never left stopped.
    /// (Docker gives ten seconds unless it was told otherwise: hence --stop-timeout in the command the guide gives.)</summary>
    public void Finish() { Cancel(); job?.Join(TimeSpan.FromMinutes(4)); }
    public bool Busy => job?.IsAlive == true;
}
