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
    internal string ActiveHotkey { get; private set; } = "";
    internal AiService Ai => ai; internal WeatherService WeatherInfo => weather;

    public void OpenSettings()
    {
        if (settings != null) { settings.Activate(); return; }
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
        MBar.Background = Tint(Paint.Pink); VBar.Color = Tint(Paint.Green); LBar.Color = Tint(Paint.Yellow); VBar.InvalidateVisual(); LBar.InvalidateVisual();
    }
    static SolidColorBrush? Try(string s) { try { return s == "" ? null : Paint.Of(s); } catch (FormatException) { return null; } }

    internal List<Tab> AllTabs() => cfg.TabOrder.Concat(tabs.Select(t => t.Id)).Distinct().ToList();
    List<Tab> VisibleTabs() { var v = AllTabs().Where(t => !cfg.HiddenTabs.Contains(t)).ToList(); return v.Count > 0 ? v : [Tab.System]; }
    internal int ShownTabs => Tabs.Children.Count;
    void ArrangeTabs() { Tabs.Children.Clear(); foreach (var t in VisibleTabs()) Tabs.Children.Add(tabButtons[t]); }

    string Idle(string key) => key switch
    {
        "Time" => DateTime.Now.ToString("HH:mm"), "Date" => DateTime.Now.ToString("M/d ddd"), "Cpu" => $"CPU {sys.Cpu:0}%", "Gpu" => sys.Gpu >= 0 ? $"GPU {sys.Gpu:0}%" : "", "Temp" => sys.GpuTemp >= 0 ? $"{sys.GpuTemp:0}°" : "",
        "Ram" => $"RAM {sys.Ram:0}%", "Ping" => sys.PingMs >= 0 ? $"{sys.PingMs}ms" : "", "Net" => "↓" + Speed(sys.DownBps), "Battery" => battery >= 0 ? $"電池 {battery}%" : "", "Buds" => blue.Items.FirstOrDefault(b => b.Audio && b.Battery >= 0) is { } b ? $"耳機 {b.Battery}%" : "", "Remind" => NextReminder() is { } r ? $"{Cut(r.Text, 8)} {Reminder.Left(r.At - DateTime.Now)}" : "",
        "Weather" => weather.Now is { } w ? $"{w.Text} {w.Temp:0}°" : "", _ => ""
    };
    internal static readonly (string Key, string Name)[] IdleChoices = [("Time", "時間"), ("Date", "日期"), ("Cpu", "CPU"), ("Gpu", "GPU"), ("Temp", "GPU 溫度"), ("Ram", "記憶體"), ("Ping", "Ping"), ("Net", "下載速度"), ("Battery", "電池"), ("Buds", "耳機電量"), ("Remind", "下個提醒"), ("Weather", "天氣")];

    // ───────── 快捷鍵 ─────────
    /// 設定的組合鍵被別的程式占用時回傳 false。
    internal bool BindHotkey()
    {
        Native.UnregisterHotKey(hwnd, 1); ActiveHotkey = "";
        foreach (var name in cfg.Hotkey != "" ? [cfg.Hotkey] : new[] { "Ctrl+Alt+Space", "Ctrl+Alt+I", "Ctrl+Alt+Q" })
            if (ParseHotkey(name) is { } k && Native.RegisterHotKey(hwnd, 1, k.Mod | 0x4000, k.Vk)) { ActiveHotkey = name; break; }
        AHint.Text = ActiveHotkey == "" ? "問我任何事…" : $"問我任何事…（{ActiveHotkey}）"; return ActiveHotkey != "";
    }
    internal static (uint Mod, uint Vk)? ParseHotkey(string s)
    {
        uint mod = 0; var parts = s.Split('+');
        foreach (var p in parts[..^1]) mod |= p switch { "Alt" => 1u, "Ctrl" => 2u, "Shift" => 4u, "Win" => 8u, _ => 0u };
        return Enum.TryParse<Key>(parts[^1], out var key) && KeyInterop.VirtualKeyFromKey(key) is > 0 and var vk && (mod & 11) != 0 ? (mod, (uint)vk) : null;
    }
    internal void PauseHotkey() => Native.UnregisterHotKey(hwnd, 1);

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
        VMute.Click += (_, _) => { Audio.Muted = !Audio.Muted; ReadControls(); };
        VBar.Changed += (v, _) => { Audio.Volume = v; if (Audio.Muted && v > 0) Audio.Muted = false; VText.Text = $"{v:0}%"; };
        LBar.Changed += (v, _) => { LText.Text = $"{v:0}%"; wantLight = v; PushLight(); };
        Quick("Mic", "\uE720", "麥克風", () => { if (Audio.MicMuted is { } m) Audio.MicMuted = !m; ReadControls(); });
        Quick("Shot", "\uE7A8", "截圖", () => { TuckAway(); Run("ms-screenclip:"); });
        Quick("Task", "\uE9D9", "工作管理員", () => Run("taskmgr.exe"));
        Quick("Lock", "\uE72E", "鎖定電腦", () => Native.LockWorkStation());
        FillShortcuts(); FillPresets(); BuildMorePages();

        TPlay.Click += (_, _) => { timer.Toggle(); RefreshTimer(); }; TAdd.Click += (_, _) => { timer.Add(TimeSpan.FromMinutes(1)); RefreshTimer(); }; TStop.Click += (_, _) => { timer.Stop(); RefreshTimer(); };
        OInput.PreviewMouseLeftButtonDown += (_, _) => StartTyping(OInput); OInput.TextChanged += (_, _) => OHint.Visibility = OInput.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        OInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; AddTodo(); } }; OAdd.Click += (_, _) => AddTodo();
    }

    void Quick(string id, string icon, string name, Action go)
    {
        var s = new StackPanel(); s.Children.Add(new TextBlock { Text = icon, FontFamily = (FontFamily)FindResource("Ico"), FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center }); var n = Txt(name, 11.5, Paint.Dim); n.HorizontalAlignment = HorizontalAlignment.Center; n.Margin = new(0, 5, 0, 0); s.Children.Add(n);
        var b = new Button { Style = (Style)FindResource("Btn"), Background = (Brush)FindResource("Card"), Content = s, Height = 62, Margin = new(3), HorizontalContentAlignment = HorizontalAlignment.Center }; b.Click += (_, _) => go(); quick[id] = b; LQuick.Children.Add(b);
    }

    /// 截圖前先縮回去，免得擋住畫面。
    void TuckAway() { keepUntil = default; if (typing) StopTyping(); Settle(); }
    static bool Run(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); return true; } catch (Exception e) { Log.Write("打不開 " + target, e); return false; } }

    void ReadControls()
    {
        double v = Audio.Volume; bool mute = Audio.Muted; VBar.Value = Math.Max(0, v); VBar.IsEnabled = VMute.IsEnabled = v >= 0;
        if (!VBar.IsMouseCaptured) VText.Text = v < 0 ? "—" : mute ? "靜音" : $"{v:0}%";
        VMute.Content = mute || v == 0 ? "\uE74F" : "\uE767"; VMute.Foreground = mute ? Paint.Red : Paint.Ink; VMute.ToolTip = mute ? "取消靜音" : "靜音";
        var mic = Audio.MicMuted; var s = (StackPanel)quick["Mic"].Content; quick["Mic"].IsEnabled = mic != null;
        ((TextBlock)s.Children[0]).Foreground = mic == true ? Paint.Red : Paint.Green; ((TextBlock)s.Children[1]).Text = mic == null ? "沒有麥克風" : mic == true ? "麥克風已關" : "麥克風開著";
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

    static BitmapSource? ShortcutIcon(string path)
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
        foreach (var (name, min) in new[] { ("番茄鐘", cfg.FocusMinutes), ("休息", cfg.BreakMinutes), ("倒數", 3.0), ("倒數", 10), ("倒數", 30), ("倒數", 60) })
        {
            var b = new Button { Style = (Style)FindResource("Btn"), Background = (Brush)FindResource("Card"), Padding = new(12, 7, 12, 7), Margin = new(0, 0, 6, 6), Content = name == "倒數" ? $"{min:0} 分鐘" : $"{name} {min:0} 分" };
            b.Click += (_, _) => { timer.Start(name, TimeSpan.FromMinutes(min)); RefreshTimer(); }; LPreset.Children.Add(b);
        }
    }

    void RefreshTimer()
    {
        bool on = timer.Active; LPreset.Visibility = on ? Visibility.Collapsed : Visibility.Visible; TButtons.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        TLabel.Text = on ? timer.Label : "要計時多久？"; TInfo.Text = !on ? "番茄鐘的長度可以在設定裡改" : timer.Paused ? "暫停中" : $"{DateTime.Now + timer.Remaining:HH:mm} 結束";
        TPlay.Content = timer.Paused ? "\uE768" : "\uE769"; TPlay.ToolTip = timer.Paused ? "繼續" : "暫停";
        TDial.Set(on ? 100 * timer.Remaining / timer.Total : 0, on ? Clock(timer.Remaining) : "0:00", Tint(Paint.Red));
    }

    // ───────── 今天 ─────────
    void RefreshToday()
    {
        DDate.Text = DateTime.Now.ToString("M 月 d 日"); DWeek.Text = DateTime.Now.ToString("dddd");
        var w = weather.Now; WIcon.Text = w?.Icon ?? ""; WIcon.Visibility = w == null ? Visibility.Collapsed : Visibility.Visible; WTemp.Visibility = WIcon.Visibility; if (w != null) WIcon.Foreground = Paint.Of(w.Color);
        WTemp.Text = w == null ? "" : $"{w.Place} {w.Temp:0}°"; WInfo.Text = w != null ? $"{w.Text} · {w.Low:0}~{w.High:0}° · 降雨 {w.Rain}%" : cfg.City.Trim() == "" ? "在設定裡填城市就會顯示天氣" : weather.Status != "" ? weather.Status : "讀取天氣中…";
    }

    void AddTodo()
    {
        var s = OInput.Text.Trim(); if (s == "") return;
        OInput.Clear(); cfg.Todos.Insert(cfg.Todos.FindIndex(t => t.Done) is >= 0 and var i ? i : cfg.Todos.Count, new() { Text = s }); cfg.Save(); FillTodos(); Refit();
    }

    void FillTodos()
    {
        LTodo.Children.Clear(); if (cfg.Todos.Count == 0) { LTodo.Children.Add(new TextBlock { Text = "今天沒有待辦，好好休息", Foreground = Paint.Dim, TextAlignment = TextAlignment.Center, Margin = new(0, 14, 0, 14) }); return; }
        foreach (var d in cfg.Todos.ToArray())
        {
            var p = new DockPanel(); var x = new Button { Style = (Style)FindResource("IconBtn"), Content = "\uE711", FontSize = 11, Width = 28, Height = 28, Foreground = Paint.Dim, ToolTip = "刪除" }; DockPanel.SetDock(x, Dock.Right); p.Children.Add(x);
            x.Click += (_, _) => { cfg.Todos.Remove(d); cfg.Save(); FillTodos(); Refit(); };
            var row = new DockPanel(); row.Children.Add(new TextBlock { Text = d.Done ? "\uE73D" : "\uE739", FontFamily = (FontFamily)FindResource("Ico"), FontSize = 16, Foreground = d.Done ? Paint.Green : Paint.Dim, Margin = new(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = d.Text, TextWrapping = TextWrapping.Wrap, Foreground = d.Done ? Paint.Dim : Paint.Ink, TextDecorations = d.Done ? TextDecorations.Strikethrough : null, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = (Style)FindResource("Btn"), Content = row, Padding = new(8, 5, 8, 5), HorizontalContentAlignment = HorizontalAlignment.Stretch }; p.Children.Add(b);
            b.Click += (_, _) => { d.Done = !d.Done; cfg.Todos = [.. cfg.Todos.Where(t => !t.Done), .. cfg.Todos.Where(t => t.Done)]; cfg.Save(); FillTodos(); };
            LTodo.Children.Add(p);
        }
    }
}
