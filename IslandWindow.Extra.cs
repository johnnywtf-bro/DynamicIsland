using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 自訂外觀、控制、計時器、今天。
public partial class IslandWindow
{
    SettingsWindow? settings; internal event Action? SettingsChanged;
    /// Auto 是沒有自己指定時依序試的組合，被別的程式用走就換下一個。
    internal static readonly (int Id, string Name, string Hint, string[] Auto)[] Keys = [(3, "快速搜尋", "找程式、檔案、計算", ["Ctrl+Alt+F", "Ctrl+Alt+S", "Ctrl+Alt+K"]), (1, "問 AI", "", ["Ctrl+Alt+Space", "Ctrl+Alt+I", "Ctrl+Alt+Q"]), (2, "抓畫面上的文字", "框一塊，再翻譯或解釋", ["Ctrl+Alt+O", "Ctrl+Alt+J", "Ctrl+Alt+Y"]), (6, "截圖標註", "框一塊，畫箭頭、寫字、打馬賽克", ["Ctrl+Alt+A", "Ctrl+Alt+X", "Ctrl+Alt+D"]), (4, "開始和停止錄影", "", ["Ctrl+Alt+R", "Ctrl+Alt+E", "Ctrl+Alt+U"]), (5, "快速筆記", "記一行就存成文字檔", ["Ctrl+Alt+N", "Ctrl+Alt+W", "Ctrl+Alt+B"])];
    internal readonly Dictionary<int, string> HotkeyOf = new(); internal string SnipHotkey => HotkeyOf.GetValueOrDefault(2, "");
    internal string WantKey(int id) => id switch { 1 => cfg.Hotkey, 2 => cfg.HotkeySnip, 3 => cfg.HotkeySearch, 5 => cfg.HotkeyNote, 6 => cfg.HotkeyMark, _ => cfg.HotkeyRecord };
    internal void SetKey(int id, string s) { if (id == 1) cfg.Hotkey = s; else if (id == 2) cfg.HotkeySnip = s; else if (id == 3) cfg.HotkeySearch = s; else if (id == 5) cfg.HotkeyNote = s; else if (id == 6) cfg.HotkeyMark = s; else cfg.HotkeyRecord = s; }
    internal AiService Ai => ai; internal WeatherService WeatherInfo => weather;

    public void OpenSettings()
    {
        if (settings != null) { if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal; settings.Activate(); return; }
        settings = new SettingsWindow(cfg, this); settings.Closed += (_, _) => { settings = null; cfg.Save(); };
        // 放在動態島旁邊、不蓋住它：挑空間大的那一側，視窗配合空間縮窄；真的放不下就靠螢幕邊
        var area = SystemParameters.WorkArea; double k = cfg.Scale / 100, mid = Left + Width / 2, half = 253 * k, onRight = area.Right - mid - half, onLeft = mid - half - area.Left;
        bool right = onRight >= onLeft; settings.Width = Math.Clamp(Math.Max(onRight, onLeft) - 6, settings.MinWidth, 580); settings.Height = Math.Min(620, area.Height - 20);
        settings.Left = right ? Math.Min(mid + half + 3, area.Right - settings.Width) : Math.Max(area.Left, mid - half - 3 - settings.Width); settings.Top = area.Top + 6;
        settings.Show(); if (!demo) settings.Activate();
    }

    // ───────── 外觀 ─────────
    SolidColorBrush? accent;
    Brush Tint(Brush own) => accent ?? own;
    void Theme()
    {
        accent = Try(cfg.Accent); var bg = (Try(cfg.Background) ?? Paint.Of("#0A0A0C")).Color;
        bg.A = (byte)Math.Clamp(cfg.Opacity * 2.55, 40, 255); Island.Background = new SolidColorBrush(bg);
        MBar.Background = Tint(Paint.Pink); VBar.Color = Tint(Paint.Green); LBar.Color = Tint(Paint.Yellow); VBar.InvalidateVisual(); XBar.Color = VBar.Color; XBar.InvalidateVisual(); mix.Clear(); LBar.InvalidateVisual();
    }
    static SolidColorBrush? Try(string s) { try { return s == "" ? null : Paint.Of(s); } catch (FormatException) { return null; } }

    /// 組的順序看設定裡的頁面順序；一組裡的頁面全關掉，那組就不顯示。
    internal List<Group> AllGroups() => cfg.TabOrder.Where(t => t != Tab.Remind).Select(GroupOf).Concat(Groups).Distinct().ToList();
    List<Tab> VisibleTabs() { var v = AllGroups().SelectMany(g => g.Pages).Where(t => !cfg.HiddenTabs.Contains(t)).ToList(); return v.Count > 0 ? v : [Tab.System]; }
    internal int ShownTabs => Tabs.Children.Count;
    void ArrangeTabs() { Tabs.Children.Clear(); foreach (var g in VisibleTabs().Select(GroupOf).Distinct()) Tabs.Children.Add(tabButtons[g]); }

    string Idle(string key) => key switch
    {
        "Time" => DateTime.Now.ToString("HH:mm"), "Date" => DateTime.Now.ToString("M/d ddd"), "Cpu" => $"CPU {sys.Cpu:0}%", "Gpu" => sys.Gpu >= 0 ? $"GPU {sys.Gpu:0}%" : "", "Temp" => sys.GpuTemp >= 0 ? $"{sys.GpuTemp:0}°" : "",
        "Ram" => $"RAM {sys.Ram:0}%", "Ping" => sys.PingMs >= 0 ? $"{sys.PingMs}ms" : "", "Net" => "↓" + Speed(sys.DownBps), "Battery" => battery >= 0 ? $"電池 {battery}%" : "", "Buds" => blue.Items.FirstOrDefault(b => b.Audio && b.Battery >= 0) is { } b ? $"耳機 {b.Battery}%" : "", "Remind" => NextReminder() is { } r ? $"{Cut(r.Text, 8)} {Reminder.Left(r.At - DateTime.Now)}" : "",
        "Weather" => weather.Now is { } w ? $"{w.Text} {w.Temp:0}°" : "", _ => ""
    };
    internal static readonly (string Key, string Name)[] IdleChoices = [("Time", "時間"), ("Date", "日期"), ("Cpu", "CPU"), ("Gpu", "GPU"), ("Temp", "GPU 溫度"), ("Ram", "記憶體"), ("Ping", "Ping"), ("Net", "下載速度"), ("Battery", "電池"), ("Buds", "耳機電量"), ("Remind", "下個提醒"), ("Weather", "天氣")];

    // ───────── 快捷鍵 ─────────
    /// 全部重新登記。回傳指定的那一組有沒有成功；自己指定的先登記，自動挑的再避開它們。
    internal bool BindHotkey(int asked = 1)
    {
        PauseHotkey(); HotkeyOf.Clear();
        foreach (var (id, _, _, auto) in Keys.OrderBy(k => WantKey(k.Id) == ""))
            foreach (var name in WantKey(id) is { Length: > 0 } own ? [own] : auto)
                if (!HotkeyOf.ContainsValue(name) && ParseHotkey(name) is { } k && Native.RegisterHotKey(hwnd, id, k.Mod | 0x4000, k.Vk)) { HotkeyOf[id] = name; break; }
        string Tip(int id) => HotkeyOf.TryGetValue(id, out var k) ? $"（{k}）" : ""; ASnip.ToolTip = "框選畫面，抓出文字再翻譯或解釋" + Tip(2); AHint.Text = "問我任何事…" + Tip(1); SHint.Text = "找程式、檔案，或直接打算式" + Tip(3); quick["Shot"].ToolTip = "框一塊，畫箭頭、寫字、打馬賽克" + Tip(6); QHint.Text = "記一行，按 Enter 就存好" + Tip(5); return HotkeyOf.ContainsKey(asked);
    }
    internal static (uint Mod, uint Vk)? ParseHotkey(string s)
    {
        uint mod = 0; var parts = s.Split('+');
        foreach (var p in parts[..^1]) mod |= p switch { "Alt" => 1u, "Ctrl" => 2u, "Shift" => 4u, "Win" => 8u, _ => 0u };
        return Enum.TryParse<Key>(parts[^1], out var key) && KeyInterop.VirtualKeyFromKey(key) is > 0 and var vk && (mod & 11) != 0 ? (mod, (uint)vk) : null;
    }
    internal void PauseHotkey() { foreach (var k in Keys) Native.UnregisterHotKey(hwnd, k.Id); }

    // ───────── 電池 ─────────
    int battery = -1; bool? plugged; bool lowWarned;
    void Power()
    {
        if (ticks % 3 != 1) return;
        var (p, ac) = Battery.Read(); battery = p; if (p < 0) return;
        if (cfg.PopBattery && plugged != null && plugged != ac) Push(new(ac ? "\uEBB5" : "\uE83F", ac ? "開始充電" : "改用電池", $"電量 {p}%", ac ? Paint.Green : Paint.Yellow, cfg.PopSeconds * .75, false, Tab.System));
        plugged = ac; if (ac || p > cfg.BatteryWarn + 3) lowWarned = false;
        else if (p <= cfg.BatteryWarn && !lowWarned) { lowWarned = true; if (cfg.PopBattery) Push(new("\uE851", $"電量只剩 {p}%", "該接上充電器了", Paint.Red, 6, true, Tab.System)); }
    }

    // ───────── 控制 ─────────
    readonly Dictionary<string, Button> quick = new(); double wantLight = -1; bool lightBusy;
    void BuildNewPages()
    {
        VMute.Click += (_, _) => FlipMute();
        VBar.Changed += (v, _) => SetVolume(v);
        LBar.Changed += (v, _) => { LText.Text = $"{v:0}%"; wantLight = v; PushLight(); };
        Quick("Mic", "\uE720", "麥克風", FlipMic);
        Quick("Shot", "\uE7A8", "截圖標註", StartMark);
        Quick("Rec", "\uE7C8", "錄影", () => Select(Tab.Record));
        Quick("Task", "\uE9D9", "工作管理員", () => Run("taskmgr.exe"));
        Quick("Lock", "\uE72E", "鎖定電腦", () => Native.LockWorkStation());
        FillShortcuts(); FillPresets(); BuildMorePages(); BuildPlusPages(); BuildLinkPages(); FillScenes();

        TPlay.Click += (_, _) => { timer.Toggle(); RefreshTimer(); }; TAdd.Click += (_, _) => { timer.Add(TimeSpan.FromMinutes(1)); RefreshTimer(); }; TStop.Click += (_, _) => { timer.Stop(); RefreshTimer(); Refit(); };
    }

    void Quick(string id, string icon, string name, Action go)
    {
        var s = new StackPanel(); s.Children.Add(new TextBlock { Text = icon, FontFamily = (FontFamily)FindResource("Ico"), FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center }); var n = Txt(name, 11.5, Paint.Dim); n.HorizontalAlignment = HorizontalAlignment.Center; n.Margin = new(0, 5, 0, 0); s.Children.Add(n);
        var b = new Button { Style = (Style)FindResource("Btn"), Background = (Brush)FindResource("Card"), Content = s, Height = 62, Margin = new(3), HorizontalContentAlignment = HorizontalAlignment.Center }; b.Click += (_, _) => go(); quick[id] = b; LQuick.Children.Add(b);
    }

    /// 截圖前先縮回去，免得擋住畫面。
    void TuckAway() { keepUntil = default; if (typing) StopTyping(); Settle(); }
    static bool Run(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); return true; } catch (Exception e) { Log.Write("打不開 " + target, e); return false; } }

    // 問 Windows 音量在電腦忙的時候要一百毫秒，所以讀和寫都在背景做，畫面先照使用者按的變
    double volume = -1, wantVolume = -1; bool muted, soundBusy, soundReading; bool? wantMute, micMuted; int soundTurn;
    void SetVolume(double v) { volume = wantVolume = v; if (muted && v > 0) { muted = false; wantMute = false; } DrawSound(); PushSound(); }
    void FlipMute() { muted = !muted; wantMute = muted; DrawSound(); PushSound(); }
    async void FlipMic() { if (micMuted is not { } m) return; micMuted = !m; soundTurn++; DrawMic(); await Task.Run(() => Audio.MicMuted = !m); soundTurn++; }
    /// 拖拉時只送最後一個值。
    async void PushSound()
    {
        soundTurn++; if (soundBusy) return; soundBusy = true;
        while (wantVolume >= 0 || wantMute != null) { var (v, m) = (wantVolume, wantMute); wantVolume = -1; wantMute = null; await Task.Run(() => { if (m == true) Audio.Muted = true; if (v >= 0) Audio.Volume = v; if (m == false) Audio.Muted = false; }); }
        soundBusy = false; soundTurn++;
    }
    async Task ReadSound()
    {
        if (soundReading) return; soundReading = true; int turn = soundTurn; try { var (v, m, mic) = await Task.Run(() => (Audio.Volume, Audio.Muted, Audio.MicMuted)); if (turn != soundTurn || soundBusy) return; (volume, muted, micMuted) = (v, m, mic); DrawSound(); DrawMic(); } finally { soundReading = false; } // 讀的時候使用者又調了，就不要用舊的蓋掉
    }
    void DrawSound()
    {
        foreach (var (bar, text, b, all) in new[] { (VBar, VText, VMute, "靜音"), (XBar, XText, XMute, "全部靜音") })
        {
            bar.Value = Math.Max(0, volume); bar.IsEnabled = b.IsEnabled = volume >= 0; text.Text = volume < 0 ? "—" : muted ? "靜音" : $"{volume:0}%";
            b.Content = muted || volume == 0 ? "\uE74F" : "\uE767"; b.Foreground = muted ? Paint.Red : Paint.Ink; b.ToolTip = muted ? "取消靜音" : all;
        }
    }
    void DrawMic()
    {
        var s = (StackPanel)quick["Mic"].Content; quick["Mic"].IsEnabled = micMuted != null; ((TextBlock)s.Children[0]).Foreground = micMuted == true ? Paint.Red : Paint.Green; ((TextBlock)s.Children[1]).Text = micMuted == null ? "沒有麥克風" : micMuted == true ? "麥克風已關" : "麥克風開著";
    }

    void ReadControls()
    {
        _ = ReadSound();
        if (LBar.IsMouseCaptured || lightBusy) return;
        Task.Run(Brightness.Get).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (LBar.IsMouseCaptured || lightBusy) return;
            LRow.Visibility = t.Result < 0 ? Visibility.Collapsed : Visibility.Visible; LBar.Value = t.Result; LText.Text = $"{t.Result:0}%";
            if (tab == Tab.Control && look == Look.Full) Refit();
        }));
    }

    /// 拖拉時只送最後一個值，WMI 跟不上每一格。
    async void PushLight()
    {
        if (lightBusy) return; lightBusy = true;
        while (wantLight >= 0) { var v = wantLight; wantLight = -1; await Task.Run(() => Brightness.Set(v)); }
        lightBusy = false;
    }

    internal void FillShortcuts()
    {
        LShort.Children.Clear();
        foreach (var c in cfg.Shortcuts.Take(12))
        {
            var s = new StackPanel(); FrameworkElement icon = ShortcutIcon(c.Target) is { } img ? new Image { Source = img, Width = 26, Height = 26 } : new TextBlock { Text = c.Target.Contains("://") ? "\uE774" : "\uE8B7", FontFamily = (FontFamily)FindResource("Ico"), FontSize = 21, Height = 26, Foreground = Paint.Cyan, HorizontalAlignment = HorizontalAlignment.Center };
            s.Children.Add(icon); var n = Txt(c.Name, 11, Paint.Dim); n.HorizontalAlignment = HorizontalAlignment.Center; n.Margin = new(0, 4, 0, 0); s.Children.Add(n);
            var b = new Button { Style = (Style)FindResource("Btn"), Content = s, Padding = new(2, 6, 2, 6), Margin = new(3), ToolTip = c.Target, HorizontalContentAlignment = HorizontalAlignment.Center };
            b.Click += (_, _) => { if (!Run(c.Target)) n.Text = "打不開"; }; LShort.Children.Add(b);
        }
        var add = new Button { Style = (Style)FindResource("IconBtn"), Width = double.NaN, Height = 54, Margin = new(3), Content = "\uE710", Foreground = Paint.Dim, ToolTip = "新增捷徑" };
        add.Click += (_, _) => { OpenSettings(); settings!.Go("捷徑"); }; if (cfg.Shortcuts.Count < 12) LShort.Children.Add(add);
    }

    static readonly Dictionary<string, BitmapSource?> iconCache = new(StringComparer.OrdinalIgnoreCase);
    static BitmapSource? ShortcutIcon(string path) { if (iconCache.TryGetValue(path, out var hit)) return hit; if (iconCache.Count > 200) iconCache.Clear(); return iconCache[path] = LoadIcon(path); }
    static BitmapSource? LoadIcon(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var i = System.Drawing.Icon.ExtractAssociatedIcon(path); if (i == null) return null;
            var b = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b;
        }
        catch (Exception e) { Log.Write("捷徑圖示", e); return null; }
    }

    // ───────── 計時器 ─────────
    void FillPresets()
    {
        LPreset.Children.Clear();
        foreach (var (name, min) in new[] { (Pomodoro, cfg.FocusMinutes), ("休息", cfg.BreakMinutes), ("倒數", 3.0), ("倒數", 10), ("倒數", 30), ("倒數", 60) })
        {
            var b = new Button { Style = (Style)FindResource("Btn"), Background = (Brush)FindResource("Card"), Padding = new(12, 7, 12, 7), Margin = new(0, 0, 6, 6), Content = name == "倒數" ? $"{min:0} 分鐘" : $"{name} {min:0} 分" };
            b.Click += (_, _) => { StartTimer(name, min); }; LPreset.Children.Add(b);
        }
    }

    void RefreshTimer()
    {
        bool on = timer.Active; LPreset.Visibility = on ? Visibility.Collapsed : Visibility.Visible; TButtons.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        TLabel.Text = on ? timer.Label : "要計時多久？"; TInfo.Text = !on ? "番茄鐘的長度可以在設定裡改" : timer.Paused ? "暫停中" : $"{DateTime.Now + timer.Remaining:HH:mm} 結束" + (Focusing && held > 0 ? $"　先收著 {held} 則通知" : "");
        TFocus.Content = "專注模式：" + (cfg.FocusMode ? "開" : "關"); TFocus.Foreground = cfg.FocusMode ? Paint.Green : Paint.Dim; Show(TFocus, !on || timer.Label == Pomodoro);
        TPlay.Content = timer.Paused ? "\uE768" : "\uE769"; TPlay.ToolTip = timer.Paused ? "繼續" : "暫停";
        SFocus.Text = $"今天專注 {Mins(stats.Focus(1))}\n這七天 {Mins(stats.Focus(7))}"; SFocusBars.Set(stats.FocusDays(), Tint(Paint.Red));
        TDial.Set(on ? 100 * timer.Remaining / timer.Total : 0, on ? Clock(timer.Remaining) : "0:00", Tint(Paint.Red));
    }

    // ───────── 今天 ─────────
    void RefreshToday()
    {
        DDate.Text = DateTime.Now.ToString("M 月 d 日"); DWeek.Text = DateTime.Now.ToString("dddd");
        var w = weather.Now; WIcon.Text = w?.Icon ?? ""; WIcon.Visibility = w == null ? Visibility.Collapsed : Visibility.Visible; WTemp.Visibility = WIcon.Visibility; if (w != null) WIcon.Foreground = Paint.Of(w.Color);
        WTemp.Text = w == null ? "" : $"{w.Place} {w.Temp:0}°"; WInfo.Text = w != null ? $"{w.Text} · {w.Low:0}~{w.High:0}° · 降雨 {w.Rain}%" : cfg.City.Trim() == "" ? "在設定裡填城市就會顯示天氣" : weather.Status != "" ? weather.Status : "讀取天氣中…";
    }
}
