using System.Globalization;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

public sealed record Download(string Key, string Name, string Source, long Done, long Total, double Bps)
{
    public double Percent => Total > 0 ? Math.Clamp(100.0 * Done / Total, 0, 100) : -1;
}

public sealed class DownloadService
{
    public IReadOnlyList<Download> Items { get; internal set; } = [];
    public readonly List<(string Name, string Source, DateTime At)> Finished = new();
    public event Action<string, string>? Completed;

    static readonly string[] Partial = [".crdownload", ".part", ".opdownload"];
    [DllImport("shell32")] static extern int SHGetKnownFolderPath(in Guid id, uint f, IntPtr t, out IntPtr p);

    readonly Dictionary<string, (long Size, DateTime At, double Bps)> last = new();
    readonly Dictionary<int, SteamGame?> names = new();
    FileSystemWatcher? watcher;
    public static string Folder()
    {
        if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out var p) != 0) return "";
        try { return Marshal.PtrToStringUni(p) ?? ""; } finally { Marshal.FreeCoTaskMem(p); }
    }

    public void Start(CancellationToken ct, string? folder = null)
    {
        var dir = folder ?? Folder();
        if (Directory.Exists(dir))
        {
            watcher = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName, EnableRaisingEvents = true };
            // 瀏覽器下載完會把暫存檔改回正式檔名
            watcher.Renamed += (_, e) => { if (IsPartial(e.OldFullPath) && !IsPartial(e.FullPath)) Done(Path.GetFileName(e.FullPath), "瀏覽器"); };
        }
        _ = Task.Run(async () =>
        {
            var steamBusy = new Dictionary<int, string>();
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var list = new List<Download>();
                    if (Directory.Exists(dir)) foreach (var f in Directory.EnumerateFiles(dir).Where(IsPartial)) if (Browser(f) is { } d) list.Add(d);
                    var steam = SteamDownloads(); list.AddRange(steam.Select(s => s.D));
                    foreach (var (id, name) in steamBusy.ToArray()) if (steam.All(s => s.Id != id)) { steamBusy.Remove(id); if (IsInstalled(id)) Done(name, "Steam"); }
                    foreach (var s in steam) steamBusy[s.Id] = s.D.Name;
                    foreach (var k in last.Keys.Except(list.Select(l => l.Key)).ToArray()) last.Remove(k);
                    Items = list;
                }
                catch (Exception e) { Log.Write("下載偵測", e); }
                try { if (Items.Count > 0 && !Calm.Locked) await Task.Delay(1000, ct); else await Calm.Rest(3000, 5000, 10000, ct); } catch { return; }
            }
        });
    }

    static bool IsPartial(string f) => Partial.Contains(Path.GetExtension(f).ToLowerInvariant());
    void Done(string name, string src) { lock (Finished) { Finished.Insert(0, (name, src, DateTime.Now)); if (Finished.Count > 6) Finished.RemoveAt(6); } Completed?.Invoke(name, src); }

    Download? Browser(string f)
    {
        var info = new FileInfo(f); if (!info.Exists) return null;
        // 很久沒動的是以前中斷的殘檔，不算正在下載
        if (!last.ContainsKey(f) && DateTime.Now - info.LastWriteTime > TimeSpan.FromMinutes(5)) return null;
        var size = info.Length; var now = DateTime.UtcNow; double bps = 0;
        if (last.TryGetValue(f, out var p)) { var dt = (now - p.At).TotalSeconds; var cur = dt > 0 ? Math.Max(0, (size - p.Size) / dt) : 0; bps = p.Bps * .6 + cur * .4; }
        last[f] = (size, now, bps);
        var name = Path.GetFileNameWithoutExtension(f);
        if (Regex.IsMatch(name, @"^(Unconfirmed|未確認|未确认) ")) name = "瀏覽器下載中的檔案";
        return new Download(f, name, "瀏覽器", size, 0, bps);
    }

    static bool IsInstalled(int id)
    {
        foreach (var lib in Steam.Libraries())
            try { var f = Path.Combine(lib, $"appmanifest_{id}.acf"); if (File.Exists(f)) return int.TryParse(Regex.Match(File.ReadAllText(f), "\"StateFlags\"\\s+\"(\\d+)\"").Groups[1].Value, out var s) && (s & 4) != 0 && (s & 1024) == 0; }
            catch { }
        return false;
    }

    List<(int Id, Download D)> SteamDownloads()
    {
        var list = new List<(int, Download)>();
        foreach (var lib in Steam.Libraries())
        {
            var d = Path.Combine(lib, "downloading"); if (!Directory.Exists(d)) continue;
            foreach (var sub in Directory.EnumerateDirectories(d))
            {
                if (!int.TryParse(Path.GetFileName(sub), out var id)) continue;
                if (!names.TryGetValue(id, out var g)) names[id] = g = Steam.Find(id);
                var (done, total, bps) = SteamLog.Progress(id);
                if (total > 0) list.Add((id, new Download("steam" + id, g?.Name ?? $"Steam {id}", "Steam", done, total, bps)));
            }
        }
        return list;
    }
}

/// Steam 沒有公開下載進度；從它的 content_log 讀「總量」與「目前速率」推算，所以介面上會寫「約」。
public static class SteamLog
{
    public static (long Done, long Total, double Bps) Progress(int id)
    {
        try
        {
            using var fs = new FileStream(Path.Combine(Steam.Root, @"logs\content_log.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            fs.Seek(-Math.Min(fs.Length, 200_000), SeekOrigin.End);
            return Parse(new StreamReader(fs).ReadToEnd(), id, DateTime.Now);
        }
        catch { return default; }
    }

    public static (long Done, long Total, double Bps) Parse(string text, int id, DateTime now)
    {
        double done = 0, bps = 0; long total = 0; DateTime at = default; bool on = false;
        foreach (var line in text.Split('\n'))
        {
            if (line.Length < 22 || !DateTime.TryParseExact(line.AsSpan(1, 19), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) continue;
            var m = Regex.Match(line, $@"AppID {id} update started : download (\d+)/(\d+)");
            if (m.Success) { done = long.Parse(m.Groups[1].Value); total = long.Parse(m.Groups[2].Value); bps = 0; at = t; on = true; continue; }
            if (!on) continue;
            if (line.Contains($"AppID {id} ") && (line.Contains("starting commit") || line.Contains("finished update") || line.Contains("update canceled"))) { on = false; total = 0; continue; }
            var r = Regex.Match(line, @"Current download rate: ([\d.]+) Mbps");
            if (!r.Success) continue;
            var rate = double.Parse(r.Groups[1].Value, CultureInfo.InvariantCulture) * 125000;
            // 這一段的速率寫在段落結尾；第一筆用自己，其餘取前後平均
            done += (bps == 0 ? rate : (bps + rate) / 2) * (t - at).TotalSeconds; bps = rate; at = t;
        }
        if (!on || total == 0) return default;
        done += bps * Math.Max(0, (now - at).TotalSeconds);
        return ((long)Math.Min(done, total * 0.99), total, bps);
    }
}
