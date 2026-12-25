using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 開發用：把真的介面配上假資料演一遍，一格一格存下來，給 tools/make_film.py 做成展示短片。全程在螢幕外，不會擋到人。
public partial class IslandWindow
{
    readonly bool filming = Environment.GetEnvironmentVariable("DI_PART") == "film" && Environment.GetCommandLineArgs().Contains("--shots");
    void FakeNumbers()
    {
        double t = Environment.TickCount64 / 1000.0; sys.Cpu = 23 + 9 * Math.Sin(t / 1.7) + 4 * Math.Sin(t / .6); sys.Gpu = 14 + 6 * Math.Sin(t / 2.3); sys.Ram = 46 + Math.Sin(t / 4); sys.GpuTemp = 48; sys.DownBps = 1_600_000 + 900_000 * Math.Sin(t / 1.3); sys.UpBps = 120_000 + 60_000 * Math.Sin(t / 2);
        Array.Copy(sys.PingHistory, 1, sys.PingHistory, 0, sys.PingHistory.Length - 1); sys.PingHistory[^1] = (int)(12 + 4 * Math.Sin(t * 2.1) + 3 * Math.Sin(t * 5)); sys.PingMs = sys.PingHistory[^1];
    }
    async Task Film(string dir)
    {
        const double slow = 2, size = 2; // 動畫放慢一倍來拍，存的時間再除回去，影片才會每一格都順
        var log = new List<string>(); var saves = new List<Task>(); var clock = new Stopwatch(); double last = -100; int n = 0, w = (int)(Width * size), h = (int)(Height * size);
        IslandStyle Slowed(string name) { var s = IslandStyle.Ready.First(x => x.StyleName == name).Copy(); s.Speed = 100 / slow; return s; }
        void Snap(object? _, EventArgs __)
        {
            double t = clock.Elapsed.TotalMilliseconds / slow; if (t - last < 15) return; last = t;
            if (Width * size > w || Height * size > h) { w = (int)(Width * size); h = (int)(Height * size); }
            var rt = new RenderTargetBitmap(w, h, 96 * size, 96 * size, PixelFormats.Pbgra32); rt.Render((Visual)Content); rt.Freeze(); var name = $"f{n++:00000}.png"; log.Add($"F\t{t:0}\t{name}");
            saves.RemoveAll(x => x.IsCompleted); saves.Add(Task.Run(() => { var e = new PngBitmapEncoder { Interlace = PngInterlaceOption.Off }; e.Frames.Add(BitmapFrame.Create(rt)); using var f = File.Create(Path.Combine(dir, name)); e.Save(f); }));
        }
        void Say(string big, string small) => log.Add($"S\t{clock.Elapsed.TotalMilliseconds / slow:0}\t{big}\t{small}");
        void Pic(string name) => log.Add($"P\t{clock.Elapsed.TotalMilliseconds / slow:0}\t{name}"); // 這一刻要留一張給介紹頁
        async Task Wait(double ms) => await Task.Delay((int)(ms * slow));
        async Task See(Tab t, double ms) { Open(t); keepUntil = DateTime.Now.AddMinutes(1); await Wait(450); Refresh(); await Wait(ms); Pic(t.ToString().ToLower()); }
        void Close() { keepUntil = default; Settle(); }

        // 都用假資料，不要拍到這台電腦的東西
        FakePlus(); cfg.Pins = []; notices.Status = ""; notices.Items = [new(1, "Discord", "小明", "今天晚上要不要一起玩？我大概九點有空", DateTimeOffset.Now), new(2, "行事曆", "專題討論", "下午三點，資訊館 302", DateTimeOffset.Now)];
        cfg.City = "x"; weather.Now = new("臺北市", 18.6, 61, 21, 16, 70);
        cfg.Todos = [new() { Text = "交影像處理作業" }, new() { Text = "買牛奶", Done = true }, new() { Text = "回信給老師" }]; cfg.Reminders = [new() { Text = "影像處理課", At = DateTime.Now.Date.AddDays(1).AddHours(9), Repeat = Repeat.Weekly }];
        cfg.Shortcuts = [new() { Name = "記事本", Target = @"C:\Windows\notepad.exe" }]; cfg.Macros = [new() { Name = "開始讀書", Icon = "\uE7BE", Steps = [new() { Do = Act.Volume, Value = "20" }, new() { Do = Act.Timer, Value = "25" }] }]; FillShortcuts(); blue.Items = [new("", "無線耳機", true, 70), new("", "無線滑鼠", false, -1)]; FillBlue();
        var props = Path.Combine(dir, "props"); Directory.CreateDirectory(props); foreach (var f in new[] { "期末報告.docx", "上課講義.pdf" }) File.WriteAllBytes(Path.Combine(props, f), new byte[f.Length * 170_000]); cfg.Shelf = [@"C:\Windows\Web\Wallpaper\Windows\img0.jpg", Path.Combine(props, "期末報告.docx"), Path.Combine(props, "上課講義.pdf")];
        cfg.IdleItems = ["Time", "Weather", "Cpu"]; stats.Fake(); popTimer.Stop(); pop = null; UseStyle(Slowed("極簡黑")); Settle(); await Task.Delay(1500);

        for (int i = 0; i < 24; i++) FakeNumbers(); var beat = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000 * slow) }; beat.Tick += (_, _) => FakeNumbers(); beat.Start();
        clock.Start(); CompositionTarget.Rendering += Snap;
        Say("平常只是一顆小膠囊", "時間、天氣、歌名，要顯示什麼自己選"); await Wait(2600); Pic("pill");
        Say("有事才跳出來", "Discord、提醒、下載、低電量都會通知"); ShowPop(new("\uE8BD", "小明", "今天晚上要不要一起玩？", Paint.Blue, 60, false, Tab.Notice)); await Wait(2600); Pic("notice"); popTimer.Stop(); pop = null; Settle(); await Wait(500);
        Say("滑鼠移上去就展開", "CPU、GPU、記憶體、溫度、網路一眼看完"); await See(Tab.System, 2600);
        Say("常用的控制都在這", "音量、亮度、情境模式，還能自己排按鈕"); await See(Tab.Control, 2700);
        media.Current = new("Night Drive", "The Midnight Lamp", true, null, TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(214), DateTimeOffset.Now); Say("音樂和切歌", "Spotify、瀏覽器都能用"); await See(Tab.Music, 2000);
        Say("待辦、提醒和天氣", "打「明天下午三點 交作業」就會提醒"); await See(Tab.Today, 2700);
        Say("檔案先放這裡", "拖進來暫存，也能壓縮圖片、合併 PDF"); await See(Tab.Shelf, 2700);
        Say("找東西、算數、換單位", "程式、檔案、算式都打在同一格"); await See(Tab.Search, 300); foreach (var q in new[] { "1", "10", "10公", "10公里", "10公里換", "10公里換英", "10公里換英里" }) { SInput.Text = q; await Wait(110); } await Wait(1900); Pic("search"); SInput.Text = "";
        Say("樣子可以自己換", "九種現成風格，每一項都能再調"); foreach (var s in new[] { "霓虹", "粉彩", "夕陽", "像素風", "海洋" }) { UseStyle(Slowed(s)); Open(Tab.System); keepUntil = DateTime.Now.AddMinutes(1); Refresh(); await Wait(1050); Pic("style-" + (Array.IndexOf(IslandStyle.Ready, IslandStyle.Ready.First(x => x.StyleName == s)) + 1)); }
        UseStyle(Slowed("極簡黑")); Close(); await Wait(1300); Say("", ""); await Wait(300);
        CompositionTarget.Rendering -= Snap; beat.Stop(); log.Add($"E\t{clock.Elapsed.TotalMilliseconds / slow:0}"); await Task.WhenAll(saves); File.WriteAllLines(Path.Combine(dir, "film.txt"), log);
    }
}
