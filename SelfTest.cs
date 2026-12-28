using System.Diagnostics;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

/// DynamicIsland.exe --selftest 報告.txt [愛心圖資料夾由環境變數 MC_ICONS 指定]
static class SelfTest
{
    public static int Run(string file)
    {
        var o = new List<string>(); int bad = 0;
        void Check(string name, bool ok, string info = "") { if (!ok) bad++; o.Add($"{(ok ? "通過" : "失敗")} {name} {info}"); }
        Task.Run(async () =>
        {
            var cfg = new Settings(); using var cts = new CancellationTokenSource();
            var s = new SystemMonitor(cfg) { Active = true }; s.Start(cts.Token); await Task.Delay(5500); cts.Cancel();
            Check("CPU", s.Cpu is > 0 and <= 100, $"{s.Cpu:0.0}%"); Check("RAM", s.RamTotalGb > 1, $"{s.RamUsedGb:0.0}/{s.RamTotalGb:0.0}GB");
            Check("GPU", s.Gpu >= 0, $"{s.Gpu:0.0}% 溫度 {s.GpuTemp} 休眠 {s.GpuAsleep}"); Check("Ping", s.PingMs >= 0, $"{s.PingMs}ms 掉包 {s.LossPercent}%"); Check("網速", s.DownBps >= 0, $"{s.DownBps:0} / {s.UpBps:0} B/s");
            var m = new MediaService(); await m.Start(); await Task.Delay(800); o.Add($"資訊 媒體 {(m.Current == null ? "無" : "有，播放中=" + m.Current.Playing + " 封面=" + (m.Current.Cover != null))}");
            var g = Steam.Recent(3); Check("Steam 遊戲", g.Count > 0 != Settings.Bare, string.Join(" | ", g.Select(x => x.Name + (x.Art != null ? "（有封面）" : "（無封面）"))));
            Check("下載資料夾", Directory.Exists(DownloadService.Folder()));

            const string log = "[2026-12-24 01:14:12] AppID 9 update started : download 0/789742704, store 0/0\n[2026-12-24 01:14:24] Current download rate: 80.000 Mbps\n[2026-12-24 01:14:44] Current download rate: 80.000 Mbps\n";
            var p = SteamLog.Parse(log, 9, new DateTime(2026, 12, 24, 1, 14, 54)); Check("Steam 進度推算", p is { Total: 789742704, Done: 420_000_000, Bps: 10_000_000 }, p.ToString());
            Check("Steam 下載完成", SteamLog.Parse(log + "[2026-12-24 01:15:21] AppID 9 starting commit from\n", 9, DateTime.Now) == default);
            Hearts(Check);

            // ── 別人的電腦 ──
            double any = AnyGpu.Temperature(), nv = s.GpuTemp; Check("通用的 GPU 溫度", any > 0 && (Settings.Bare || nv < 0 || Math.Abs(any - nv) < 12), $"Windows 介面 {any}，NVIDIA {nv}");
            var ro = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32"); Check("不能寫的資料夾會換地方存", Settings.PickDir(ro).EndsWith(@"Roaming\DynamicIsland") && Settings.PickDir(Path.GetTempPath()) == Path.GetTempPath());
            Check("金鑰加密", AiService.Unlock(AiService.Lock("test-key-123")) == "test-key-123" && !AiService.Lock("test-key-123").Contains("test") && AiService.Unlock("亂碼") == "");
            try { await foreach (var _ in new AiService(new Settings { OnlineAi = true, OnlineModel = "x", OnlineUrl = "http://example.com/v1" }).Ask("hi", "", false, default)) { } Check("金鑰不走明碼", false); } catch (InvalidOperationException e) { Check("金鑰不走明碼", e.Message.Contains("https"), e.Message); }

            Check("翻譯方向", AiService.Translator("今日はとても寒い") == AiService.ToChinese && AiService.Translator("影像處理 homework 週五交") == AiService.ToEnglish && AiService.Translator("Hello 世界, this is a long sentence") == AiService.ToChinese);

            // ── 音量、斷線、搜尋、剪貼簿、專注 ──
            var au = Audio.Apps(); foreach (var x in au) Audio.SetApp(x.Key, x.Volume, x.Muted); var au2 = Audio.Apps(); Check("各程式音量", au.Count > 0 && au2.Where(x => au.Any(y => y.Key == x.Key)).All(x => Math.Abs(x.Volume - au.First(y => y.Key == x.Key).Volume) < 1.5), string.Join(" | ", au.Select(x => $"{x.Name} {x.Volume}%{(x.Muted ? " 靜音" : "")}{(x.Playing ? " 播放中" : "")}")));
            var nl = new NetLog(false) { Host = "game" }; var t0 = new DateTime(2026, 12, 24, 10, 0, 0); void Net(double sec, Health h) => nl.Step(t0.AddSeconds(sec), h); var say2 = new List<string>(); nl.Changed += (x, down) => say2.Add($"{(down ? "斷" : "通")}{x.Cause}{x.Length.TotalSeconds:0}");
            Net(0, Health.Ok); Net(8, Health.Line); Net(10, Health.Ok); Net(18, Health.Router); Net(20, Health.Router); Net(22, Health.Router); Net(30, Health.Router); Net(32, Health.Ok); Check("掉一次不算、連續才算斷線", string.Join(",", say2) == "斷Router4,通Router14", string.Join(",", say2));
            say2.Clear(); Net(40, Health.Line); Net(44, Health.Line); Net(5000, Health.Adapter); Net(5010, Health.Adapter); Net(5030, Health.Ok); Net(5038, Health.Server); Net(5042, Health.Server); Net(5044, Health.Line); Net(5048, Health.Line); Check("睡眠不算斷線、伺服器分開記", string.Join(",", say2) == "斷Line4,通Line4,斷Server4,通Server6,斷Line4" && nl.Items.Count == 4, string.Join(",", say2));
            var pr = new NetProbe(); var h1 = await pr.Check("1.1.1.1", true); var h2 = await pr.Check("192.0.2.1", false); Check("有網路時不誤報", h1 == Health.Ok && h2 == Health.Ok, $"路由器 {await pr.Router()}ms");

            foreach (var (q, want) in new[] { ("1+2*3", "7"), ("(1+2)×3÷2", "4.5"), ("0.1+0.2", "0.3"), ("2^10", "1024"), ("200*15%", "30"), ("100+10%", "110"), ("100-10%", "90"), ("10%3", "1"), ("sqrt(144)", "12"), ("根號2*根號2", "2"), ("sin(30)", "0.5"), ("-2^2", "-4"), ("1,234+1", "1235"), ("１２＋３＝", "15"), ("tan(90)", ""), ("1/0", ""), ("2026", ""), ("7-zip", ""), ("c++", ""), ("3*", ""), ("2026-12-24", "1990") })
            { var v = Calc.Eval(q); Check("算 " + q, (v == null ? "" : Calc.Num(v.Value.Value).Replace(",", "")) == want, v?.Value.ToString() ?? "看不懂"); }
            foreach (var (q, want) in new[] { ("10公里換英里", "6.21371 英里"), ("5 kg to lb", "11.0231 磅"), ("30坪", "99.1736 平方公尺"), ("100f to c", "37.7778 °C"), ("攝氏 5", ""), ("36.5 攝氏", "97.7 °F"), ("90 min", "1.5 小時"), ("6 ft in cm", "182.88 公分"), ("2台斤是幾公克", "1,200 公克"), ("1.5gb", "1,536 MB"), ("5 km to kg", ""), ("3 apples", ""), ("100 km/h", "27.7778 公尺／秒") })
            { var v = Calc.Convert(q); Check("換 " + q, (v.Count == 0 ? "" : v[0].Value) == want, string.Join(" | ", v)); }
            Check("比對名稱", SearchService.Score("vsc", "Visual Studio Code") == 55 && SearchService.Score("code", "Visual Studio Code") == 75 && SearchService.Score("記事", "記事本") == 90 && SearchService.Score("studio visual", "Visual Studio Code") == 75 && SearchService.Score("xyz", "記事本") == 0);
            Check("搜尋字串不會變成指令", SearchService.Sql("a' OR 1=1 --") .Contains("a''") && SearchService.Sql("50%_[x]").Contains("50[%][_][[]x]"));
            var se = new SearchService(new Settings()); var sw = Stopwatch.StartNew(); await se.Warm(); long warm = sw.ElapsedMilliseconds; var np = se.Quick("notepad"); Check("找程式", se.AppCount > 20 && np.Count > 0 && SearchService.Icon(np[0]) != null, $"{se.AppCount} 個，{warm}ms，{string.Join(" | ", np.Select(x => x.Title))}");
            var doc = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); var some = Directory.EnumerateFileSystemEntries(doc).Select(Path.GetFileName).FirstOrDefault(x => !x!.EndsWith(".lnk") && x != "desktop.ini" && x.Length > 2); sw.Restart(); var fs = some == null ? [] : se.Files(Path.GetFileNameWithoutExtension(some)); Check("找檔案", some == null || fs.Any(x => x.Title == some), $"{sw.ElapsedMilliseconds}ms 用索引={se.IndexWorks}，{fs.Count} 筆"); Check("找不到就是空的", se.Files("qqzzxx不存在的檔案").Count == 0);

            Check("剪貼簿分類", ClipKind.Of("https://example.com/a?b=1") == ClipSort.Url && ClipKind.Of("www.example.com") == ClipSort.Url && ClipKind.Of("file:///C:/x") == ClipSort.Plain && ClipKind.Of("javascript:alert(1)") == ClipSort.Plain && ClipKind.Of("#5AC8FA") == ClipSort.Color && ClipKind.Of("#fa0") == ClipSort.Color && ClipKind.Of("#123") == ClipSort.Plain && ClipKind.Of("rgb(1, 2, 3)") == ClipSort.Color && ClipKind.Of("rgb(1,2,999)") == ClipSort.Plain
                && ClipKind.Of("C:\\Windows") == ClipSort.Path && ClipKind.Of("The cat sleeps on the chair.") == ClipSort.Foreign && ClipKind.Of("今日はとても寒いです") == ClipSort.Foreign && ClipKind.Of("int main() { return 0; } // hello there my friend") == ClipSort.Plain && ClipKind.Of("今天去買牛奶 milk") == ClipSort.Plain && ClipKind.Of("git commit -m fix bug now") == ClipSort.Foreign == false);
            var fo = new Settings { FocusApps = ["LeagueClient"] }; Check("專注偵測", FocusGuard.Find(fo, "chrome", "貓咪影片 - YouTube - Google Chrome", null) == "YouTube" && FocusGuard.Find(fo, "notepad", "YouTube 筆記", null) == null && FocusGuard.Find(fo, "chrome", "作業說明", null) == null && FocusGuard.Find(fo, "leagueclient", "", null) != null && FocusGuard.Find(fo, "x", "", "Dinkum") == "Dinkum");

            foreach (var (t, n, want) in new[] { ("1-3, 5", 9, "1 2 3 5"), ("第2頁到第4頁", 9, "2 3 4"), ("8-", 9, "8 9"), ("-2", 9, "1 2"), ("３、１", 9, "3 1"), ("3-1", 9, "3 2 1"), ("10", 9, ""), ("0", 9, ""), ("a", 9, ""), ("", 9, "") }) Check("看懂頁數「" + t + "」", string.Join(" ", FileTools.ParsePages(t, n).Pages.Select(p => p + 1)) == want, FileTools.ParsePages(t, n).Why);

            Stitch(Check); Hover(Check);

            // ── 截圖抓文字 ──
            o.Add("資訊 文字辨識語言 " + string.Join("、", ScreenText.Languages().Select(l => l.Name)));
            foreach (var (say, size) in new[] { ("影像處理的作業要在星期五以前交", 16), ("Image segmentation splits a picture into regions", 14) })
            {
                int[] ink = null!; int iw = 0, ih = 0; var th = new Thread(() =>
                {
                    var v = new System.Windows.Media.DrawingVisual(); var ft = new System.Windows.Media.FormattedText(say, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new("Microsoft JhengHei UI"), size, System.Windows.Media.Brushes.White, 1); iw = (int)ft.Width + 24; ih = (int)ft.Height + 16;
                    using (var dc = v.RenderOpen()) { dc.DrawRectangle(System.Windows.Media.Brushes.DarkSlateGray, null, new(0, 0, iw, ih)); dc.DrawText(ft, new(12, 8)); } var rt = new RenderTargetBitmap(iw, ih, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); rt.Render(v); ink = new int[iw * ih]; rt.CopyPixels(ink, iw * 4, 0);
                }); th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
                var got = await ScreenText.Read(ink, iw, ih, ""); int same = say.Where(c => c != ' ').Count(c => got.Contains(c)); Check("抓文字", same >= say.Count(c => c != ' ') * .85, got);
            }
            Check("框選換算像素", SnipWindow.ToPixels(new Rect(100, 50, 200, 100), 1000, 500, 2000, 1000) is { X: 200, Y: 100, Width: 400, Height: 200 } && SnipWindow.ToPixels(new Rect(5, 5, 2, 2), 1000, 500, 2000, 1000) == null);

            var sg = new StatsService(); sg.Add(DateTime.Today, "A", true, 30); sg.Add(DateTime.Today.AddDays(-6), "B", false, 50); sg.Add(DateTime.Today.AddDays(-7), "B", false, 999); Check("統計", sg.Play(1) == 30 && sg.Play(7) == 80 && sg.Focus(7) == 30 && sg.Top(7)[0].Name == "B" && sg.PlayDays()[0] == 50);

            var now = new DateTime(2026, 12, 24, 16, 0, 0); // 星期四
            foreach (var (say, text, at, rep) in new (string, string, string, Repeat)[]
            {
                ("明天下午三點 交作業", "交作業", "12-25 15:00", 0), ("每週三 9:10 影像處理", "影像處理", "12-30 09:10", Repeat.Weekly), ("20分鐘後關火", "關火", "12-24 16:20", 0), ("半小時後 開會", "開會", "12-24 16:30", 0),
                ("下週五交報告", "交報告", "01-01 09:00", 0), ("週五 10:00 考試", "考試", "12-25 10:00", 0), ("星期四早上八點上課", "上課", "12-31 08:00", 0), ("12/31 晚上11點半 跨年", "跨年", "12-31 23:30", 0),
                ("1月5日 期末考", "期末考", "01-05 09:00", 0), ("每天 22:30 睡覺", "睡覺", "12-24 22:30", Repeat.Daily), ("平日早上七點 起床", "起床", "12-25 07:00", Repeat.Weekdays), ("晚上8點 打Dinkum", "打Dinkum", "12-24 20:00", 0),
                ("提醒我後天中午十二點 吃飯", "吃飯", "12-26 12:00", 0), ("十五點四十五分 接電話", "接電話", "12-25 15:45", 0), ("買牛奶", "買牛奶", "12-24 17:00", 0), ("兩個小時後 收衣服", "收衣服", "12-24 18:00", 0), ("寫3分鐘演講稿", "寫3分鐘演講稿", "12-24 17:00", 0)
            }) { var r = WhenParser.Parse(say, now); Check("聽懂「" + say + "」", r.Text == text && r.At.ToString("MM-dd HH:mm") == at && r.Repeat == rep, $"→ {r.At:MM-dd HH:mm} {r.Repeat} [{r.Text}]"); }
            var rm = new Reminder { Text = "x", At = now.AddMinutes(30), Early = 10, Repeat = Repeat.Weekdays };
            Check("提醒流程", rm.Check(now) == null && rm.Check(now.AddMinutes(20)) == "還有 10 分鐘" && rm.Check(now.AddMinutes(21)) == null && rm.Check(now.AddMinutes(30)) == "時間到了" && rm.At == now.AddMinutes(30).AddDays(1) && rm.Check(now.AddDays(1).AddHours(9)) == null && rm.At.DayOfWeek == DayOfWeek.Monday, rm.At.ToString("MM-dd HH:mm"));
            var once = new Reminder { At = now }; Check("錯過的提醒會補", once.Check(now.AddHours(3))!.StartsWith("錯過") && once.Done && once.Check(now.AddHours(4)) == null);

            { // 舊版的設定要接得過來；自己存的風格和按鈕存得回來，恢復預設時也留著
                Settings Read(string json) { File.WriteAllText(Settings.FilePath, json); var s2 = Settings.Load(); File.Delete(Settings.FilePath); return s2; } Settings.Load(); File.Delete(Settings.FilePath);
                var was = Read("{\"Accent\":\"#FF6B9E\",\"Background\":\"#1B1030\",\"Opacity\":80,\"Bouncy\":false}"); Check("舊設定的樣子接得過來", was.Accent == "#FF6B9E" && was.Background == "#1B1030" && was.Opacity == 80 && was.Bounce == 0 && was.Round == 28); Check("舊設定有彈跳", Read("{\"Bouncy\":true}").Bounce == 50);
                var odd = Read("{\"Font\":null,\"Picture\":\"C:\\\\x.jpg\",\"Styles\":null,\"Macros\":null,\"PillText\":null,\"Round\":-5}"); Check("手改壞的設定拉得回來", odd.Font == "" && odd.Picture == "" && odd.Styles.Count == 0 && odd.Macros.Count == 0 && odd.PillText == "" && odd.Round == 0);
                was.Styles = [IslandStyle.Ready[3].Copy()]; was.Macros = [new() { Name = "讀書", Steps = [new() { Do = Act.Volume, Value = "20" }] }]; was.Save(); var kept = Settings.Load(); File.Delete(Settings.FilePath); Check("風格和按鈕存得回來", kept.Styles.Count == 1 && kept.Styles[0].Same(IslandStyle.Ready[3]) && kept.Styles[0].StyleName == "霓虹" && kept.Macros[0].Steps[0] is { Do: Act.Volume, Value: "20" }); kept.Reset(); Check("恢復預設時留著自己存的", kept.Styles.Count == 1 && kept.Macros.Count == 1 && kept.Same(IslandStyle.Ready[0]));
            }
            { // 提醒的聲音
                Settings Read(string json) { File.WriteAllText(Settings.FilePath, json); var s2 = Settings.Load(); File.Delete(Settings.FilePath); return s2; }
                Check("以前關掉聲音的還是關著", Read("{\"TimerSound\":false}").Sounds.Count == 0 && Read("{\"TimerSound\":true}").Sounds["Timer"] == "win" && Read("{\"Sounds\":null,\"Rules\":[null]}") is { Sounds.Count: 0, Rules.Count: 0 });
                Check("內建聲音都做得出來", Sounds.Ready.Where(x => x.Id is not ("" or "win")).All(x => Sounds.Load(x.Id) is { } b && Sounds.Chunk(b) is var (c, at, n) && c == 1 && at == 44 && n > 8000 && Enumerable.Range(0, n / 2).Max(i => Math.Abs((int)BitConverter.ToInt16(b, at + i * 2))) is > 6000 and < 32500));
                var ding = Sounds.Load("ding")!; int Peak(byte[] b) { var (_, at, n) = Sounds.Chunk(b); return Enumerable.Range(0, n / 2).Max(i => Math.Abs((int)BitConverter.ToInt16(b, at + i * 2))); } Check("音量有作用", Peak(Sounds.Scale(ding, 100)) == Peak(ding) && Peak(Sounds.Scale(ding, 50)) < Peak(ding) * .4 && Peak(Sounds.Scale(ding, 0)) == 0);
                if (Audio.Volume >= 0) { var time = Stopwatch.StartNew(); bool ok = Sounds.Out(Sounds.Scale(ding, 0)); Check("真的播得出去（無聲）", ok && time.ElapsedMilliseconds > 500, $"{time.ElapsedMilliseconds}ms"); }
                var box = Directory.CreateTempSubdirectory("islandsound").FullName; try
                {
                    var wav = Path.Combine(box, "我的 鈴聲.wav"); File.WriteAllBytes(wav, ding); var id = await Sounds.Add(wav); var twice = await Sounds.Add(wav); Check("加自己的音效", id == "my:我的 鈴聲" && twice == "my:我的 鈴聲 2" && Sounds.Load(id) is { } mine && Peak(mine) > 6000 && Sounds.Own().Any(x => x.Id == id)); Sounds.Remove(id); Sounds.Remove(twice); Check("刪掉音效", Sounds.Load(id) == null && Sounds.NameOf(id).Contains("不見"));
                    var bad = Path.Combine(box, "壞.mp3"); File.WriteAllText(bad, "這不是聲音"); string said = ""; try { await Sounds.Add(bad); } catch (FileToolException e) { said = e.Message; } Check("不是聲音會說明", said != "", said); Check("奇怪的編號讀不到檔案", Sounds.Load("my:..\\settings") == null && Sounds.Load("my:C:\\x") == null);
                    var mem = new MemoryStream(); using (var w = new BinaryWriter(mem, System.Text.Encoding.ASCII, true)) { int n = 44100 * 15; w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(44100); w.Write(88200); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2); for (int i = 0; i < n; i++) w.Write((short)(9000 * Math.Sin(i * .06))); } var longOne = Path.Combine(box, "長.wav"); File.WriteAllBytes(longOne, mem.ToArray());
                    var m4a = Path.Combine(box, "長.m4a"); { var from = await Windows.Storage.StorageFile.GetFileFromPathAsync(longOne); var to = await (await Windows.Storage.StorageFolder.GetFolderFromPathAsync(box)).CreateFileAsync("長.m4a"); var go = await new Windows.Media.Transcoding.MediaTranscoder().PrepareFileTranscodeAsync(from, to, Windows.Media.MediaProperties.MediaEncodingProfile.CreateM4a(Windows.Media.MediaProperties.AudioEncodingQuality.Medium)); if (go.CanTranscode) await go.TranscodeAsync(); }
                    var cut = await Sounds.Add(m4a); var bytes = Sounds.Load(cut)!; var (ch, _, len) = Sounds.Chunk(bytes); Sounds.Remove(cut); Check("壓縮格式也行，太長會剪成十秒", len / 2.0 / ch / 44100 is > 9 and <= 10.01 && Peak(bytes) > 6000, $"{len / 2.0 / ch / 44100:0.00} 秒");
                }
                finally { Directory.Delete(box, true); }
            }
            var sv = Settings.Load(); File.Delete(Settings.FilePath); sv.Reminders = [rm]; sv.Shelf = ["a"]; sv.TabOrder = [Tab.Shelf]; sv.Save(); var ld = Settings.Load(); File.Delete(Settings.FilePath);
            Check("存檔再讀回來", ld.Reminders.Count == 1 && ld.Reminders[0].At == rm.At && ld.Reminders[0].Repeat == Repeat.Weekdays && ld.Shelf[0] == "a" && ld.TabOrder[0] == Tab.Shelf);
            var ps = new ProcessService(); ps.Sample(); ps.Sample(); var burn = Task.Run(() => { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 1600) { } }); await Task.Delay(1500); var use = ps.Sample(); await burn;
            using var self = Process.GetCurrentProcess(); var me = use.First(u => u.Exe.Equals("DynamicIsland.exe", StringComparison.OrdinalIgnoreCase)); double core = 100.0 / Environment.ProcessorCount;
            Check("程式 CPU 用量", me.Cpu > core * .7 && me.Cpu < core * 3, $"{me.Cpu:0.0}%（一個核心是 {core:0.0}%）"); Check("程式記憶體", use.Sum(u => u.Memory) is > 1_000_000_000 and < 64_000_000_000 && me.Memory > 10_000_000, $"自己 {me.Memory / 1e6:0}MB，全部 {use.Sum(u => u.Memory) / 1e9:0.0}GB");
            foreach (var by in Enum.GetValues<ProcSort>()) o.Add($"資訊 最吃{by}：" + string.Join(" | ", ProcessService.Order(use, by).Take(4).Select(u => $"{u.Name}×{u.Count} {u.Memory / 1e6:0}MB CPU{u.Cpu:0.0} GPU{u.Gpu:0.0} 顯存{u.Vram / 1e6:0}MB")));

            Check("藍牙位址", BluetoothService.MacOf("Bluetooth#Bluetooth00:11:22:33:44:55-aa:bb:cc:dd:ee:ff") == "AABBCCDDEEFF" && BluetoothService.MacIn(@"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&0001_PID&0001\7&1&0&AABBCCDDEEFF_C00000000") == "AABBCCDDEEFF" && BluetoothService.MacIn(@"BTHLE\DEV_AABBCCDDEEFF\7&1") == "AABBCCDDEEFF");
            var bt = new BluetoothService(); using var c3 = new CancellationTokenSource(); bt.Start(c3.Token); await Task.Delay(1500); c3.Cancel(); await bt.Refresh(false); o.Add($"資訊 藍牙 開啟={bt.RadioOn} " + string.Join(" | ", bt.Items.Select(b => $"{b.Name} 音訊={b.Audio} 電量={b.Battery}")));

            // 音量、亮度：讀出來再寫回同一個值，不改變使用者的設定
            double vol = Audio.Volume; Audio.Volume = vol; Check("音量", vol >= 0 && Math.Abs(Audio.Volume - vol) < 1.5, $"{vol}% 靜音={Audio.Muted} 麥克風靜音={Audio.MicMuted}");
            double lit = Brightness.Get(); if (lit >= 0) { Brightness.Set(lit); await Task.Delay(300); } o.Add($"資訊 亮度 {lit} -> {Brightness.Get()}"); o.Add("資訊 電池 " + Battery.Read());
            var real = Scenes.Read(); var quiet = new Scene { Volume = real.Volume >= 4 ? real.Volume - 2 : real.Volume + 2 }; var went = Scenes.Enter(quiet, real) with { Muted = real.Muted }; Scenes.Write(real, went); var mid = Scenes.Read(); var home = Scenes.Leave(new() { Before = real, Set = went }, mid); Scenes.Write(mid, home); var end = Scenes.Read(); Check("情境真的調到音量再還原", real.Volume < 0 || Math.Abs(mid.Volume - went.Volume) < 1.5 && Math.Abs(end.Volume - real.Volume) < 1.5 && end.Muted == real.Muted && end.MicMuted == real.MicMuted, $"{real.Volume} → {mid.Volume} → {end.Volume}");
            var we = new WeatherService(new Settings { City = "臺北市" }); await we.Update(); Check("天氣", we.Now != null, $"{we.Now} {we.Status}");
            var wt = new WeatherService(new Settings { City = "台南" }); await wt.Update(); var wj = new WeatherService(new Settings { City = "東京" }); await wj.Update(); Check("天氣：台南、東京", wt.Now != null && wj.Now != null, $"{wt.Now} {wj.Now}");
            var wx = new WeatherService(new Settings { City = "qqzzxxyy" }); await wx.Update(); Check("找不到的城市", wx.Now == null && wx.Status.Contains("找不到"), wx.Status);
            var cd = new Countdown(); cd.Start("t", TimeSpan.FromSeconds(1)); cd.Toggle(); await Task.Delay(1200); bool early = cd.Finished(); cd.Toggle(); await Task.Delay(1100); Check("計時器暫停與到時", !early && cd.Finished() && !cd.Finished());
            Check("快捷鍵解析", IslandWindow.ParseHotkey("Ctrl+Alt+I") == (3u, 0x49u) && IslandWindow.ParseHotkey("Shift+I") == null && IslandWindow.ParseHotkey("I") == null);
            var st = new Settings { Scale = 120, Todos = [new() { Text = "x" }] }; st.Reset(); Check("恢復預設留下待辦", st.Scale == 100 && st.Todos.Count == 1);

            var tmp = Directory.CreateTempSubdirectory("island").FullName; using var c2 = new CancellationTokenSource(); string done = "";
            var dl = new DownloadService(); dl.Completed += (n, _) => done = n; dl.Start(c2.Token, tmp);
            var part = Path.Combine(tmp, "影片.mp4.crdownload");
            using (var f = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) for (int i = 0; i < 9; i++) { f.Write(new byte[1_000_000]); f.Flush(true); await Task.Delay(600); }
            var it = dl.Items.FirstOrDefault(d => d.Source == "瀏覽器"); Check("瀏覽器下載進度", it is { Name: "影片.mp4", Done: > 3_000_000, Bps: > 200_000 }, $"{it}");
            File.Move(part, Path.Combine(tmp, "影片.mp4")); await Task.Delay(400); c2.Cancel(); Check("瀏覽器下載完成", done == "影片.mp4", done); Directory.Delete(tmp, true);

            var access = Windows.UI.Notifications.Management.UserNotificationListener.Current.GetAccessStatus(); o.Add("資訊 通知權限 " + access);
        }).GetAwaiter().GetResult();
        File.WriteAllLines(file, o); return bad;
    }

    /// 用 Ollama 的 OpenAI 相容介面測「線上服務」那條路，不用真的金鑰。
    public static int RunOnline(string file)
    {
        var cfg = new Settings { OnlineAi = true, OnlineUrl = "http://127.0.0.1:11434/v1", OnlineKey = AiService.Lock("test") }; using var ai = new AiService(cfg); var text = "";
        try { Task.Run(async () => { var m = await ai.Models(); cfg.OnlineModel = m.First(x => x.StartsWith("qwen")); text = string.Join(",", m) + "\n"; await foreach (var p in ai.Ask("Image segmentation divides a picture into several regions.", "", false, default, AiService.Translator("Image segmentation"))) text += p; }).GetAwaiter().GetResult(); } catch (Exception e) { text += "錯誤 " + e; }
        File.WriteAllText(file, text); return text.Contains("影像") || text.Contains("圖像") ? 0 : 1;
    }

    /// 每種背景工作單獨跑幾秒，看各自花多少 CPU（佔一個核心的百分比）。
    public static int RunCost(string file)
    {
        var o = new List<string>(); using var me = Process.GetCurrentProcess(); double Cpu() { me.Refresh(); return me.TotalProcessorTime.TotalMilliseconds; } var cfg = new Settings();
        void One(string name, Action<CancellationToken> go) { using var c = new CancellationTokenSource(); go(c.Token); Thread.Sleep(3000); double a = Cpu(); var w = Stopwatch.StartNew(); Thread.Sleep(7000); o.Add($"{name} {(Cpu() - a) / w.ElapsedMilliseconds * 100:0.00}%"); c.Cancel(); Thread.Sleep(300); }
        One("什麼都不做", _ => { }); One("系統狀態", t => new SystemMonitor(cfg).Start(t)); One("通知", t => new NotificationService().Start(t)); One("遊戲偵測", t => new GameService(cfg).Start(t)); One("下載", t => new DownloadService().Start(t)); One("音樂", x => new MediaService().Start()); File.WriteAllLines(file, o); return 0;
    }

    /// 只跑長截圖的拼接，幾秒就好。
    public static int RunStitch(string file) { var o = new List<string>(); int bad = 0; void Say(string n, bool ok, string info) { o.Add($"{(ok ? "通過" : "失敗")} {n}  {info}"); if (!ok) bad++; } Stitch(Say); Hover(Say); File.WriteAllLines(file, o); return bad; }
    static void Stitch(Action<string, bool, string> Check)
    {
        // ── 長截圖拼接：假網頁有固定的標題列、側邊欄、底部按鈕列、捲軸和一個在動的廣告 ──
        foreach (var (kind, plan) in new[] { ("慢慢捲", "40 40 40 40 40 40 40 40 40 40"), ("一次捲很多", "260 240 270 250 230"), ("一次捲超過六成", "300 310 290 320"), ("來回捲", "120 200 -150 -170 90 260 300 -40 200"), ("捲太快再捲回來", "200 900 -700 150 200"), ("每次一格", "1 1 2 1 3 1 1 2"), ("沒有固定的東西", "100 100 230 80"), ("版面一直重複的清單", "250 110 170 260 85 250 -120 300 230 320") })
        {
            const int W = 520, H = 480, L = 4000; var rnd = new Random(kind.Length); bool list = kind == "版面一直重複的清單", plain = list || kind == "沒有固定的東西"; int side = plain ? 0 : 110, head = plain ? 0 : 50, foot = plain ? 0 : 40, bar = plain ? 0 : 12; var page = new int[W * L]; Array.Fill(page, 0xFFFFFF);
            for (int ln = 0; ln * 26 + 16 < L; ln++) { if (rnd.Next(7) == 0) continue; for (int x = side + 14; x < W - bar - rnd.Next(20, 160); x += rnd.Next(5, 12)) for (int yy = 0, t = rnd.Next(2, 13), l = rnd.Next(1, 4); yy < t; yy++) for (int xx = 0; xx < l; xx++) page[(ln * 26 + 4 + yy) * W + x + xx] = 0x202020; }
            if (list) // 每三則高度一樣、字也幾乎一樣，只有號碼不同（剛好捲一整個週期 350 的話，和「沒動、只有號碼在跳」分不出來，不測）
            {
                Array.Fill(page, 0x1B1030); for (int no = 0, at = 6; at + 150 < L; no++)
                {
                    int tall = no % 3 == 0 ? 130 : 95; void Text(int x0, int y0, int count, int seed) { var r2 = new Random(seed); for (int k = 0, x = x0; k < count; k++, x += r2.Next(6, 11)) for (int yy = 0, t = r2.Next(4, 13), l = r2.Next(1, 4); yy < t; yy++) for (int xx = 0; xx < l; xx++) page[(y0 + yy) * W + x + xx] = 0xF0F0F0; }
                    for (int yy = 0; yy < tall; yy++) for (int x = 6; x < W - 6; x++) page[(at + yy) * W + x] = 0x584C68;
                    Text(20, at + 12, 4, 1); Text(70, at + 12, 7, 100 + no); Text(150, at + 12, 22, 2); if (no % 3 == 0) { Text(20, at + 45, 6, 3); Text(90, at + 45, 4, 500 + no); } Text(20, at + tall - 25, 9, 4); Text(110, at + tall - 25, 3, 900 + no); at += tall + 10;
                }
            }
            int[] Shot(int top, int tickNo) { var f = new int[W * H]; Array.Copy(page, top * W, f, 0, f.Length); for (int yy = 0; yy < H; yy++) for (int x = 0; x < W; x++) { int i = yy * W + x; if (yy < head) f[i] = x / 9 % 3 == 0 && yy is > 15 and < 30 ? 0xFFFFFF : 0x2B3A55; else if (yy >= H - foot) f[i] = x / 7 % 4 == 0 && yy % 17 < 8 ? 0x0A84FF : 0xEEEEEE; else if (x < side) f[i] = (x / 5 + yy / 11) % 4 == 0 && yy % 11 < 6 ? 0x555555 : 0xE8E8E8; else if (x >= W - bar) f[i] = Math.Abs(yy - top * H / L - 30) < 30 ? 0x888888 : 0xF0F0F0; } if (!plain) for (int yy = 60; yy < 90; yy++) for (int x = 10; x < 60; x++) f[yy * W + x] = (x * 7 + yy * 3 + tickNo * 41) % 5 * 0x332211; return f; }
            var sew = new Stitcher(W, H); int top = 0, n = 0, deep = 0, lost = 0; var watch = Stopwatch.StartNew(); sew.Add(Shot(0, 0)); foreach (var d in plan.Split(' ').Select(int.Parse)) { top = Math.Max(0, top + d); if (sew.Add(Shot(top, ++n)) == Stitcher.Step.Lost) lost++; else deep = Math.Max(deep, top); if (sew.Add(Shot(top, ++n)) != Stitcher.Step.Same && lost == 0) lost = 99; }
            watch.Stop(); int wrong = 0, seen = 0; for (int r = head; r < sew.Height - foot; r++) for (int x = side; x < W - bar; x++) { seen++; if (sew.Row(r)[x] != page[r * W + x]) wrong++; } Check("長截圖：" + kind, sew.Height == deep + H && wrong == 0 && (kind == "捲太快再捲回來" ? lost is > 0 and < 99 : lost == 0), $"高 {sew.Height}，應該 {deep + H}，錯 {wrong}/{seen}，接不上 {lost}，每張 {watch.ElapsedMilliseconds / Math.Max(1, n)}ms");
        }
    }

    /// 滑鼠停在清單上：滑鼠底下那一列會變亮，而且每捲一次就換一列。滑鼠放在不同高度、捲不同距離都試。
    static void Hover(Action<string, bool, string> Check)
    {
        foreach (var (name, card, hot, ink) in new[] { ("深色", 0x252527, 0x3A3A3C, 0xF0F0F0), ("淺色", 0xF2F2F5, 0xDCDCE4, 0x202024), ("變色很明顯", 0x252527, 0x0A5AA0, 0xF0F0F0), ("平常沒有底色", 0xFFFFFF, 0xE4EEFC, 0x202024), ("字也反白", 0xF2F2F5, 0x0A5AA0, 0x202024), ("深色沒有底色", 0x0A0A0C, 0x2C2C30, 0xD0D0D0) })
        {
            const int W = 420, H = 320, L = 2600; int runs = 0, wrong = 0, lost = 0, sum = 0, litAll = 0, half = 0; var gap = (card & 255) > 128 ? 0xFFFFFF : 0x0A0A0C; var page = new int[W * L]; Array.Fill(page, gap); var rows = new List<(int Top, int End)>();
            for (int no = 0, at = 0; at + 100 < L; no++)
            {
                int tall = no % 3 == 0 ? 87 : 62; for (int yy = 0; yy < tall; yy++) for (int x = 0; x < W; x++) page[(at + yy) * W + x] = card; void Text(int x0, int y0, int count, int seed) { var r2 = new Random(seed); for (int k = 0, x = x0; k < count; k++, x += r2.Next(6, 11)) for (int yy = 0, t = r2.Next(4, 13), l = r2.Next(1, 4); yy < t; yy++) for (int xx = 0; xx < l; xx++) page[(y0 + yy) * W + x + xx] = ink; }
                Text(15, at + 14, 3, 1); Text(45, at + 14, 7, 100 + no); Text(110, at + 14, 9, 2); Text(200, at + 14, 5, 300 + no); Text(250, at + 14, 5, 3); if (no % 3 == 0) { Text(15, at + 38, 6, 4); Text(75, at + 38, 3, 500 + no); } Text(15, at + tall - 22, 9, 5); Text(100, at + tall - 22, 2, 900 + no); Text(W - 30, at + tall / 2 - 6, 2, 6); rows.Add((at, at + tall)); at += tall + 8;
            }
            Parallel.For(0, 60, k =>
            {
                var rnd = new Random(k); int mouse = 8 + k * 5, top = 0, miss = 0, deep = 0; var sew = new Stitcher(W, H); int[] Shot() { var f = new int[W * H]; Array.Copy(page, top * W, f, 0, f.Length); var on = rows.FirstOrDefault(r => r.Top <= top + mouse && top + mouse < r.End); for (int y = Math.Max(0, on.Top - top); y < Math.Min(H, on.End - top); y++) for (int x = 0; x < W; x++) if (f[y * W + x] == card) f[y * W + x] = hot; else if (name == "字也反白") f[y * W + x] = 0xFFFFFF; return f; }
                sew.Add(Shot(), mouse); for (int i = 0; i < 18; i++) { top = Math.Min(L - H - 100, top + rnd.Next(30, 190)); var got = sew.Add(Shot(), mouse); if (got == Stitcher.Step.Lost) miss++; else deep = top; } int bad = 0, lit = 0; foreach (var c in rows) if (c.End <= sew.Height) { int n = 0; for (int r = c.Top; r < c.End; r++) if (sew.Row(r)[4] == hot) n++; if (n > 0) lit++; if (n > 0 && n < c.End - c.Top) half++; } for (int r = 0; r < sew.Height; r++) for (int x = 0; x < W; x++) { int a = sew.Row(r)[x], b = page[r * W + x]; if (a != b && !(a == hot && b == card) && !(name == "字也反白" && a == 0xFFFFFF && b == ink)) { bad++; break; } }
                lock (rows) { runs++; if (bad > 0 || miss == 0 && sew.Height != deep + H) wrong++; litAll += lit; if (miss > 0) lost++; sum += miss; }
            });
            Check("長截圖：滑鼠停在清單上 " + name, wrong == 0 && lost == 0 && litAll <= runs * 2, $"{runs} 輪，接錯 {wrong} 輪，接不上 {lost} 輪共 {sum} 次，每張留下變亮的 {litAll / (double)runs:0.0} 列，只亮一半的共 {half}");
        }
        // 真的螢幕拍下來的（DI_KEEP 存的），一樣加上會變亮的那列
        if (Environment.GetEnvironmentVariable("DI_RAW") is not { } dir) return; var files = Directory.GetFiles(dir, "*.raw").Order(StringComparer.Ordinal).ToArray(); var size = Path.GetFileNameWithoutExtension(files[0]).Split('-')[2].Split('x').Select(int.Parse).ToArray(); int w = size[0], h = size[1], no2 = 0, bad2 = 0, lost2 = 0; var tell = new List<string>();
        var shots = files.Select(f => System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(File.ReadAllBytes(f)).ToArray()).ToArray(); int Run0(int mouse) { var st = new Stitcher(w, h); int miss = 0; foreach (var s in shots) { var f = (int[])s.Clone(); if (mouse >= 0) { bool Card(int y) => (f[y * w + 150] & 255) > 24; if (Card(mouse)) { int a = mouse, b = mouse; while (a > 0 && Card(a - 1)) a--; while (b < h - 1 && Card(b + 1)) b++; for (int i = a * w; i < (b + 1) * w; i++) if ((f[i] & 255) < 60) f[i] += 0x111111; } } if (st.Add(f, mouse) == Stitcher.Step.Lost) miss++; } return miss > 0 ? -miss : st.Height; }
        int right = Run0(-1); Parallel.For(0, h / 6, i => { int r = Run0(i * 6); lock (tell) { no2++; if (r < 0) lost2++; else if (Math.Abs(r - right) > 2) { bad2++; tell.Add($"{i * 6}:{r}"); } } }); Check("長截圖：真的畫面加上滑鼠", bad2 == 0 && lost2 == 0, $"應該 {right}，{no2} 個位置，接錯 {bad2}，接不上 {lost2} {string.Join(" ", tell.Take(6))}");
    }

    /// 畫幾個 QR Code，並在本機（127.0.0.1）開傳檔，讓外面的程式假裝手機和壞人。出現 stop 檔就結束。
    public static int RunLink(string dir)
    {
        int k = 0; foreach (var t in new[] { "A", "http://192.168.1.2:52737/abcdefghijkmnpqrst/", "http://10.0.0.5:1/" + new string('x', 60), new string('q', 106), new string('w', 150), new string('z', 200), "中文也可以掃" }) { var m = Qr.Make(t); int n = m.GetLength(0); File.WriteAllText(Path.Combine(dir, $"qr{k++}.txt"), t + "\n" + string.Join("\n", Enumerable.Range(0, n).Select(y => string.Concat(Enumerable.Range(0, n).Select(x => m[y, x] ? '1' : '0'))))); }
        using var p = new PhoneLink { Folder = Path.Combine(dir, "收"), Shared = [Path.Combine(dir, "給手機 a&b#1.bin"), Path.Combine(dir, "不存在.txt")] }; var got = new List<string>(); p.Received += f => { lock (got) got.Add("檔案 " + Path.GetFileName(f)); }; p.Texted += t => { lock (got) got.Add("文字 " + t); };
        p.Start(System.Net.IPAddress.Loopback, 0); File.WriteAllText(Path.Combine(dir, "url.txt"), p.Url); var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < 50 && !File.Exists(Path.Combine(dir, "stop"))) Thread.Sleep(100); File.WriteAllLines(Path.Combine(dir, "got.txt"), got); return 0;
    }

    /// 把資料夾裡的每個檔案都跑過一遍，結果放在同一個資料夾；對不對由外面的程式比對。
    public static int RunFiles(string dir)
    {
        var o = new List<string>(); int bad = 0; var w = Stopwatch.StartNew();
        string? Try(string what, Func<string?> go) { var t = w.ElapsedMilliseconds; try { var r = go(); o.Add($"{what}|{(r == null ? "沒有變小" : Path.GetFileName(r))}|{w.ElapsedMilliseconds - t}ms"); return r; } catch (FileToolException e) { o.Add($"{what}|訊息：{e.Message}|"); } catch (Exception e) { bad++; o.Add($"{what}|當掉：{e}|"); } return null; }
        var all = Directory.GetFiles(dir).Order(StringComparer.Ordinal).ToArray(); var good = new List<string>(); var hash = all.ToDictionary(f => f, f => System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
        foreach (var f in all.Where(FileTools.IsPdf))
        {
            var n = Path.GetFileName(f); if (Try("整份 " + n, () => FileTools.ToPdf([f])) != null) good.Add(f); Try("第二頁 " + n, () => FileTools.Extract(f, [1], "2")); Try("轉圖片 " + n, () => Task.Run(() => FileTools.ToImages(f, null, default)).GetAwaiter().GetResult());
        }
        Try("全部合併", () => FileTools.ToPdf(good)); foreach (var f in all.Where(FileTools.IsImage)) { var n = Path.GetFileName(f); Try("壓縮 " + n, () => FileTools.Compress(f, 75, 2560)); Try("轉JPG " + n, () => FileTools.Convert(f, false)); Try("轉PNG " + n, () => FileTools.Convert(f, true)); Try("成PDF " + n, () => FileTools.ToPdf([f])); }
        if (all.Any(f => Path.GetFileName(f).StartsWith("a_"))) Try("混合", () => FileTools.ToPdf([.. all.Where(f => Path.GetFileName(f).StartsWith("a_") || Path.GetFileName(f) is "p_classic.pdf")]));
        using (var c = new CancellationTokenSource()) { int before = Directory.GetFileSystemEntries(dir).Length; bool stopped = false; try { FileTools.ToPdf(good, _ => c.Cancel(), c.Token); } catch (OperationCanceledException) { stopped = true; } if (!stopped || Directory.GetFileSystemEntries(dir).Length != before) { bad++; o.Add("取消後留下檔案||"); } }
        if (hash.Any(h => System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(h.Key))) != h.Value)) { bad++; o.Add("原檔被改了||"); }
        File.WriteAllLines(Path.Combine(dir, "report.txt"), o); return bad;
    }

    /// 錄主螢幕左上角一小塊：影片 5 秒、GIF 3 秒，同時用另一種方法截一張圖來比對。會播一個小到聽不見的音，確認聲音有錄到而且對得上時間。
    public static int RunRecord(string dir)
    {
        Directory.CreateDirectory(dir); var o = new List<string>(); var area = new Int32Rect(101, 51, 641, 401); int bad = 0;
        string? Record(bool gif, bool sound, int ms, Action? mid)
        {
            var r = new Recorder(); string? file = null; string say = "沒有回報"; using var ok = new ManualResetEventSlim(); r.Done += (f, s) => { file = f; say = s; ok.Set(); };
            bool heavy = !gif && Environment.GetEnvironmentVariable("REC_FULL") == "1"; // 整個螢幕、60 格
            if (r.Start(new(heavy ? new(0, 0, Native.GetSystemMetrics(0), Native.GetSystemMetrics(1)) : area, gif, heavy ? 60 : 30, sound, false, dir)) is { } no) { o.Add("失敗 " + no); bad++; return null; } while (r.Elapsed.TotalMilliseconds < ms && r.Running) { if (mid != null && r.Elapsed.TotalMilliseconds > 2000) { mid(); mid = null; } Thread.Sleep(5); }
            r.Stop(); if (!ok.Wait(15000) || file == null) bad++; o.Add($"{(file != null ? "通過" : "失敗")} {(gif ? "GIF" : "影片")} {file} {say}"); return file;
        }
        var a = Task.Run(() => Record(false, true, 5000, () =>
        {
            var px = Native.Capture(area.X, area.Y, area.Width, area.Height)!; var b = BitmapSource.Create(area.Width, area.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, px, area.Width * 4); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(Path.Combine(dir, "same.png"))) enc.Save(f);
            var ms = new MemoryStream(); using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, true)) { int n = 48000; w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(48000); w.Write(96000); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2); for (int i = 0; i < n; i++) w.Write((short)(120 * Math.Sin(i * 2 * Math.PI * 17000 / 48000))); }
            ms.Position = 0; new System.Media.SoundPlayer(ms).Play();
        }));
        using var self = Process.GetCurrentProcess(); var w0 = Stopwatch.StartNew(); if (Environment.GetEnvironmentVariable("REC_FULL") == "1") { a.Wait(); self.Refresh(); File.WriteAllText(Path.Combine(dir, "load.txt"), $"CPU {self.TotalProcessorTime.TotalSeconds / w0.Elapsed.TotalSeconds * 100:0}% 一個核心，記憶體 {self.PrivateMemorySize64 / 1e6:0} MB"); return bad; }
        var g = Task.Run(() => Record(true, false, 3000, null)); Task.WaitAll(a, g); 
        if (a.Result is { } mp4) Task.Run(async () => // 轉成 WAV，方便檢查錄到的聲音
        {
            using var src = File.OpenRead(mp4); using var dst = File.Create(Path.Combine(dir, "sound.wav")); var job = await new Windows.Media.Transcoding.MediaTranscoder().PrepareStreamTranscodeAsync(src.AsRandomAccessStream(), dst.AsRandomAccessStream(), Windows.Media.MediaProperties.MediaEncodingProfile.CreateWav(Windows.Media.MediaProperties.AudioEncodingQuality.High)); await job.TranscodeAsync();
        }).GetAwaiter().GetResult();
        File.WriteAllLines(Path.Combine(dir, "report.txt"), o); return bad;
    }

    public static int RunAi(string file)
    {
        using var ai = new AiService(new Settings()); var w = Stopwatch.StartNew(); var text = ""; double first = 0;
        try { Task.Run(async () => { await foreach (var p in ai.Ask("我現在的 CPU 用量是多少？", "CPU 37%；記憶體 12/32GB", false, default)) { if (first == 0) first = w.Elapsed.TotalSeconds; text += p; } }).GetAwaiter().GetResult(); }
        catch (Exception e) { text = "錯誤 " + e; }
        File.WriteAllText(file, $"第一個字 {first:0.0}s 全部 {w.Elapsed.TotalSeconds:0.0}s\n{text}"); return text.Contains("37") ? 0 : 1;
    }

    /// 用遊戲真正的 icons.png 拼出血條，放大到不同介面大小，蓋在雜訊背景上辨識。
    static void Hearts(Action<string, bool, string> check)
    {
        var path = Environment.GetEnvironmentVariable("MC_ICONS"); if (path == null) return;
        var src = new FormatConvertedBitmap(BitmapFrame.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad), System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var ico = new int[256 * 256]; src.CopyPixels(ico, 1024, 0); var rnd = new Random(7); int wrong = 0, total = 0, ghost = 0;
        foreach (int s in new[] { 1, 2, 3, 4 })
            for (int hp = 0; hp <= 20; hp++)
                foreach (bool shake in new[] { false, true })
                    foreach (bool flash in new[] { false, true })
                    {
                        var gui = new int[81 * 10]; for (int i = 0; i < gui.Length; i++) gui[i] = rnd.Next(0x1000000);
                        void Blit(int u, int x, int y) { for (int b = 0; b < 9; b++) for (int a = 0; a < 9; a++) { int c = ico[b * 256 + u + a]; if ((c >>> 24) > 10 && y + b < 10) gui[(y + b) * 81 + x + a] = c & 0xFFFFFF; } }
                        for (int i = 9; i >= 0; i--) { int y = shake ? rnd.Next(2) : 0; Blit(flash ? 25 : 16, i * 8, y); if (hp >= i * 2 + 2) Blit(52, i * 8, y); else if (hp == i * 2 + 1) Blit(61, i * 8, y); }
                        var px = new int[81 * s * 10 * s]; for (int y = 0; y < 10 * s; y++) for (int x = 0; x < 81 * s; x++) px[y * 81 * s + x] = gui[y / s * 81 + x / s];
                        total++; if (MinecraftGuard.Analyze(px, 81 * s, s)?.HalfHearts != hp) wrong++;
                    }
        for (int n = 0; n < 20000; n++) { var px = new int[810]; int baseC = rnd.Next(60); for (int i = 0; i < 810; i++) { int v = baseC + rnd.Next(12); px[i] = v << 16 | v << 8 | v; } if (MinecraftGuard.Analyze(px, 81, 1) != null) ghost++; }
        check("Minecraft 血量辨識", wrong == 0, $"{total - wrong}/{total} 正確"); check("沒有血條時不誤判", ghost < 20, $"20000 張暗色雜訊誤判 {ghost}");
    }
}
