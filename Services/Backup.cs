using System.IO.Compression;
using System.Text.Json;

namespace DynamicIsland.Services;

/// 整份設定存成一個檔案，換電腦或弄壞時可以還原。線上 AI 的金鑰不會放進去。
public static class Backup
{
    sealed class Card { public string What { get; set; } = ""; public int Version { get; set; } = 1; public DateTime At { get; set; } }
    public sealed class Pack
    {
        public DateTime At; public required Settings Settings; public SortedDictionary<string, Day> Days = new(); public List<Outage> Outages = []; public string? Notes; internal List<(string Folder, string Name, byte[] Data)> Files = [];
        public string Tell => string.Join("、", new[] { (Settings.Todos.Count, "個待辦"), (Settings.Reminders.Count, "個提醒"), (Settings.Shortcuts.Count, "個捷徑"), (Settings.Macros.Count, "個按鈕"), (Settings.Scenes.Count, "個情境"), (Settings.Styles.Count, "個自己的風格"), (Settings.WebSongs.Count, "首網頁歌曲") }.Where(x => x.Item1 > 0).Select(x => $"{x.Item1} {x.Item2}"));
    }
    const string Mark = "DynamicIsland backup", CardName = "backup.json"; const long MaxFile = 200_000_000, MaxPart = 40_000_000, MaxAll = 400_000_000;
    static readonly string[] Folders = ["backgrounds", "sounds"];
    public static string Kept => Path.Combine(Settings.Dir, "備份");

    /// dir＝設定放在哪個資料夾；notes＝筆記檔。
    public static void Save(string file, Settings cfg, StatsService stats, NetLog net, string dir, string notes)
    {
        var tmp = file + ".tmp";
        try
        {
            using (var z = new ZipArchive(File.Create(tmp), ZipArchiveMode.Create))
            {
                void Text(string name, string s) { using var w = new StreamWriter(z.CreateEntry(name).Open(), new System.Text.UTF8Encoding(false)); w.Write(s); }
                Text(CardName, JsonSerializer.Serialize(new Card { What = Mark, At = DateTime.Now }, Settings.Json));
                var copy = Settings.Parse(JsonSerializer.Serialize(cfg, Settings.Json)); copy.OnlineKey = ""; Text("settings.json", JsonSerializer.Serialize(copy, Settings.Json));
                Text("stats.json", JsonSerializer.Serialize(stats.Days, Settings.Json)); Text("netlog.json", JsonSerializer.Serialize(net.All(), Settings.Json));
                if (File.Exists(notes)) z.CreateEntryFromFile(notes, "notes.txt");
                foreach (var d in Folders) if (Directory.Exists(Path.Combine(dir, d))) foreach (var f in Directory.GetFiles(Path.Combine(dir, d))) if (Ours(d, Path.GetFileName(f)) && new FileInfo(f).Length < MaxPart) z.CreateEntryFromFile(f, d + "/" + Path.GetFileName(f), CompressionLevel.Fastest);
            }
            File.Move(tmp, file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { try { File.Delete(tmp); } catch { } Log.Write("備份", e); throw new FileToolException("備份存不進去，換個資料夾試試"); }
    }

    /// 只收自己認得的檔案，路徑奇怪的一律不要。
    static bool Ours(string folder, string name) => folder == "backgrounds" ? Pictures.IsOurs(name) : folder == "sounds" && name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.Length < 60;

    /// 先整份讀進來確認沒問題，這時還不會改到任何東西。
    public static Pack Open(string file)
    {
        try
        {
            if (new FileInfo(file).Length > MaxFile) throw new FileToolException("這個檔案太大，不像是動態島的備份"); long all = 0;
            using var z = ZipFile.OpenRead(file);
            byte[]? Raw(ZipArchiveEntry? e)
            {
                if (e == null) return null; if (e.Length > MaxPart || (all += e.Length) > MaxAll) throw new FileToolException("這個備份的內容太大，不像是動態島存的");
                using var s = e.Open(); using var m = new MemoryStream(); var b = new byte[81920]; int n; while ((n = s.Read(b)) > 0) { if (m.Length + n > MaxPart) throw new FileToolException("這個備份的內容太大，不像是動態島存的"); m.Write(b, 0, n); } return m.ToArray(); // 檔頭寫的大小不一定是真的
            }
            string? Text(string name) => Raw(z.GetEntry(name)) is { } b ? new StreamReader(new MemoryStream(b)).ReadToEnd() : null;
            if (Text(CardName) is not { } c || JsonSerializer.Deserialize<Card>(c, Settings.Json) is not { What: Mark } card || Text("settings.json") is not { } set) throw new FileToolException("這不是動態島的備份檔");
            var p = new Pack { At = card.At, Settings = Settings.Parse(set), Notes = Text("notes.txt") };
            if (Text("stats.json") is { } st) p.Days = JsonSerializer.Deserialize<SortedDictionary<string, Day>>(st, Settings.Json) ?? new(); if (Text("netlog.json") is { } nl) p.Outages = JsonSerializer.Deserialize<List<Outage>>(nl, Settings.Json) ?? [];
            if (p.Days.Values.Any(d => d?.Games == null) || p.Outages.Any(o => o == null)) throw new FileToolException("這個備份壞掉了，沒有動到你現在的設定");
            foreach (var e in z.Entries) if (e.FullName.Split('/') is [var d, var n] && Folders.Contains(d) && Ours(d, n) && Raw(e) is { } b) p.Files.Add((d, n, b));
            return p;
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or NotSupportedException or ArgumentException) { throw new FileToolException("這個檔案壞掉了，或不是動態島的備份檔"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new FileToolException("這個檔案打不開"); }
    }

    /// 換成備份裡的。先把現在的存一份，存不進去就不做。回傳那一份在哪裡。
    public static string Restore(Pack p, Settings cfg, StatsService stats, NetLog net, string dir, string notes)
    {
        string kept = Path.Combine(dir, "備份"); try { Directory.CreateDirectory(kept); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new FileToolException("沒辦法先把現在的設定存一份，所以沒有還原"); }
        string now = Path.Combine(kept, $"還原前 {DateTime.Now:yyyy-MM-dd HHmmss}.zip"); Save(now, cfg, stats, net, dir, notes);
        try
        {
            foreach (var (d, n, b) in p.Files) { Directory.CreateDirectory(Path.Combine(dir, d)); File.WriteAllBytes(Path.Combine(dir, d, n), b); }
            if (p.Notes is { } t && (!File.Exists(notes) || File.ReadAllText(notes) != t)) { File.WriteAllText(notes + ".tmp", t, new System.Text.UTF8Encoding(true)); File.Move(notes + ".tmp", notes, true); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("還原", e); throw new FileToolException("有檔案寫不進去，設定沒有換掉"); }
        cfg.Take(p.Settings); stats.Take(p.Days); net.Take(p.Outages);
        try { foreach (var old in Directory.GetFiles(kept, "還原前 *.zip").Order(StringComparer.Ordinal).SkipLast(5)) File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return now;
    }
}
