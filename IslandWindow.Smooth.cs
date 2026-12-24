using System.Diagnostics;
using DynamicIsland.Services;
using System.Windows.Media;

namespace DynamicIsland;

/// 開發用：量動畫順不順。環境變數 DI_SMOOTH=1 時，--shots 改成跑這個。
public partial class IslandWindow
{
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern uint GetCurrentProcessorNumber();
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern IntPtr GetCurrentThread(); [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool QueryThreadCycleTime(IntPtr h, out ulong c); [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool QueryProcessCycleTime(IntPtr h, out ulong c); [System.Runtime.InteropServices.DllImport("kernel32")] static extern IntPtr OpenThread(uint a, bool i, uint id); [System.Runtime.InteropServices.DllImport("kernel32")] static extern int GetThreadDescription(IntPtr h, out IntPtr s);
    [System.Runtime.InteropServices.DllImport("user32")] static extern uint GetGuiResources(IntPtr process, uint kind);
    /// 螢幕上真的看到的，和應該長的樣子差多少（每點平均，0～255）。
    double OffScreen(string save = "")
    {
        UpdateLayout(); double k = VisualTreeHelper.GetDpi(this).DpiScaleX; var at = Island.PointToScreen(new(0, 0)); int x = (int)at.X + 30, y = (int)at.Y + 8, w = (int)(Island.ActualWidth * k) - 60, h = (int)(Island.ActualHeight * k) - 40; if (Native.Capture(x, y, w, h) is not { } real) return 255;
        var rt = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(ActualWidth * k), (int)(ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32); rt.Render((Visual)Content); var me = PointToScreen(new(0, 0)); var want = new int[w * h]; rt.CopyPixels(new((int)(x - me.X), (int)(y - me.Y), w, h), want, w * 4, 0);
        double d = 0; for (int i = 0; i < want.Length; i++) d += Math.Abs((real[i] >> 8 & 255) - (want[i] >> 8 & 255)); d /= want.Length; if (save != "" && d > 2) { var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); var both = new int[w * h * 2]; for (int r = 0; r < h; r++) { Array.Copy(real, r * w, both, r * w * 2, w); Array.Copy(want, r * w, both, r * w * 2 + w, w); } e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(w * 2, h, 96, 96, PixelFormats.Bgr32, null, both, w * 8))); using var f = File.Create(save); e.Save(f); } return d;
    }
    async Task MeasureSmooth(string dir)
    {
        Directory.CreateDirectory(dir); var o = new List<string> { $"畫法 {System.Windows.Media.RenderOptions.ProcessRenderMode}，等級 {RenderCapability.Tier >> 16}" }; if (Environment.GetEnvironmentVariable("DI_STYLE") is { Length: > 0 } look) UseStyle(look == "底圖" ? new() { Picture = Pictures.Add(@"C:\Windows\Web\Wallpaper\Windows\img0.jpg"), PictureDim = 35 } : StyleNamed(look)!); await Task.Delay(3500); FakePlus(); await Task.Delay(500); if (Environment.GetEnvironmentVariable("DI_COLD") != "1") { var w = Stopwatch.StartNew(); await WarmUp(); o.Add($"暖機 {w.ElapsedMilliseconds}ms，回到 {tab}"); await Task.Delay(300); }
        var sw = Stopwatch.StartNew(); var gaps = new List<double>(); double last = -1; TimeSpan seen = default; bool on = false;
        CompositionTarget.Rendering += (_, e) => { if (!on) return; var t = ((RenderingEventArgs)e).RenderingTime; if (t == seen) return; seen = t; double n = sw.Elapsed.TotalMilliseconds; if (last >= 0) gaps.Add(n - last); last = n; }; int frames = 0; TimeSpan seen2 = default; CompositionTarget.Rendering += (_, e) => { var t = ((RenderingEventArgs)e).RenderingTime; if (t != seen2) { seen2 = t; frames++; } };
        var sums = new List<(string, double, double, double, int)>();
        async Task Run(string name, Action go, int ms = 420, int times = 2)
        {
            for (int k = 0; k < times; k++) // 第一次含暖機，兩次都記
            {
                gaps.Clear(); on = true; int g0 = GC.CollectionCount(0), g2 = GC.CollectionCount(2); double a = sw.Elapsed.TotalMilliseconds; last = a; go(); double sync = sw.Elapsed.TotalMilliseconds - a; await Task.Delay(ms); on = false;
                var g = gaps.ToArray(); double at = 0; var where = new List<string>(); foreach (var x in g) { if (x > 14) where.Add($"{at:0}+{x:0}"); at += x; } o.Add($"{name,-14}{(k == 0 ? "初次" : "再次")}  卡住 {sync,6:0.0}ms  最久一格 {(g.Length > 0 ? g.Max() : 0),6:0.0}ms  格數 {g.Length,3}  超過20ms {g.Count(x => x > 20),2}  回收 {GC.CollectionCount(0) - g0}/{GC.CollectionCount(2) - g2}  頓在 {string.Join(" ", where)}");
                keepUntil = default; if (name != "收起") { on = false; pop = null; Settle(); await Task.Delay(420); } else { Open(Tab.System); await Task.Delay(450); }
            }
        }
        if (Environment.GetEnvironmentVariable("DI_SHORT") == "3") // 記憶體：每種動作重複做很多次，做完清一次，看有沒有越長越多
        {
            (double Managed, double Private, int Handles, uint Gdi) Now() { for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); } using var me = Process.GetCurrentProcess(); return (GC.GetTotalMemory(true) / 1048576.0, me.PrivateMemorySize64 / 1048576.0, me.HandleCount, GetGuiResources(me.Handle, 0)); }
            async Task Many(string name, int n, Func<int, Task> go)
            {
                for (int i = 0; i < n / 4; i++) await go(i); await Task.Delay(300); var a = Now(); for (int i = 0; i < n; i++) await go(i); await Task.Delay(300); var b = Now(); for (int i = 0; i < n; i++) await go(i); await Task.Delay(300); var c = Now();
                o.Add($"{name,-10} 每輪 {n} 次　程式物件 {a.Managed:0.0}→{b.Managed:0.0}→{c.Managed:0.0} MB　整體 {a.Private:0}→{b.Private:0}→{c.Private:0} MB　控制代碼 {a.Handles}→{b.Handles}→{c.Handles}　GDI {a.Gdi}→{b.Gdi}→{c.Gdi}"); File.WriteAllLines(Path.Combine(dir, "smooth.txt"), o);
            }
            var ids = tabs.Select(t => t.Id).Where(t => t != Tab.Phone).ToArray(); await Many("開合換頁", 60, async i => { Open(ids[i % ids.Length]); await Task.Delay(30); keepUntil = default; Settle(); await Task.Delay(20); });
            await Many("設定視窗", 8, async i => { OpenSettings(); settings!.ShowActivated = false; await Task.Delay(40); settings!.Close(); await Task.Delay(20); }); await Many("程式排行", 25, async i => { uses = await Task.Run(procs.Sample); Open(Tab.Procs); FillProcs(); await Task.Delay(10); });
            await Many("跳通知", 40, async i => { ShowPop(new("\uE73E", "測試 " + i, "一段文字", Controls.Paint.Green, 30, false, Tab.System)); await Task.Delay(20); }); pop = null; await Many("音量", 40, async i => { Open(Tab.Mixer); await ReadSound(); await Task.Run(Services.Audio.Apps); }); await Many("系統數字", 150, async i => { Open(Tab.System); Refresh(); RefreshPage(); await Task.Delay(5); });
            await Many("放著不動", 12, async i => await Task.Delay(300)); return;
        }
        if (Environment.GetEnvironmentVariable("DI_SHORT") == "2") { int bad = 0; foreach (var (n, id) in new[] { Tab.Note, Tab.System, Tab.Control, Tab.Shelf, Tab.Today, Tab.Net, Tab.Mixer }.SelectMany(x => new[] { (0, x), (1, x) })) { keepUntil = default; Settle(); await Task.Delay(n == 0 ? 600 : 150); Open(id); keepUntil = DateTime.Now.AddMinutes(1); await Task.Delay(1000); double a = OffScreen(); await Task.Delay(1200); double b = OffScreen(Path.Combine(dir, $"off-{id}-{n}.png")); if (b > 6) bad++; o.Add($"{id} {(n == 0 ? "慢開" : "快開")}　一秒後差 {a:0.0}　兩秒後差 {b:0.0}　still={still.IsEnabled} 寬 {Island.ActualWidth:0} 透明 {Full.Opacity:0.00}"); } o.Add("不一樣的 " + bad); File.WriteAllLines(Path.Combine(dir, "smooth.txt"), o); return; }
        if (Environment.GetEnvironmentVariable("DI_SHORT") == "5") // 頓一下的那一格在忙什麼：畫面執行緒、其他執行緒各用了多少 CPU，還是在等
        {
            var slow = new List<string>(); int n = 0; double hz = 0; ulong Ui() { QueryThreadCycleTime(GetCurrentThread(), out var c); return c; } ulong Whole() { QueryProcessCycleTime(new IntPtr(-1), out var c); return c; }
            { var c0 = Ui(); var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 60) { } hz = (Ui() - c0) / w.Elapsed.TotalMilliseconds; } double was = -1, from = 0; ulong u = 0, p = 0; int g = 0; string what = ""; TimeSpan seen5 = default; int at = 0; bool open = false; var all = new List<double>(); double work = 0, lots = 0;
            var hs = new Dictionary<uint, IntPtr>(); using (var me = Process.GetCurrentProcess()) foreach (ProcessThread x in me.Threads) if (OpenThread(0x0840, false, (uint)x.Id) is var h && h != 0) hs[(uint)x.Id] = h; var each = new Dictionary<uint, ulong>(); var sum = new Dictionary<uint, double>(); uint mine = GetCurrentThreadId();
            string Name(uint id) { if (GetThreadDescription(hs[id], out var s) == 0 && s != 0) { var t = System.Runtime.InteropServices.Marshal.PtrToStringUni(s); if (!string.IsNullOrEmpty(t)) return $"{id}:{t}"; } return id.ToString(); }
            string Busy() { var l = new List<(double, uint)>(); foreach (var (id, h) in hs) { if (id == mine) continue; QueryThreadCycleTime(h, out var c); double m = each.TryGetValue(id, out var b) && c > b ? (c - b) / hz : 0; each[id] = c; if (m > 0) sum[id] = sum.GetValueOrDefault(id) + m; if (m > 2) l.Add((m, id)); } return string.Join(" ", l.OrderByDescending(x => x.Item1).Take(3).Select(x => $"[{Name(x.Item2)} {x.Item1:0.0}]")); }
            CompositionTarget.Rendering += (_, e) =>
            {
                if (what == "") return; var t = ((RenderingEventArgs)e).RenderingTime; if (t == seen5) return; seen5 = t; double now = sw.Elapsed.TotalMilliseconds; var (u1, p1, g1) = (Ui(), Whole(), GC.CollectionCount(0)); at++; var busy = Busy(); bool moving = now - from < (open ? 340 : 250);
                if (was >= 0) { if (moving) n++; double d = now - was; if (moving && what[0] != '暖') { all.Add(d); work += (p1 - p > 1e12 ? 0 : p1 - p - (u1 - u)) / hz; lots += (u1 - u) / hz; } if (moving && d > 18) slow.Add($"{what,-12} 第 {at,2} 格 在 {was - from,4:0}ms　長 {d,5:0.0}　畫面執行緒忙 {(u1 - u) / hz,5:0.0}　其他執行緒忙 {(p1 - p - (u1 - u)) / hz,5:0.0}　回收 {g1 - g}　{busy}"); } (was, u, p, g) = (now, u1, p1, g1);
            };
            for (int k = 0; k < 13; k++) foreach (var id in new[] { Tab.System, Tab.Control, Tab.Shelf, Tab.Today })
            {
                was = -1; at = 0; from = sw.Elapsed.TotalMilliseconds; open = true; what = (k == 0 ? "暖身 " : "開 ") + id; Open(id); double sync = sw.Elapsed.TotalMilliseconds - from; if (sync > 12) slow.Add($"{what,-12} 展開那一下 {sync:0.0}ms"); await Task.Delay(450); keepUntil = default; was = -1; at = 0; from = sw.Elapsed.TotalMilliseconds; open = false; what = (k == 0 ? "暖身 " : "收 ") + id; Settle(); await Task.Delay(400); what = "";
            }
            o.Add($"總格數 {n}，超過 18ms 的 {slow.Count(s => !s.StartsWith("暖身"))}（不含第一輪）"); o.AddRange(slow); all.Sort(); o.Insert(0, $"平均 {all.Average():0.0}　最慢一成 {all[all.Count * 9 / 10]:0.0}　最慢百分之二 {all[all.Count * 98 / 100]:0.0}　最慢 {all[^1]:0.0}　超過 18ms {all.Count(x => x > 18)}/{all.Count}　每格忙：畫面 {lots / all.Count:0.00} 其他 {work / all.Count:0.00}"); o.Add("總共最忙的：" + string.Join("、", sum.OrderByDescending(x => x.Value).Take(6).Select(x => $"{Name(x.Key)} {x.Value:0}ms"))); File.WriteAllLines(Path.Combine(dir, "smooth.txt"), o); return;
        }
        if (Environment.GetEnvironmentVariable("DI_SHORT") == "1")
        {
            var cores = new Dictionary<uint, int>(); CompositionTarget.Rendering += (_, _) => { uint c = GetCurrentProcessorNumber(); cores[c] = cores.GetValueOrDefault(c) + 1; };
            double Mine() { using var me = Process.GetCurrentProcess(); uint id = GetCurrentThreadId(); foreach (ProcessThread x in me.Threads) if (x.Id == id) return x.TotalProcessorTime.TotalMilliseconds; return 0; } double All() { using var me = Process.GetCurrentProcess(); return me.TotalProcessorTime.TotalMilliseconds; }
            var every = new List<double>(); frames = 0; double u0 = Mine(), p0 = All(), open = 0; for (int k = 0; k < 3; k++) foreach (var id in new[] { Tab.System, Tab.Control, Tab.Shelf, Tab.Today }) { gaps.Clear(); last = -1; on = true; Open(id); await Task.Delay(420); on = false; if (k > 0) every.AddRange(gaps); keepUntil = default; double c = sw.Elapsed.TotalMilliseconds; Settle(); await Task.Delay(420); }
            every.Sort(); int big = cores.Where(x => x.Key < 8).Sum(x => x.Value), few = cores.Where(x => x.Key >= 8).Sum(x => x.Value); o.Add($"大核 {100.0 * big / (big + few):0}%　格數 {every.Count}　平均 {every.Average():0.0}ms　中間 {every[every.Count / 2]:0.0}　最慢一成 {every[every.Count * 9 / 10]:0.0}　最慢 {every[^1]:0.0}　超過 20ms {every.Count(x => x > 20)}　總格數 {frames}　每格：排版 {(Mine() - u0) / frames:0.00}ms 繪圖 {(All() - p0 - Mine() + u0) / frames:0.00}ms"); File.WriteAllLines(Path.Combine(dir, "smooth.txt"), o); return;
        }
        if (Environment.GetEnvironmentVariable("DI_SHORT") != "4") foreach (var t in tabs) await Run("展開 " + t.Name, () => Open(t.Id));
        // 真的用滑鼠時：碰到先準備，130 毫秒後才展開
        warmTest = true; if (Environment.GetEnvironmentVariable("DI_SHORT") != "4") foreach (var id in new[] { Tab.System, Tab.Control, Tab.Shelf }) { tab = id; for (int k = 0; k < 2; k++) { tab = id; var w0 = sw.Elapsed.TotalMilliseconds; Warm(); o.Add($"準備 {tabs.First(x => x.Id == id).Name} {sw.Elapsed.TotalMilliseconds - w0:0.0}ms"); await Task.Delay(130); await Run("碰到展開", () => Open(null), 420, 1); } } warmTest = false;
        Open(Tab.System); await Task.Delay(500); await Run("收起", () => { keepUntil = default; Settle(); }); foreach (var t in new[] { Tab.Control, Tab.Shelf, Tab.Today, Tab.Search, Tab.Procs }) { Open(Tab.System); await Task.Delay(500); await Run("換頁 " + tabs.First(x => x.Id == t).Name, () => Select(t)); }
        await Run("橫幅", () => ShowPop(new("\uE73E", "測試", "一段文字", Controls.Paint.Green, 30, false, Tab.System)));
        File.WriteAllLines(Path.Combine(dir, "smooth.txt"), o);
    }
}
