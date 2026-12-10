using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Glass.Data;

/// <summary>
/// Marks things watched / unwatched everywhere Glass keeps track:
/// mpv's glass-positions.json (immediately), Plex directly when it's running on this PC,
/// otherwise the GlassSync queue that the scheduled sync pushes to Plex later.
/// </summary>
public static class WatchState
{
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };   // per call limits are set where each call is made

    // One marking job at a time, in the order they were asked for, so a second mark never races the first.
    static readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>
    /// Marks items watched / unwatched. The in-memory library changes at once (so the page can redraw
    /// straight away); the files and Plex are updated in the background, and this returns when that's done.
    /// Plex gets one request for a whole show or a whole season instead of one per episode.
    /// </summary>
    public static Task SetAsync(Settings settings, IEnumerable<Item> items, bool watched)
    {
        var list = items.Where(i => i.IsPlayable && !string.IsNullOrEmpty(i.File)).ToList();
        if (list.Count == 0) return Task.CompletedTask;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // 1. the in-memory library, so the UI reflects it right away
        foreach (var it in list)
        {
            it.Watched = watched;
            it.ViewOffset = 0;
            it.LastViewed = DateTime.Now;
        }

        // 2. everything else off the UI thread
        return Task.Run(async () =>
        {
            await gate.WaitAsync();
            try
            {
                try { UpdatePositions(settings, list, watched, now); } catch { }
                var failed = await TellPlex(list, watched);
                if (failed.Count > 0)
                {
                    try { QueueForSync(settings, failed, watched, now); } catch { }
                }
            }
            finally { gate.Release(); }
        });
    }

    /// <summary>
    /// Plex marks every episode under a show or season with one call, so ask that way when a whole
    /// show or season is in the list; the rest go a few at a time. Returns what Plex didn't take.
    /// </summary>
    static async Task<List<Item>> TellPlex(List<Item> list, bool watched)
    {
        var token = PlexToken();
        if (token == null) return list;
        var calls = new List<(int key, List<Item> covers)>();
        var left = new HashSet<Item>(list);
        foreach (var show in list.Select(i => i.Show).Where(s => s != null && s.Kind == Kind.Show).Distinct())
        {
            var eps = show.Episodes.Where(e => e.IsPlayable && !string.IsNullOrEmpty(e.File)).ToList();
            if (eps.Count > 1 && eps.All(left.Contains)) { calls.Add((show.Id, eps)); left.ExceptWith(eps); }
        }
        foreach (var season in left.Select(i => i.Season).Where(s => s != null).Distinct().ToList())
        {
            var eps = season!.Children.Where(e => e.IsPlayable && !string.IsNullOrEmpty(e.File)).ToList();
            if (eps.Count > 1 && eps.All(left.Contains)) { calls.Add((season.Id, eps)); left.ExceptWith(eps); }
        }
        calls.AddRange(left.Select(i => (i.Id, new List<Item> { i })));

        var verb = watched ? "scrobble" : "unscrobble";
        var failed = new System.Collections.Concurrent.ConcurrentBag<Item>();
        using var lanes = new SemaphoreSlim(4);   // a few at once: quick, without flooding the server
        await Task.WhenAll(calls.Select(async c =>
        {
            await lanes.WaitAsync();
            try
            {
                // a whole show can take Plex a while; single episodes shouldn't
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(c.covers.Count > 1 ? 30 : 5));
                using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:32400/:/{verb}?key={c.key}&identifier=com.plexapp.plugins.library");
                req.Headers.Add("X-Plex-Token", token);   // header, so the token stays out of the URL
                using var resp = await http.SendAsync(req, cts.Token);
                if (!resp.IsSuccessStatusCode) foreach (var it in c.covers) failed.Add(it);
            }
            catch { foreach (var it in c.covers) failed.Add(it); }
            finally { lanes.Release(); }
        }));
        return failed.ToList();
    }

    static void UpdatePositions(Settings settings, List<Item> items, bool watched, long now)
    {
        var path = Path.Combine(settings.MpvConfigDir, "glass-positions.json");
        JsonObject root;
        try { root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new() : new(); }
        catch { root = new(); }
        var byNorm = new Dictionary<string, string>();
        foreach (var kv in root) byNorm.TryAdd(PlexLibrary.NormPath(kv.Key), kv.Key);
        foreach (var it in items)
        {
            var key = byNorm.TryGetValue(PlexLibrary.NormPath(it.File!), out var k) ? k : it.File!;
            var entry = root[key] as JsonObject ?? new JsonObject();
            entry["pos"] = 0;
            entry["done"] = watched;
            if (it.DurationSec > 0) entry["dur"] = it.DurationSec;
            entry["t"] = now;
            root[key] = entry;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString(), new UTF8Encoding(false));
    }

    static void QueueForSync(Settings settings, List<Item> items, bool watched, long now)
    {
        var folder = SyncFolder(settings);
        Directory.CreateDirectory(folder);
        var qpath = Path.Combine(folder, "plex-queue.json");
        JsonArray queue;
        try { queue = File.Exists(qpath) ? JsonNode.Parse(File.ReadAllText(qpath)) as JsonArray ?? new() : new(); }
        catch { queue = new(); }
        foreach (var it in items)
        {
            var norm = PlexLibrary.NormPath(it.File!);
            for (int i = queue.Count - 1; i >= 0; i--)
                if (queue[i] is JsonObject o && o["path"]?.GetValue<string>() is { } p && PlexLibrary.NormPath(p) == norm) queue.RemoveAt(i);
            queue.Add(new JsonObject
            {
                ["path"] = it.File, ["pos"] = 0, ["dur"] = it.DurationSec, ["done"] = watched, ["unwatch"] = !watched, ["t"] = now,
            });
        }
        File.WriteAllText(qpath, queue.ToJsonString(), new UTF8Encoding(false));
    }

    static string SyncFolder(Settings settings)
    {
        try
        {
            var conf = Path.Combine(settings.MpvConfigDir, "script-opts", "glass.conf");
            if (File.Exists(conf))
                foreach (var line in File.ReadAllLines(conf))
                {
                    var m = Regex.Match(line, @"^\s*sync_folder\s*=\s*(.+?)\s*$");
                    if (m.Success && m.Groups[1].Value != "") return m.Groups[1].Value;
                }
        }
        catch { }
        return @"C:\Users\Public\GlassSync";
    }

    static string? PlexToken()
    {
        try { return Registry.CurrentUser.OpenSubKey(@"Software\Plex, Inc.\Plex Media Server")?.GetValue("PlexOnlineToken") as string; }
        catch { return null; }
    }
}
