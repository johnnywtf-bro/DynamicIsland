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
