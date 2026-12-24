using System.Diagnostics;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 自訂提醒和每種提醒的聲音。
public partial class IslandWindow
{
    readonly RuleWatch watch = new(); double diskFree = double.NaN; bool watching; internal readonly List<string> rung = []; DateTime rangAt;
    string SoundOf(string kind) => cfg.Sounds.GetValueOrDefault(kind, "");
    /// 播一個聲音。重要的一定播，一般的兩秒內只響一次，通知一口氣來很多時才不會吵。
    internal void Ring(string id, bool must = true)
    {
        if (id == "" || cfg.SoundVolume <= 0) return; var now = DateTime.Now; if (!must && now - rangAt < TimeSpan.FromSeconds(2)) return; rangAt = now; if (demo) rung.Add(id); else Sounds.Play(id, cfg.SoundVolume);
    }
    IEnumerable<Rule> Live(params When[] w) => cfg.Rules.Where(r => r.On && r.Ready && (w.Length == 0 || w.Contains(r.When)));

    /// 每秒看一次數字。看程式和硬碟比較花時間，放到背景，而且有人訂了才看。
    void Watch()
    {
        if (cfg.Rules.Count == 0) return; Levels(DateTime.Now, Reading); if (watching) return;
        var apps = ticks % 3 == 0 ? Live(When.AppEnd, When.AppStart).ToArray() : []; bool disk = (ticks % 60 == 0 || double.IsNaN(diskFree)) && Live(When.Disk).Any(); if (apps.Length == 0 && !disk) return; watching = true;
        Task.Run(() => (Apps: apps.Select(r => Running(r.App)).ToArray(), Disk: disk ? Free() : diskFree)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            watching = false; if (t.Exception != null) { Log.Write("自訂提醒", t.Exception); return; } diskFree = t.Result.Disk; for (int i = 0; i < apps.Length; i++) SawApp(apps[i], t.Result.Apps[i]);
        }));
    }
    static bool Running(string app) { var all = Process.GetProcessesByName(app); foreach (var p in all) p.Dispose(); return all.Length > 0; }
    static double Free() { try { return new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace / 1073741824.0; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return double.NaN; } }
    double Reading(When w) => w switch { When.Ram => sys.Ram, When.Cpu => sys.Cpu, When.Gpu => sys.Gpu >= 0 ? sys.Gpu : double.NaN, When.GpuTemp => sys.GpuTemp >= 0 ? sys.GpuTemp : double.NaN, When.Ping => sys.PingMs >= 0 ? sys.PingMs : double.NaN, When.Battery => battery >= 0 && plugged == false ? battery : double.NaN, _ => diskFree };

    void Levels(DateTime now, Func<When, double> read)
    {
        foreach (var r in Live().Where(r => r.Me.Need == 0).ToArray())
            if (read(r.When) is var v && watch.Level(r, v, now))
                Fire(r, r.When switch { When.Ram => $"記憶體用了 {v:0}%", When.Cpu => $"CPU 用了 {v:0}%", When.Gpu => $"GPU 用了 {v:0}%", When.GpuTemp => $"顯示卡 {v:0}°C", When.Ping => $"網路變慢了，{v:0} ms", When.Battery => $"電量剩 {v:0}%", _ => $"系統碟只剩 {v:0.#} GB" }, r.When switch { When.Ram => "看看是哪個程式在吃記憶體", When.Disk => "清一下下載或資源回收筒", _ => r.Tell }, r.When switch { When.Ram => Tab.Procs, When.Cpu or When.Gpu => Tab.Procs, When.Ping => Tab.Net, _ => Tab.System });
    }
    void SawApp(Rule r, bool running) { if (r.On && cfg.Rules.Contains(r) && watch.App(r, running)) Fire(r, r.App + (running ? " 打開了" : " 關掉了"), DateTime.Now.ToString("HH:mm"), Tab.Procs); }
    /// 有人訂了這則通知或下載，就用訂的方式跳，不再跳一般的那一次。
    bool SawNotice(Notice n) { if (Live(When.Notice).FirstOrDefault(r => r.Has(n.App + "\n" + n.Title + "\n" + n.Body)) is not { } r) return false; Fire(r, n.Title == "" ? n.App : n.Title, n.Body == "" ? n.App : n.Body, Tab.Notice); return true; }
    bool SawDownload(string name) { if (Live(When.Download).FirstOrDefault(r => r.Has(name)) is not { } r) return false; Fire(r, "下載完成", name, Tab.Download); return true; }
    internal void Fire(Rule r, string title, string text, Tab to) => Push(new(r.Me.Icon, r.Say == "" ? title : r.Say, r.Say == "" ? text : title, Paint.Orange, 8, r.Loud, to, Sound: r.Sound));
    /// 設定裡按「試一下」。
    internal void TryRule(Rule r) { keepUntil = default; if (look == Look.Full) Settle(); popTimer.Stop(); pops.Clear(); pop = null; Ring(r.Sound); ShowPop(new(r.Me.Icon, r.Say == "" ? r.Tell : r.Say, "提醒會長這樣", Paint.Orange, 4, false, Tab.System)); }

    // ───────── 開發用 ─────────
    internal async Task<string> PokeRules()
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info); void Clear() { popTimer.Stop(); pop = null; pops.Clear(); urgent.Clear(); rung.Clear(); rangAt = default; keepUntil = default; Settle(); } Clear(); await Task.Delay(300);
        var ram = new Rule { When = When.Ram, Value = "90", Hold = 10, Sound = "drop" }; cfg.Rules = [ram]; var t = DateTime.Now; double v = 95; void Go(double sec) => Levels(t.AddSeconds(sec), _ => v);
        Go(0); Go(5); Check("還沒撐到十秒先不跳", pop == null); v = 80; Go(6); v = 95; Go(7); Go(12); Check("中間降下來就重新算", pop == null); Go(18); Check("撐到了就跳", pop?.Title == "記憶體用了 95%" && rung.SequenceEqual(["drop"]), pop?.Title ?? "沒有"); Clear();
        for (int i = 20; i < 400; i += 10) Go(i); Check("一直很高也只跳一次", pop == null && urgent.Count == 0); v = 89; Go(410); v = 95; Go(420); Go(440); Check("在門檻上下跳動不會一直吵", pop == null); v = 60; Go(450); v = 95; Go(460); Go(475); Check("恢復正常後再滿才會再跳", pop != null); Clear();
        v = double.NaN; cfg.Rules = [new() { When = When.GpuTemp, Value = "80", Hold = 0 }]; Go(600); Go(700); Check("量不到就不跳", pop == null); cfg.Rules = [new() { When = When.Battery, Value = "30", Hold = 0, Say = "快去充電" }]; v = 40; Go(800); bool early = pop != null; v = 25; Go(810); Check("低於才跳，用自己寫的話", !early && pop?.Title == "快去充電" && pop.Text.Contains("25%"), pop?.Text ?? ""); Clear();
        cfg.Rules = [new() { When = When.Cpu, Value = "50", Hold = 0, On = false }]; v = 99; Go(900); Check("關掉的不會跳", pop == null);
        // 程式
        var end = new Rule { When = When.AppEnd, Value = @"C:\Tools\Blender.exe" }; cfg.Rules = [end]; SawApp(end, true); SawApp(end, true); Check("程式還開著不跳", pop == null && end.App == "Blender"); SawApp(end, false); Check("程式關掉就跳", pop?.Title == "Blender 關掉了"); Clear(); SawApp(end, false); Check("關掉之後不重複跳", pop == null);
        var start = new Rule { When = When.AppStart, Value = "game" }; cfg.Rules = [start]; SawApp(start, false); SawApp(start, true); Check("程式打開就跳", pop?.Title == "game 打開了"); Clear(); Check("真的查得到程式在不在", Running(Process.GetCurrentProcess().ProcessName) && !Running("沒有這個程式qq")); double free = Free(); Check("硬碟剩多少", free is > 0 and < 1e6, $"{free:0.0} GB");
        // 通知和下載：重要的在專注時也要跳
        cfg.Rules = [new() { When = When.Notice, Value = "媽媽", Sound = "alarm" }, new() { When = When.Notice }, new() { When = When.Download, Value = ".zip", Loud = false }]; timer.Start(Pomodoro, TimeSpan.FromMinutes(5)); Check("沒有那個字就照平常", !SawNotice(new(1, "Discord", "同學", "在嗎", DateTimeOffset.Now)) && pop == null); Check("專注時重要的字照樣跳", SawNotice(new(2, "LINE", "媽媽", "回家吃飯", DateTimeOffset.Now)) && pop?.Text == "回家吃飯" && rung.SequenceEqual(["alarm"])); Clear();
        Check("下載名稱對得上才算", !SawDownload("a.pdf") && SawDownload("a.ZIP")); Check("不重要的專注時先收著", pop == null && rung.Count == 0); timer.Stop(); Clear();
        // 聲音
        cfg.Sounds = new() { ["Notice"] = "ding", ["Timer"] = "" }; Push(new("", "a", "", Paint.Yellow, 3, false, Tab.Notice, Sound: SoundOf("Notice"))); Push(new("", "b", "", Paint.Yellow, 3, false, Tab.Notice, Sound: SoundOf("Notice"))); Check("一次來很多只響一聲", rung.SequenceEqual(["ding"])); Clear(); TimerDone(); Check("選沒有聲音就不響", pop != null && rung.Count == 0); Clear(); cfg.SoundVolume = 0; Ring("alarm"); Check("音量 0 不響", rung.Count == 0); cfg.SoundVolume = 70;
        cfg.Sounds = new Settings().Sounds; TimerDone(); Check("預設計時結束有聲音", rung.SequenceEqual(["win"])); cfg.Rules = []; Clear(); await Task.Delay(300); return string.Join("\n", o);
    }
}
