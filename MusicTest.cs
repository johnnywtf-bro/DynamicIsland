using System.IO.Compression;
using DynamicIsland.Services;

namespace DynamicIsland;

/// DynamicIsland.exe --selftest-music 報告.txt：播放來源、本機放歌（靜音）、備份還原。只在編譯資料夾裡跑。
static class MusicTest
{
    sealed class FakeDeck(string id) : IDeck
    {
        public string Id => id; public string Name => id; public event Action<IDeck, bool>? Changed; public volatile bool Playing, Dead, Closed; public string Song = id + " 的歌"; public TimeSpan At; public volatile bool Stale, Refuse; public int Used;
        public void Ring(bool names) => Changed?.Invoke(this, names);
        public async Task<Track?> Read(Track? old, bool names) { if (Closed) Interlocked.Increment(ref Used); await Task.Yield(); if (Dead) throw new NullReferenceException("假裝程式剛好關掉"); return new(Song, "", Playing, null, Stale ? TimeSpan.Zero : At, TimeSpan.FromSeconds(200), DateTimeOffset.Now, true); }
        public Task<bool> Toggle() { Playing = !Playing; Ring(false); return Task.FromResult(true); } public Task<bool> Pause() { Playing = false; Ring(false); return Task.FromResult(true); }
        public Task<bool> Next() => Task.FromResult(true); public Task<bool> Previous() => Task.FromResult(true); public Task<bool> Seek(TimeSpan to) { if (!Refuse) At = to; return Task.FromResult(!Refuse); } public void Close() => Closed = true;
    }

    public static int Run(string file)
    {
        if (!Environment.ProcessPath!.Contains("DynamicIsland-build")) { File.WriteAllText(file, "只能在編譯資料夾裡測"); return 9; }
        var o = new List<string>(); int bad = 0; void Check(string n, bool ok, string info = "") { lock (o) { if (!ok) bad++; o.Add($"{(ok ? "通過" : "失敗")} {n} {info}"); } }
        async Task Part(string name, Func<Task> go) { try { await go(); } catch (Exception e) { Check(name, false, e.ToString()); } }
        async Task<bool> Until(Func<bool> f, int ms = 4000) { for (int i = 0; i < ms / 25 && !f(); i++) await Task.Delay(25); return f(); }
        SongPlayer.Silent = SongPlayer.Hidden = true; var dir = Directory.CreateTempSubdirectory("island-music").FullName;
        Task.WhenAll(Task.Run(() => Part("來源", Sources)), Task.Run(() => Part("放歌", Songs)), Task.Run(() => Part("備份", Backups))).Wait();
        try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        File.WriteAllLines(file, o); return bad;

        async Task Sources()
        {
            var a = new FakeDeck("A") { Playing = true }; var b = new FakeDeck("B"); IDeck[] now = [a, b]; string main = "A"; var m = new MediaService(() => (now, main)); int changed = 0; m.Changed += _ => Interlocked.Increment(ref changed); await m.Start();
            Check("列出兩個來源", m.Sources is [{ Id: "A", On: true, Playing: true }, { Id: "B", On: false }] && m.Current?.Title == "A 的歌"); await m.Pick("B"); Check("改控制另一個", m.Current?.Title == "B 的歌" && m.Sources[1].On); await m.Toggle(); Check("按鈕控制選的那個", b.Playing && a.Playing);
            now = [a]; await m.Rebuild(); Check("選的關掉就回到原本的", m.Current?.Title == "A 的歌" && m.Sources.Count == 1 && b.Closed); a.Playing = false; var c = new FakeDeck("C") { Playing = true }; now = [a, c]; await m.Rebuild(); Check("優先顯示正在出聲的", m.Current?.Title == "C 的歌");
            // 跳位置
            c.Stale = true; bool ok = await m.Seek(TimeSpan.FromSeconds(120)); c.Ring(false); await Task.Delay(150); Check("跳過去，程式晚一點才更新也不會彈回去", ok && Math.Abs(m.Current!.Now.TotalSeconds - 120) < 1, $"{m.Current?.Now.TotalSeconds:0.0}"); c.Stale = false; await Task.Delay(2000); Check("之後照程式回報的", Math.Abs(m.Current!.Position.TotalSeconds - 120) < 1);
            c.Refuse = true; Check("程式不給跳就改回來", !await m.Seek(TimeSpan.FromSeconds(10)) && await Until(() => m.Current!.Position.TotalSeconds > 100)); c.Refuse = false; await m.Seek(TimeSpan.FromSeconds(999)); Check("超過結尾就停在結尾", c.At.TotalSeconds == 200);
            c.Playing = false; c.Ring(false); await Task.Delay(100); Check("都暫停時還是控制剛剛那個", m.Current?.Title == "C 的歌"); c.Dead = true; await m.Rebuild(); Check("一個程式出錯不影響其他的", m.Sources is [{ Id: "A" }] && m.Current?.Title == "A 的歌");
            // 一邊換來源、一邊狂發通知，模擬 12/25 那次撞在一起
            var all = Enumerable.Range(0, 6).Select(i => new FakeDeck("D" + i) { Playing = i % 2 == 0 }).ToArray(); now = [.. all]; var end = DateTime.UtcNow.AddSeconds(3); int rings = 0;
            await Task.WhenAll(Enumerable.Range(0, 6).Select(n => Task.Run(async () => { var r = new Random(n); while (DateTime.UtcNow < end) { if (n < 2) { now = [.. Enumerable.Range(0, 6).Where(_ => r.Next(3) > 0).Select(i => { var d = new FakeDeck("D" + i) { Playing = r.Next(2) == 0, Dead = r.Next(5) == 0 }; all[i] = d; return d; })]; main = "D" + r.Next(6); _ = m.Rebuild(); } else all[r.Next(6)].Ring(r.Next(2) == 0); Interlocked.Increment(ref rings); if (rings % 40 == 0) await Task.Delay(1); } })));
            now = [new FakeDeck("Z") { Playing = true }]; await m.Rebuild(); bool calm = await Until(() => m.Current?.Title == "Z 的歌" && m.Sources.Count == 1, 15000); Check("同時換來源和收通知都不會亂掉", calm, $"{rings} 次"); Check("沒有再出現切換錯誤", !File.Exists(Log.FilePath) || !File.ReadLines(Log.FilePath).Any(l => l.Contains("切換播放來源") && DateTime.TryParseExact(l.AsSpan(0, Math.Min(14, l.Length)), "MM-dd HH:mm:ss", null, System.Globalization.DateTimeStyles.None, out var t) && (DateTime.Now - t).Duration() < TimeSpan.FromMinutes(1)));
            foreach (var (id, name) in new[] { ("Chrome", "Chrome"), ("MSEdge", "Edge"), ("308046B0AF4A39CB", "Firefox"), ("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify"), ("foo.exe", "foo"), ("com.github.th-ch.youtube-music", "YouTube Music"), ("com.bilibili.bilibiliPC", "哔哩哔哩"), (@"C:\a\b.exe", "b"), ("", "其他程式") }) Check("來源名稱 " + id, AppDeck.NameOf(id) == name, AppDeck.NameOf(id));
        }

        async Task Songs()
        {
            var tunes = Path.Combine(dir, "歌"); Directory.CreateDirectory(tunes); string Wav(string name, double seconds) { int n = (int)(8000 * seconds); var f = Path.Combine(tunes, name); using var w = new BinaryWriter(File.Create(f)); w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(8000); w.Write(16000); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2); w.Write(new byte[n * 2]); return f; }
            string a = Wav("甲 歌.wav", 30), b = Wav("乙.wav", 1.2), c = Wav("丙.wav", 30), x = Path.Combine(tunes, "壞掉.mp3"); File.WriteAllText(x, "這不是聲音"); File.WriteAllText(Path.Combine(tunes, "x.txt"), "");
            var other = new FakeDeck("網頁") { Playing = true }; var m = new MediaService(() => ([other], "網頁")); await m.Start(); var failed = new List<string>(); m.Songs.Failed += failed.Add; double Now() => m.Current?.Now.TotalSeconds ?? -1;
            var w0 = System.Diagnostics.Stopwatch.StartNew(); await m.PlaySongs([a, b, c], 0); Check("放本機的歌", await Until(() => m.Current is { Title: "甲 歌", Playing: true, CanSeek: true } && Now() > .2, 10000), $"{w0.ElapsedMilliseconds}ms {m.Current}"); Check("網頁那邊先暫停", !other.Playing); Check("長度", Math.Abs(m.Current!.Length.TotalSeconds - 30) < .5);
            await m.Seek(TimeSpan.FromSeconds(20)); await Task.Delay(500); Check("真的跳到 20 秒", Now() is > 19.5 and < 23, $"{Now():0.0}"); await m.Toggle(); Check("暫停", await Until(() => m.Current is { Playing: false })); double p = Now(); await Task.Delay(300); Check("暫停後不會往前跑", Math.Abs(Now() - p) < .05); await m.Toggle(); Check("繼續", await Until(() => m.Current is { Playing: true }));
            await m.Previous(); Check("超過三秒按上一首＝回到開頭", await Until(() => m.Current?.Title == "甲 歌" && Now() < 3), $"{Now():0.0}"); await m.Next(); Check("下一首", await Until(() => m.Current?.Title == "乙")); Check("放完自動換下一首", await Until(() => m.Current?.Title == "丙" && Now() > .1, 8000)); await m.Previous(); Check("上一首", await Until(() => m.Current?.Title == "乙"));
            await m.PlaySongs([x, b], 0); Check("壞掉的跳過", await Until(() => m.Current is { Title: "乙", Playing: true }, 8000) && failed.Contains("壞掉"), string.Join(",", failed)); Check("最後一首放完就停", await Until(() => m.Current is { Title: "乙", Playing: false } t && t.Position >= t.Length - TimeSpan.FromSeconds(.1), 8000), m.Current?.ToString() ?? "");
            await m.Toggle(); Check("放完再按播放會重放", await Until(() => m.Current is { Playing: true })); for (int i = 0; i < 12; i++) _ = m.PlaySongs([a, b, c], i % 3); Check("連點好幾首，停在最後點的", await Until(() => m.Songs.Path == c && m.Current is { Title: "丙", Playing: true }, 8000), m.Songs.Path); await Task.Delay(400); Check("不會被前面點的蓋掉", m.Songs.Path == c);
            await m.PlaySongs([Path.Combine(dir, "沒有.mp3")], 0); Check("檔案不見了就收掉，回到網頁", await Until(() => !m.Songs.Loaded && m.Current?.Title == "網頁 的歌"), m.Current?.ToString() ?? "");
            var found = SongBook.Scan([tunes, tunes]); Check("找歌只列聲音檔", found.Count == 4 && found.All(s => !s.Path.EndsWith(".txt")), found.Count.ToString()); Check("找歌名", SongBook.Find(found, "甲") is [{ Name: "甲 歌" }]); var w = System.Diagnostics.Stopwatch.StartNew(); var mine = SongBook.Scan(SongBook.Folders(new())); lock (o) o.Add($"資訊 這台電腦有 {mine.Count} 首，花 {w.ElapsedMilliseconds}ms");
            // 真的歌：標籤、封面（一樣靜音）
            if (mine.Count > 0) { await m.PlaySongs([mine[0].Path], 0); Check("真的歌放得出來", await Until(() => m.Current is { Playing: true } && Now() > .2, 10000), $"歌名 {(m.Current?.Title.Length > 0 ? "有" : "無")} 歌手 {(m.Current?.Artist.Length > 0 ? "有" : "無")} 封面 {m.Current?.Cover?.Length ?? 0}"); double half = m.Current!.Length.TotalSeconds / 2; await m.Seek(TimeSpan.FromSeconds(half)); await Task.Delay(600); Check("真的歌跳到一半", Math.Abs(Now() - half) < 4, $"{Now():0.0}/{half:0.0}"); } m.Songs.Stop();
            if (Environment.GetEnvironmentVariable("DI_SEEN") == "1") { SongPlayer.Hidden = false; await m.PlaySongs([a], 0); await Until(() => m.Songs.Loaded); await Task.Delay(1200); var all = (await Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).GetSessions().Select(s => s.SourceAppUserModelId).ToArray(); Check("Windows 看得到，而且認得出是自己", all.Any(SongPlayer.IsMine), string.Join(" | ", all)); m.Songs.Stop(); SongPlayer.Hidden = true; string y = await SongBook.NameOf("https://www.youtube.com/watch?v=dQw4w9WgXcQ"), e = await SongBook.NameOf("https://example.com/"); Check("問得到網頁名稱", y != "" && !y.Contains("watch") && e == "Example Domain", y + " | " + e); }
            Check("網頁名稱", SongBook.Title("<html><title> 甲 &amp;\n 乙 </title>") == "甲 & 乙" && SongBook.Title("<title>x</title><meta property=\"og:title\" content=\"歌 &#39;1&#39;\">") == "歌 '1'" && SongBook.Title("沒有") == "");
        }

        async Task Backups()
        {
            await Task.Yield(); var home = Path.Combine(dir, "home"); Directory.CreateDirectory(Path.Combine(home, "sounds")); Directory.CreateDirectory(Path.Combine(home, "backgrounds")); File.WriteAllBytes(Path.Combine(home, "sounds", "鈴.wav"), [1, 2, 3]); File.WriteAllBytes(Path.Combine(home, "backgrounds", "0123456789abcdef.jpg"), [4]); File.WriteAllText(Path.Combine(home, "backgrounds", "別的.txt"), "x"); var notes = Path.Combine(home, "筆記.txt"); File.WriteAllText(notes, "舊筆記");
            var cfg = new Settings { City = "臺北", OnlineKey = "秘密", Todos = [new() { Text = "交作業" }], WebSongs = [new() { Name = "歌", Url = "https://example.com/a" }], HiddenTabs = [Tab.Game] }; var stats = new StatsService(); stats.Add(DateTime.Today, "遊戲", true, 12); var net = new NetLog(false); net.Items.Add(new() { Start = DateTime.Today, End = DateTime.Now, Cause = Health.Router }); var f = Path.Combine(dir, "備份.zip"); Settings.ReadOnly = true; // 不要寫到編譯資料夾
            Backup.Save(f, cfg, stats, net, home, notes); using (var z = ZipFile.OpenRead(f)) { var names = z.Entries.Select(e => e.FullName).ToArray(); Check("備份裡有該有的", names.Contains("sounds/鈴.wav") && names.Contains("backgrounds/0123456789abcdef.jpg") && names.Contains("notes.txt") && !names.Any(n => n.Contains("別的")), string.Join(" ", names)); using var r = new StreamReader(z.GetEntry("settings.json")!.Open()); Check("金鑰沒有放進去", !r.ReadToEnd().Contains("秘密") && cfg.OnlineKey == "秘密"); }
            var other = Path.Combine(dir, "other"); Directory.CreateDirectory(other); var n2 = Path.Combine(other, "筆記.txt"); File.WriteAllText(n2, "新電腦的筆記"); var c2 = new Settings { City = "高雄", OnlineKey = "新的金鑰", Todos = [new() { Text = "別弄丟" }] }; var s2 = new StatsService(); var e2 = new NetLog(false); var p = Backup.Open(f); Check("還沒還原前不會動到", c2.City == "高雄" && p.Tell.Contains("1 個待辦")); var kept = Backup.Restore(p, c2, s2, e2, other, n2);
            Check("還原", c2.City == "臺北" && c2.Todos is [{ Text: "交作業" }] && c2.WebSongs.Count == 1 && c2.HiddenTabs is [Tab.Game] && s2.Focus(1) == 12 && e2.All().Count == 1 && File.ReadAllText(n2) == "舊筆記" && File.Exists(Path.Combine(other, "sounds", "鈴.wav"))); Check("這台的金鑰留著", c2.OnlineKey == "新的金鑰"); var back = Backup.Open(kept); Check("還原前那份可以換回來", back.Settings.City == "高雄" && back.Settings.Todos[0].Text == "別弄丟" && back.Notes == "新電腦的筆記");
            string Say(Action<ZipArchive> make) { var g = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".zip"); using (var z = ZipFile.Open(g, ZipArchiveMode.Create)) make(z); try { var q = Backup.Open(g); return "開得起來 " + q.Files.Count; } catch (FileToolException e) { return e.Message; } } void Put(ZipArchive z, string n, string s) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write(s); } const string card = "{\"What\":\"DynamicIsland backup\"}";
            Check("別的壓縮檔不收", Say(z => Put(z, "a.txt", "x")).Contains("不是動態島")); Check("壞掉的設定不收", Say(z => { Put(z, "backup.json", card); Put(z, "settings.json", "{{{"); }).Contains("壞掉")); Check("奇怪的路徑不收", Say(z => { Put(z, "backup.json", card); Put(z, "settings.json", "{}"); Put(z, "sounds/../../evil.wav", "x"); Put(z, "../evil.wav", "x"); Put(z, @"sounds/..\evil.wav", "x"); Put(z, "sounds/a.exe", "x"); }) == "開得起來 0"); Check("空統計不收", Say(z => { Put(z, "backup.json", card); Put(z, "settings.json", "{}"); Put(z, "stats.json", "{\"2026-01-01\":null}"); }).Contains("壞掉"));
            File.WriteAllText(Path.Combine(dir, "亂.zip"), "亂寫"); string junk = ""; try { Backup.Open(Path.Combine(dir, "亂.zip")); } catch (FileToolException e) { junk = e.Message; } Check("亂寫的檔案", junk != "", junk); var gone = c2.City; string no = ""; try { File.WriteAllText(Path.Combine(dir, "檔案"), ""); Backup.Restore(p, c2, s2, e2, Path.Combine(dir, "檔案"), n2); } catch (FileToolException e) { no = e.Message; } Check("留不了原本的就不還原", no.Contains("沒有還原"), no);
            // 設定檔壞掉：用上次好的
            Settings.ReadOnly = false; var here = Path.GetDirectoryName(Environment.ProcessPath)!; var set = Path.Combine(here, "settings.json"); foreach (var x in new[] { set, set + ".good", set + ".bad" }) File.Delete(x); File.WriteAllText(set, "{\"City\":\"花蓮\",\"SongFolders\":[]}"); Check("正常讀", Settings.Load().City == "花蓮" && !Settings.Recovered); File.WriteAllBytes(set, new byte[500]); Check("壞掉就用上次好的", Settings.Load().City == "花蓮" && Settings.Recovered); Settings.Recovered = false; File.Delete(set); Check("沒有設定檔＝全新的", Settings.Load().City == "" && !Settings.Recovered);
            foreach (var x in new[] { set, set + ".good", set + ".bad" }) File.Delete(x); Check("舊版藏起音樂的，選歌也藏", Settings.Parse("{\"HiddenTabs\":[\"Music\"]}").HiddenTabs.Contains(Tab.Songs) && !Settings.Parse("{\"HiddenTabs\":[\"Music\"],\"SongFolders\":[]}").HiddenTabs.Contains(Tab.Songs)); Check("奇怪的網址會拿掉", Settings.Parse("{\"WebSongs\":[{\"Url\":\"file:///c:/x\"},null,{\"Url\":\"https://a.com\"}]}").WebSongs.Count == 1);
        }
    }
}
