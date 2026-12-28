using DynamicIsland.Services;

namespace DynamicIsland;

public partial class App : Application
{
    Mutex? one; IslandWindow? win; Tray? tray;
    readonly CancellationTokenSource stop = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // 介面是中文，日期也固定用中文格式，不受 Windows 語言影響（不然英文系統會出現「12/25 Fri」）
        var zh = System.Globalization.CultureInfo.GetCultureInfo("zh-TW"); System.Globalization.CultureInfo.DefaultThreadCurrentCulture = Thread.CurrentThread.CurrentCulture = zh;
        if (e.Args is ["--fps-helper", var pipe]) { Shutdown((int)FpsHelper.Run(pipe)); return; }
        if (e.Args is ["--selftest", var blocked] && !Environment.ProcessPath!.Contains("DynamicIsland-build")) { File.WriteAllText(blocked, "只能在編譯資料夾裡測，才不會動到使用者的設定檔"); Shutdown(9); return; }
        if (e.Args is ["--selftest", var report]) { Shutdown(SelfTest.Run(report)); return; }

        if (e.Args is ["--selftest-music", var tune]) { Shutdown(MusicTest.Run(tune)); return; }
        if (e.Args is ["--selftest-stitch", var sew]) { Shutdown(SelfTest.RunStitch(sew)); return; }
        if (e.Args is ["--selftest-cost", var cost]) { Shutdown(SelfTest.RunCost(cost)); return; }
        if (e.Args is ["--selftest-record", var rec]) { Shutdown(SelfTest.RunRecord(rec)); return; }
        if (e.Args is ["--selftest-files", var fdir]) { Shutdown(SelfTest.RunFiles(fdir)); return; }
        if (e.Args is ["--selftest-link", var ldir]) { Shutdown(SelfTest.RunLink(ldir)); return; }
        if (e.Args is ["--selftest-online", var on]) { Shutdown(SelfTest.RunOnline(on)); return; }
        if (e.Args is ["--selftest-ai", var ans]) { Shutdown(SelfTest.RunAi(ans)); return; }

        AppDomain.CurrentDomain.UnhandledException += (_, x) => Log.Write("未處理的錯誤", x.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, x) => { Log.Write("介面錯誤", x.Exception); x.Handled = true; };

        // 已經開著時再開一次＝把它展開；--quit＝請它存檔後結束（更新程式時用）
        bool leave = e.Args is ["--quit"];
        if (e.Args.Length == 0 || leave)
        {
            if (EventWaitHandle.TryOpenExisting(leave ? "DynamicIsland.quit" : "DynamicIsland.open", out var signal))
            {
                signal.Set(); signal.Dispose();
                if (leave) for (int i = 0; i < 50 && Mutex.TryOpenExisting("DynamicIsland.single", out var m); i++) { m.Dispose(); Thread.Sleep(100); }
                Shutdown(); return;
            }
            if (leave) { Shutdown(); return; }
        }

        // 只有一個小視窗，用 CPU 畫就夠了；不碰顯示卡，獨立顯卡才睡得著，也省記憶體
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        one = new Mutex(true, "DynamicIsland.single", out var first);
        if (!first && e.Args is not ["--shots", _]) { Shutdown(); return; }

        Settings.ReadOnly = e.Args is ["--shots", _];
        var cfg = Settings.Load(); if (Settings.ReadOnly) cfg = new();
        Controls.Paint.Use(Services.Shade.Make(cfg), cfg, true); win = new IslandWindow(cfg, stop.Token);
        tray = new Tray(cfg, win, () => Quit("右下角選單"));
        win.Show(); SessionEnding += (_, _) => { Log.Write("結束：Windows 關機或登出"); win.CleanUp(); }; // 關機、登出前把設定、紀錄和錄到一半的影片存好
        if (!Settings.ReadOnly) { Listen("DynamicIsland.open", () => win.Open(null)); Listen("DynamicIsland.quit", () => Quit("更新程式")); }
        if (e.Args is ["--shots", var dir]) _ = win.TakeShots(dir).ContinueWith(_ => Dispatcher.Invoke(() => Quit("拍圖")));
    }

    /// 該存的都存好了，直接結束。不等 Windows 元件自己收尾：PDF 元件有時會卡住，程式就會一直關不掉，下次也打不開。
    protected override void OnExit(ExitEventArgs e) { base.OnExit(e); TerminateProcess(-1, (uint)e.ApplicationExitCode); }
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool TerminateProcess(nint process, uint code);

    readonly List<EventWaitHandle> signals = new();
    void Listen(string name, Action go)
    {
        var h = new EventWaitHandle(false, EventResetMode.AutoReset, name); signals.Add(h);
        ThreadPool.RegisterWaitForSingleObject(h, (_, _) => Dispatcher.BeginInvoke(go), null, -1, false);
    }

    /// 記下是誰要求結束的，之後才查得到「怎麼不見了」。
    void Quit(string why) { Log.Write("結束：" + why); stop.Cancel(); win?.CleanUp(); tray?.Dispose(); Shutdown(); }
}
