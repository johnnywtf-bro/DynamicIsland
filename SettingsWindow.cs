using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Controls;

namespace DynamicIsland;

/// 設定視窗。每一項改了就立刻套用到動態島，不用按儲存。
public sealed class SettingsWindow : Window
{
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, in int v, int size);

    readonly Settings cfg; readonly IslandWindow island;
    readonly StackPanel nav = new() { Margin = new(10, 14, 6, 10) }, page = new() { Margin = new(8, 14, 18, 20) };
    readonly ScrollViewer scroll; readonly Dictionary<string, (string Icon, Action Build)> sections;
    readonly DispatcherTimer save = new() { Interval = TimeSpan.FromMilliseconds(400) }; string now = "";

    public SettingsWindow(Settings s, IslandWindow w)
    {
        cfg = s; island = w; Title = "動態島設定"; Width = 580; Height = 620; MinWidth = 400; MinHeight = 380; Background = Paint.Of("#131316"); Foreground = Paint.Ink; FontSize = 13;
        FontFamily = (FontFamily)Application.Current.FindResource("Ui"); WindowStartupLocation = WindowStartupLocation.Manual; UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        sections = new()
        {
            ["外觀"] = ("\uE790", Look), ["膠囊"] = ("\uE7C4", Pill), ["頁面"] = ("\uE8A9", Pages), ["提醒"] = ("\uEA8F", Alerts), ["遊戲"] = ("\uE7FC", Games),
            ["計時與天氣"] = ("\uE916", Daily), ["專注"] = ("\uE7B3", FocusPage), ["情境"] = ("\uE708", ScenePage), ["快捷鍵"] = ("\uE765", HotkeyPage), ["錄影與搜尋"] = ("\uE7C8", RecordPage), ["捷徑"] = ("\uE71B", Shortcuts), ["AI"] = ("\uE8BD", AiPage), ["其他"] = ("\uE712", Other)
        };
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new());
        scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }; Grid.SetColumn(scroll, 1); g.Children.Add(new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }); g.Children.Add(scroll); Content = g;
        save.Tick += (_, _) => { save.Stop(); cfg.Save(); };
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; DwmSetWindowAttribute(h, 20, 1, 4); DwmSetWindowAttribute(h, 35, 0x161313, 4); }; // 深色標題列
        island.SettingsChanged += Redraw; Closed += (_, _) => { island.SettingsChanged -= Redraw; save.Stop(); };
        SizeChanged += (_, _) => { if (narrow != ActualWidth < 540) { narrow = !narrow; Go(now); } }; // 窄的時候左邊只留圖示
        Go("外觀");
    }
    bool narrow;

    void Redraw() { if (now is "提醒" or "計時與天氣" && Keyboard.FocusedElement is not TextBox) Go(now); }

    public void Go(string name)
    {
        bool same = now == name; var at = scroll.VerticalOffset; now = name; nav.Children.Clear(); page.Children.Clear();
        foreach (var (n, (icon, _)) in sections)
        {
            bool on = n == name; var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Glyph(icon, 15, on ? Paint.Cyan : Paint.Dim)); if (!narrow) row.Children.Add(new TextBlock { Text = n, Width = 74, Margin = new(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = on ? Paint.Ink : Paint.Dim, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal });
            var b = Button(row, () => Go(n), on); b.ToolTip = n; System.Windows.Automation.AutomationProperties.SetName(b, n); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new(0, 0, 0, 3); nav.Children.Add(b);
        }
        if (narrow) page.Children.Add(new TextBlock { Text = name, FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new(2, 0, 0, 12) });
        sections[name].Build(); if (same) scroll.ScrollToVerticalOffset(at); else scroll.ScrollToTop();
    }

    /// 套用到動態島，稍等一下再存檔（拉桿拖動時不要每一格都寫硬碟）。
    void Apply() { island.ApplySettings(); save.Stop(); save.Start(); }

    // ───────── 各頁 ─────────
    void Look()
    {
        Head("顏色");
        Swatches("重點色", [("", "彩色"), ("#5AC8FA", "天空藍"), ("#FF6B9E", "粉紅"), ("#32D74B", "綠"), ("#C58BFF", "紫"), ("#FF9F0A", "橘"), ("#F5F5F7", "白")], () => cfg.Accent, v => cfg.Accent = v);
        Swatches("底色", [("#0A0A0C", "黑"), ("#0B1B33", "深藍"), ("#1B1030", "深紫"), ("#0C2418", "墨綠"), ("#331320", "酒紅"), ("#2A2A2E", "深灰")], () => cfg.Background, v => cfg.Background = v);
        Slide("不透明度", 40, 100, 5, "%", () => cfg.Opacity, v => cfg.Opacity = v);
        Head("大小與位置");
        Slide("大小", 70, 150, 5, "%", () => cfg.Scale, v => cfg.Scale = v);
        Slide("離螢幕上緣", 0, 60, 2, " px", () => cfg.TopGap, v => cfg.TopGap = v);
        Toggle("鎖定位置", "打開後就不會不小心拖動", () => cfg.LockPosition, v => cfg.LockPosition = v);
        Row("左右位置", "展開後按住空白處可以拖曳", Button(Text("移回正中央"), () => { cfg.OffsetX = 0; Apply(); }, true));
        Head("動畫"); Toggle("彈跳效果", "", () => cfg.Bouncy, v => cfg.Bouncy = v);
    }

    void Pill()
    {
        Head("平常顯示什麼", "照你點的順序排列，第一個會用粗體");
        Chips(IslandWindow.IdleChoices, k => cfg.IdleItems.Contains(k), k => { if (!cfg.IdleItems.Remove(k)) cfg.IdleItems.Add(k); }, k => cfg.IdleItems.IndexOf(k) + 1);
        Note("播放音樂、下載、計時或玩遊戲時，膠囊會自動換成那件事。天氣要先在「計時與天氣」填城市。");
        Head("展開方式");
        Toggle("滑鼠移上去就展開", "關掉的話要點一下才展開", () => cfg.OpenOnHover, v => cfg.OpenOnHover = v);
        Slide("移上去多久才展開", 0, 1000, 50, " 毫秒", () => cfg.HoverDelay, v => cfg.HoverDelay = v);
    }

    void Pages()
    {
        Head("上方圖示", "用箭頭調整順序，用開關決定要不要顯示");
        var order = island.AllGroups();
        for (int i = 0; i < order.Count; i++)
        {
            int at = i; var g = order[at]; var p = new StackPanel { Orientation = Orientation.Horizontal };
            void Move(int d) { var l = island.AllGroups(); (l[at], l[at + d]) = (l[at + d], l[at]); cfg.TabOrder = l.SelectMany(x => x.Pages).ToList(); Apply(); Go(now); }
            var up = Button(Glyph("\uE70E", 12), () => Move(-1)); up.IsEnabled = at > 0; var down = Button(Glyph("\uE70D", 12), () => Move(1)); down.IsEnabled = at < order.Count - 1;
            up.ToolTip = "往前"; down.ToolTip = "往後"; p.Children.Add(up); p.Children.Add(down);
            CheckBox One(Tab t) => Switch(() => !cfg.HiddenTabs.Contains(t), v => { if (v) cfg.HiddenTabs.Remove(t); else if (!cfg.HiddenTabs.Contains(t)) cfg.HiddenTabs.Add(t); });
            if (g.Pages.Length == 1) { var c = One(g.Pages[0]); c.Margin = new(10, 0, 0, 0); p.Children.Add(c); }
            Row(g.Name, "", p, g.Icon, g.Color);
            if (g.Pages.Length > 1) foreach (var t in g.Pages) { Row(island.tabs.First(x => x.Id == t).Name, "", One(t)); ((Border)page.Children[^1]).Margin = new(28, 0, 0, 5); }
        }
    }

    void Alerts()
    {
        Head("要跳出哪些提醒");
        Toggle("Windows 通知", "", () => cfg.ShowNotifications, v => cfg.ShowNotifications = v);
        Toggle("換歌", "", () => cfg.PopMusic, v => cfg.PopMusic = v);
        Toggle("下載完成", "", () => cfg.PopDownload, v => cfg.PopDownload = v);
        Toggle("遊戲開始和結束", "", () => cfg.PopGame, v => cfg.PopGame = v);
        Toggle("充電和低電量", "", () => cfg.PopBattery, v => cfg.PopBattery = v);
        Toggle("網路斷線和恢復", "", () => cfg.PopNetwork, v => cfg.PopNetwork = v);
        Toggle("複製後跳出按鈕", "網址可以打開、外文可以翻譯、色碼可以看顏色", () => cfg.PopClip, v => cfg.PopClip = v);
        Toggle("藍牙連線、斷線和低電量", "", () => cfg.PopBluetooth, v => cfg.PopBluetooth = v);
        Slide("停留多久", 1, 12, 1, " 秒", () => cfg.PopSeconds, v => cfg.PopSeconds = v);
        Head("警告");
        Slide("顯示卡超過幾度", 60, 100, 1, "°C", () => cfg.GpuWarnTemp, v => cfg.GpuWarnTemp = v);
        Slide("電量低於多少", 5, 50, 5, "%", () => cfg.BatteryWarn, v => cfg.BatteryWarn = v);
        Head("不要跳出來的程式", "在通知頁按鈴鐺就會加到這裡");
        if (cfg.MutedApps.Count == 0) Note("目前沒有");
        foreach (var a in cfg.MutedApps.ToArray()) Row(a, "", Button(Text("恢復"), () => { cfg.MutedApps.Remove(a); Apply(); Go(now); }, true));
    }

    void Games()
    {
        (FullscreenMode, string)[] modes = [(FullscreenMode.Mini, "縮小"), (FullscreenMode.Hide, "隱藏，只跳警告"), (FullscreenMode.Keep, "照常顯示")];
        Head("遊戲全螢幕時"); One(modes, () => cfg.InGame, v => cfg.InGame = v);
        Head("影片全螢幕時"); One(modes, () => cfg.InVideo, v => cfg.InVideo = v);
        Head("休息一下");
        Slide("連續玩多久提醒", 0, 240, 30, " 分", () => cfg.PlayLimit, v => cfg.PlayLimit = v); Note("調到 0 就不提醒。");
        Head("Minecraft");
        Toggle("血量警告", "看畫面上的愛心判斷，不讀遊戲記憶體", () => cfg.MinecraftGuard, v => cfg.MinecraftGuard = v);
        Slide("剩幾顆心時警告", 1, 9, 1, " 顆", () => cfg.MinecraftWarnHearts, v => cfg.MinecraftWarnHearts = (int)v);
        Head("其他遊戲", "Steam 和 Minecraft 會自動認得。別的遊戲選它的執行檔，就會開始計時");
        foreach (var x in cfg.ExtraGameProcesses.ToArray()) Row(x, "", Button(Text("移除"), () => { cfg.ExtraGameProcesses.Remove(x); Apply(); Go(now); }, true));
        page.Children.Add(AtLeft(Button(Text("選擇遊戲執行檔…"), () => { if (Pick("執行檔|*.exe") is { } f) { var n = Path.GetFileNameWithoutExtension(f); if (!cfg.ExtraGameProcesses.Contains(n)) cfg.ExtraGameProcesses.Add(n); Apply(); Go(now); } }, true)));
    }

    void Daily()
    {
        Head("計時器");
        Slide("番茄鐘", 5, 90, 5, " 分", () => cfg.FocusMinutes, v => cfg.FocusMinutes = v);
        Slide("休息", 1, 30, 1, " 分", () => cfg.BreakMinutes, v => cfg.BreakMinutes = v);
        Toggle("時間到時發出聲音", "", () => cfg.TimerSound, v => cfg.TimerSound = v);
        Head("天氣", "資料來自免費的 Open-Meteo，只會送出城市名稱和座標。留白就不連線");
        Input("城市", "例如：臺北市", () => cfg.City, async v => { cfg.City = v; Apply(); await Task.Run(island.WeatherInfo.Update); island.ApplySettings(); if (now == "計時與天氣") Go(now); });
        if (cfg.City.Trim() != "") Note(island.WeatherInfo.Now is { } w ? $"目前：{w.Place} {w.Text} {w.Temp:0}°" : island.WeatherInfo.Status != "" ? island.WeatherInfo.Status : "讀取中…");
    }

    void Shortcuts()
    {
        Head("捷徑", "會出現在「控制」頁，最多 12 個");
        foreach (var c in cfg.Shortcuts.ToArray())
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal }; var name = Box(c.Name, v => { c.Name = v == "" ? c.Name : v; Changed(); }, narrow ? 96 : 120); name.ToolTip = "可以改名稱"; p.Children.Add(name);
            var x = Button(Glyph("\uE74D", 13), () => { cfg.Shortcuts.Remove(c); Changed(); Go(now); }); x.ToolTip = "移除"; p.Children.Add(x); Row(c.Name, c.Target, p);
        }
        if (cfg.Shortcuts.Count == 0) Note("還沒有捷徑");
        if (cfg.Shortcuts.Count >= 12) return;
        Head("新增");
        page.Children.Add(AtLeft(Button(Text("選擇程式或檔案…"), () => { if (Pick("所有檔案|*.*") is { } f) Add(Path.GetFileNameWithoutExtension(f), f); }, true)));
        Input("網址或資料夾", "貼上後按 Enter", () => "", v => { if (v != "") Add(Uri.TryCreate(v, UriKind.Absolute, out var u) && !u.IsFile ? u.Host.Replace("www.", "") : Path.GetFileName(v.TrimEnd('\\')) is { Length: > 0 } n ? n : v, !v.Contains(':') && v.Contains('.') ? "https://" + v : v); });
        void Changed() { island.FillShortcuts(); Apply(); }
        void Add(string n, string t) { cfg.Shortcuts.Add(new() { Name = n, Target = t }); Changed(); Go(now); }
    }

    void HotkeyPage()
    {
        Head("快捷鍵", "在哪個程式裡都能按。按一下右邊的按鈕，再按你想要的組合鍵"); var tip = new TextBlock { FontSize = 12, Foreground = Paint.Orange, TextWrapping = TextWrapping.Wrap, Margin = new(2, 6, 0, 0) };
        foreach (var (id, name, hint, _) in IslandWindow.Keys)
        {
            string Now() => island.HotkeyOf.GetValueOrDefault(id, "沒有可用的"); var key = Button(Text(Now()), () => { }, true); bool wait = false;
            key.Click += (_, _) => { wait = true; island.PauseHotkey(); key.Content = Text("請按組合鍵…"); key.Focus(); };
            key.LostKeyboardFocus += (_, _) => { if (wait) { wait = false; island.BindHotkey(); key.Content = Text(Now()); } };
            key.PreviewKeyDown += (_, e) =>
            {
                if (!wait) return; e.Handled = true; var k = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
                if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
                var m = Keyboard.Modifiers; string old = island.WantKey(id), s = (m.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (m.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + (m.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + (m.HasFlag(ModifierKeys.Windows) ? "Win+" : "") + k; wait = false;
                if (k == Key.Escape) { island.BindHotkey(); tip.Text = ""; }
                else if (IslandWindow.ParseHotkey(s) == null) { island.BindHotkey(); tip.Text = "要搭配 Ctrl、Alt 或 Win 才行"; }
                else { island.SetKey(id, s); if (island.BindHotkey(id)) { tip.Text = ""; Apply(); Go(now); return; } island.SetKey(id, old); island.BindHotkey(); tip.Text = $"{s} 已經被用走了，換一個試試"; }
                key.Content = Text(Now());
            };
            Row(name, hint, key);
        }
        page.Children.Add(tip); page.Children.Add(AtLeft(Button(Text("全部改回自動"), () => { foreach (var k in IslandWindow.Keys) island.SetKey(k.Id, ""); island.BindHotkey(); Apply(); Go(now); }, true)));
    }

    void FocusPage()
    {
        Head("專注模式", "番茄鐘進行時，一般通知先收著，結束後再告訴你。提醒、低電量這類重要的照樣會跳");
        Toggle("番茄鐘開始就進入專注", "", () => cfg.FocusMode, v => cfg.FocusMode = v); Toggle("玩遊戲時提醒我", "", () => cfg.FocusGames, v => cfg.FocusGames = v);
        Row("Windows 自己的彈出通知", "動態島擋不了，要開 Windows 的勿擾", Button(Text("打開設定"), () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true }); } catch (Exception e) { Log.Write("開 Windows 設定", e); } }, true));
        Head("看這些網站時提醒我", "只看瀏覽器的視窗標題，不會記錄"); var extra = cfg.FocusSites.Where(x => Services.FocusGuard.Sites.All(s => s.Key != x)).Select(x => (x, x));
        Chips([.. Services.FocusGuard.Sites, .. extra], k => cfg.FocusSites.Contains(k), k => { if (!cfg.FocusSites.Remove(k)) cfg.FocusSites.Add(k); }, null);
        Input("加別的網站", "打標題裡會出現的字，按 Enter", () => "", v => { if (v != "" && !cfg.FocusSites.Contains(v)) cfg.FocusSites.Add(v); Apply(); Go(now); });
        Head("開這些程式時提醒我"); foreach (var x in cfg.FocusApps.ToArray()) Row(x, "", Button(Text("移除"), () => { cfg.FocusApps.Remove(x); Apply(); Go(now); }, true));
        page.Children.Add(AtLeft(Button(Text("選擇程式…"), () => { if (Pick("執行檔|*.exe") is { } f) { var n = Path.GetFileNameWithoutExtension(f); if (!cfg.FocusApps.Contains(n)) cfg.FocusApps.Add(n); Apply(); Go(now); } }, true)));
    }

    string scene = "";
    void ScenePage()
    {
        Head("情境", "按一下就一起切換，再按一次回到原本的樣子。在「控制」頁和右下角小圖示的選單都能按"); void Again() => Dispatcher.BeginInvoke(() => Go(now));
        var s = cfg.Scenes.FirstOrDefault(x => x.Id == scene) ?? cfg.Scenes.FirstOrDefault(); if (s != null) { Chips([.. cfg.Scenes.Select(x => (x.Id, x.Name))], k => k == s.Id, k => { scene = k; Again(); }, null); }
        if (cfg.Scenes.Count < 10) page.Children.Add(AtLeft(Button(Text("新增情境"), () => { var n = new Services.Scene { Quiet = true }; for (int i = 2; cfg.Scenes.Any(x => x.Name == n.Name); i++) n.Name = $"新情境 {i}"; cfg.Scenes.Add(n); scene = n.Id; Apply(); Go(now); }, true))); if (s == null) return;
        Head(s.Name, island.SceneNow == s ? "正在使用中，改完要關掉再打開才會生效" : ""); Input("名稱", "", () => s.Name, v => { if (v != "") s.Name = v.Length > 12 ? v[..12] : v; Apply(); Again(); });
        var icons = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var g in new[] { "\uE7BE", "\uE7FC", "\uE708", "\uE735", "\uE8D6", "\uE716", "\uE80F", "\uE821" }.Take(narrow ? 5 : 8)) { var b = Button(Glyph(g, 15, s.Icon == g ? Paint.Cyan : Paint.Dim), () => { s.Icon = g; Apply(); Go(now); }, s.Icon == g); b.Padding = new(7, 6, 7, 6); icons.Children.Add(b); } Row("圖示", "", icons);
        Head("聲音"); One([(0, "音量不變"), (1, "靜音"), (2, "調到…")], () => s.Mute ? 1 : s.Volume != null ? 2 : 0, v => { s.Mute = v == 1; s.Volume = v == 2 ? s.Volume ?? 30 : null; Again(); }); if (!s.Mute && s.Volume != null) Slide("音量", 0, 100, 5, "%", () => s.Volume ?? 30, v => s.Volume = v);
        Toggle("關掉麥克風", "", () => s.MicOff, v => s.MicOff = v); Head("螢幕", "只有筆電自己的螢幕能調，外接螢幕多半不支援"); One([(false, "亮度不變"), (true, "調到…")], () => s.Light != null, v => { s.Light = v ? s.Light ?? 50 : null; Again(); }); if (s.Light != null) Slide("亮度", 5, 100, 5, "%", () => s.Light ?? 50, v => s.Light = v);
        Head("通知"); Toggle("動態島的通知先收著", "提醒、低電量這類重要的照樣會跳", () => s.Quiet, v => s.Quiet = v); Row("Windows 自己的彈出通知", "動態島擋不了，要開 Windows 的勿擾", Button(Text("打開設定"), () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true }); } catch (Exception e) { Log.Write("開 Windows 設定", e); } }, true));
        page.Children.Add(AtLeft(Button(Text("刪除這個情境"), async () => { if (island.SceneNow == s) await island.UseScene(null); cfg.Scenes.Remove(s); scene = ""; Apply(); Go(now); }, true)));
    }

    void RecordPage()
    {
        Head("螢幕錄影", "範圍、格式和聲音在「控制 › 錄影」頁選");
        Toggle("不要錄到動態島", "錄影和截圖都看不到它", () => cfg.RecordHideIsland, v => cfg.RecordHideIsland = v);
        string at = cfg.RecordFolder == "" ? Services.Recorder.DefaultFolder : cfg.RecordFolder; Row("存在哪裡", at, Button(Text("換資料夾…"), () => { var d = new Microsoft.Win32.OpenFolderDialog(); if (d.ShowDialog(this) == true) { cfg.RecordFolder = d.FolderName; Apply(); Go(now); } }, true));
        Head("快速搜尋", "找檔案和計算都在自己的電腦上。只有按「用瀏覽器搜尋」才會把字送出去");
        Chips([("https://www.google.com/search?q=", "Google"), ("https://www.bing.com/search?q=", "Bing"), ("https://duckduckgo.com/?q=", "DuckDuckGo")], k => cfg.SearchEngine == k, k => cfg.SearchEngine = k, null);
    }

    void AiPage()
    {
        Head("回答"); Toggle("把回答唸出來", "", () => cfg.SpeakAnswers, v => { cfg.SpeakAnswers = v; island.VoiceIcon(); });
        Head("用哪種 AI", cfg.OnlineAi ? "問題會送到你填的服務，可能要付費。電腦狀態和待辦不會送出去" : "在你的電腦上跑，免費、不上網");
        One([(false, "本機 Ollama"), (true, "線上服務")], () => cfg.OnlineAi, v => { cfg.OnlineAi = v; Dispatcher.BeginInvoke(() => Go(now)); });
        if (cfg.OnlineAi)
        {
            Input("網址", "OpenAI 相容的都可以", () => cfg.OnlineUrl, v => { cfg.OnlineUrl = v; Apply(); Go(now); });
            var k = new PasswordBox { Width = narrow ? 140 : 190, Background = Paint.Of("#1CFFFFFF"), Foreground = Paint.Ink, CaretBrush = Paint.Ink, BorderBrush = Paint.Of("#3AFFFFFF"), Padding = new(6, 5, 6, 5) };
            void KeyDone() { if (k.Password == "") return; cfg.OnlineKey = Services.AiService.Lock(k.Password.Trim()); k.Clear(); Apply(); Go(now); }
            k.LostKeyboardFocus += (_, _) => KeyDone(); k.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; KeyDone(); } };
            Row("金鑰", cfg.OnlineKey == "" ? "還沒填" : "已加密存好，重填就會換掉", k); if (cfg.OnlineKey != "") page.Children.Add(AtLeft(Button(Text("刪除金鑰"), () => { cfg.OnlineKey = ""; Apply(); Go(now); }, true)));
            Input("模型名稱", "可以直接打，或從下面選", () => cfg.OnlineModel, v => { cfg.OnlineModel = v; Apply(); });
        }
        Head("模型"); var box = new StackPanel(); page.Children.Add(box); void Say(string s) { box.Children.Clear(); box.Children.Add(new TextBlock { Text = s, Foreground = Paint.Dim, TextWrapping = TextWrapping.Wrap }); }
        if (cfg.OnlineAi && cfg.OnlineKey == "") Say("填好金鑰後，這裡會列出可以用的模型。"); else { Say("尋找模型中…"); _ = Fill(cfg.OnlineAi); }
        async Task Fill(bool online)
        {
            List<string> all; string none = "Ollama 現在沒開，第一次問問題時會自動啟動，之後這裡就會列出模型。"; try { all = await island.Ai.Models(); } catch (Exception e) { Log.Write("列模型", e); all = []; if (online) none = e is InvalidOperationException ? e.Message : "連不上這個服務，檢查一下網址"; }
            if (all.Count == 0) { Say(none); return; }
            box.Children.Clear(); (string, string)[] list = online ? all.Take(40).Select(m => (m, m)).ToArray() : [("", "自動挑"), .. all.Select(m => (m, m))];
            box.Children.Add(ChipPanel(list, m => (online ? cfg.OnlineModel : cfg.OllamaModel) == m, m => { if (online) cfg.OnlineModel = m; else cfg.OllamaModel = m; }, null));
        }
        Head("截圖抓文字", (island.SnipHotkey == "" ? "" : $"按 {island.SnipHotkey} 就能框選。") + "用 Windows 內建的辨識，不上網"); var langs = Services.ScreenText.Languages();
        if (langs.Count == 0) Note("這台電腦還沒安裝文字辨識，要到 Windows 的語言設定裡加裝。"); else Chips([("", "跟著 Windows"), .. langs], l => cfg.OcrLanguage == l, l => cfg.OcrLanguage = l, null);
    }

    void Other()
    {
        Head("程式"); Toggle("開機自動啟動", "", Tray.AutoStart, Tray.SetAutoStart);
        Toggle("記錄剪貼簿", "只放在記憶體，關掉程式就清空；釘選的會存檔", () => cfg.WatchClipboard, v => cfg.WatchClipboard = v);
        Toggle("檔案拖出去後從暫存區移除", "只是從清單拿掉，原本的檔案不會動", () => cfg.ShelfAutoRemove, v => cfg.ShelfAutoRemove = v);
        Head("網路"); Input("Ping 哪裡", "1.1.1.1", () => cfg.PingHost, v => { cfg.PingHost = v == "" ? "1.1.1.1" : v; Apply(); });
        Head("重新開始"); Row("新手教學", "", Button(Text("再看一次"), island.StartGuide, true)); Row("恢復預設值", "待辦、提醒、捷徑、情境、暫存區和釘選會留著", Button(Text("恢復"), () => { if (MessageBox.Show(this, "要把所有設定恢復成預設值嗎？\n待辦、提醒、捷徑、情境、暫存區和釘選會留著。", "動態島", MessageBoxButton.OKCancel) == MessageBoxResult.OK) { cfg.Reset(); island.BindHotkey(); island.VoiceIcon(); Apply(); Go(now); } }, true));
    }

    // ───────── 零件 ─────────
    static TextBlock Text(string s) => new() { Text = s };
    static TextBlock Glyph(string s, double size, Brush? b = null) => new() { Text = s, FontFamily = (FontFamily)Application.Current.FindResource("Ico"), FontSize = size, Foreground = b ?? Paint.Ink, VerticalAlignment = VerticalAlignment.Center };
    static Button Button(object content, Action go, bool filled = false)
    {
        var b = new Button { Style = (Style)Application.Current.FindResource("Btn"), Content = content, Padding = new(12, 7, 12, 7), Focusable = true, Background = filled ? (Brush)Application.Current.FindResource("CardHot") : Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Click += (_, _) => go(); return b;
    }
    static FrameworkElement AtLeft(FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Left; e.Margin = new(0, 4, 0, 4); return e; }

    void Head(string s, string hint = "")
    {
        page.Children.Add(new TextBlock { Text = s, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new(2, page.Children.Count == 0 || narrow && page.Children.Count == 1 ? 0 : 18, 0, hint == "" ? 8 : 2) });
        if (hint != "") { var n = Note(hint); n.Margin = new(2, 0, 0, 8); }
    }
    TextBlock Note(string s) { var t = new TextBlock { Text = s, FontSize = 12, Foreground = Paint.Dim, TextWrapping = TextWrapping.Wrap, Margin = new(2, 4, 0, 4) }; page.Children.Add(t); return t; }

    void Row(string label, string hint, UIElement control, string icon = "", Brush? color = null)
    {
        var p = new DockPanel(); DockPanel.SetDock(control, Dock.Right); p.Children.Add(control); if (control is FrameworkElement f) f.VerticalAlignment = VerticalAlignment.Center;
        if (icon != "") { var i = Glyph(icon, 16, color); i.Margin = new(0, 0, 12, 0); p.Children.Add(i); }
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 12, 0) }; s.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis });
        if (hint != "") s.Children.Add(new TextBlock { Text = hint, FontSize = 11.5, Foreground = Paint.Dim, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = hint, Margin = new(0, 1, 0, 0) });
        p.Children.Add(s); page.Children.Add(new Border { Background = (Brush)Application.Current.FindResource("Card"), CornerRadius = new(12), Padding = new(14, 7, 10, 7), MinHeight = 46, Margin = new(0, 0, 0, 5), Child = p });
        System.Windows.Automation.AutomationProperties.SetName(control, label);
    }

    CheckBox Switch(Func<bool> get, Action<bool> set) { var c = new CheckBox { Style = (Style)Application.Current.FindResource("Switch"), IsChecked = get(), VerticalAlignment = VerticalAlignment.Center }; c.Checked += (_, _) => { set(true); Apply(); }; c.Unchecked += (_, _) => { set(false); Apply(); }; return c; }
    void Toggle(string label, string hint, Func<bool> get, Action<bool> set) => Row(label, hint, Switch(get, set));

    void Slide(string label, double min, double max, double step, string unit, Func<double> get, Action<double> set)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal }; var n = new TextBlock { Text = get() + unit, Width = 62, TextAlignment = TextAlignment.Right, Foreground = Paint.Dim, VerticalAlignment = VerticalAlignment.Center };
        var b = new SlideBar { Min = min, Max = max, Step = step, Value = get(), Width = narrow ? 100 : 170, Focusable = true }; b.Changed += (v, _) => { set(v); n.Text = v + unit; Apply(); }; p.Children.Add(b); p.Children.Add(n); Row(label, "", p);
    }

    TextBox Box(string text, Action<string> set, double width)
    {
        var t = new TextBox { Text = text, Width = width, Background = Paint.Of("#1CFFFFFF"), Foreground = Paint.Ink, CaretBrush = Paint.Ink, BorderBrush = Paint.Of("#3AFFFFFF"), Padding = new(6, 5, 6, 5), MaxLength = 500, VerticalAlignment = VerticalAlignment.Center }; string last = text;
        void Done() { var v = t.Text.Trim(); if (v == last) return; last = v; set(v); }
        t.LostKeyboardFocus += (_, _) => Done(); t.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Done(); } }; return t;
    }
    void Input(string label, string hint, Func<string> get, Action<string> set) => Row(label, hint, Box(get(), set, narrow ? 140 : 190));

    void Chips((string, string)[] all, Func<string, bool> on, Action<string> click, Func<string, int>? order) => page.Children.Add(ChipPanel(all, on, click, order));
    WrapPanel ChipPanel((string Key, string Name)[] all, Func<string, bool> on, Action<string> click, Func<string, int>? order)
    {
        var w = new WrapPanel(); Draw(); return w;
        void Draw()
        {
            w.Children.Clear();
            foreach (var (k, n) in all) { bool yes = on(k); var b = Button(new TextBlock { Text = yes && order != null ? $"{order(k)}  {n}" : n, Foreground = yes ? Paint.Of("#0A0A0C") : Paint.Ink }, () => { click(k); Apply(); Draw(); }, true); if (yes) { b.Background = Paint.Cyan; } b.Margin = new(0, 0, 6, 6); w.Children.Add(b); }
        }
    }
    void One<T>((T Key, string Name)[] all, Func<T> get, Action<T> set) where T : notnull => Chips(all.Select(a => (a.Key.ToString()!, a.Name)).ToArray(), k => get().ToString() == k, k => set(all.First(a => a.Key.ToString() == k).Key), null);

    void Swatches(string label, (string Hex, string Name)[] all, Func<string> get, Action<string> set)
    {
        var w = new StackPanel { Orientation = Orientation.Horizontal }; Row(label, "", w); Draw();
        void Draw()
        {
            w.Children.Clear(); bool custom = all.All(a => !a.Hex.Equals(get(), StringComparison.OrdinalIgnoreCase));
            foreach (var (hex, name) in all) Add(hex == "" ? Rainbow() : Paint.Of(hex), name, hex.Equals(get(), StringComparison.OrdinalIgnoreCase), () => set(hex), null);
            Brush mine; try { mine = custom ? Paint.Of(get()) : Paint.Track; } catch (FormatException) { mine = Paint.Track; }
            Add(mine, "自己挑顏色…", custom, () => { using var d = new System.Windows.Forms.ColorDialog { FullOpen = true }; if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) set($"#{d.Color.R:X2}{d.Color.G:X2}{d.Color.B:X2}"); }, "\uE710");
        }
        void Add(Brush fill, string name, bool on, Action go, string? glyph)
        {
            var g = new Grid { Width = narrow ? 22 : 26, Height = narrow ? 22 : 26 }; g.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = on ? Paint.Ink : Paint.Track, StrokeThickness = on ? 2 : 1 }); g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = fill, Margin = new(4) });
            if (glyph != null && !on) { var i = Glyph(glyph, 10); i.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(i); }
            var b = Button(g, () => { go(); Apply(); Draw(); }); b.Padding = new(narrow ? 1 : 2); b.ToolTip = name; System.Windows.Automation.AutomationProperties.SetName(b, name); w.Children.Add(b);
        }
    }
    static Brush Rainbow() => new LinearGradientBrush(new GradientStopCollection([new(Color.FromRgb(90, 200, 250), 0), new(Color.FromRgb(255, 107, 158), .5), new(Color.FromRgb(255, 214, 10), 1)]), 45);

    string? Pick(string filter) { var d = new Microsoft.Win32.OpenFileDialog { Filter = filter, DereferenceLinks = false }; return d.ShowDialog(this) == true ? d.FileName : null; }

    // ───────── 開發用 ─────────
    /// 不動滑鼠，直接按每種控制項，確認設定真的有改到。
    async Task<string> Poke()
    {
        var o = new List<string>(); void Check(string n, bool ok) => o.Add((ok ? "通過 " : "失敗 ") + n);
        T Find<T>(string name) where T : FrameworkElement
        {
            UpdateLayout(); var q = new Queue<DependencyObject>([page]);
            while (q.TryDequeue(out var d)) { if (d is T t && (System.Windows.Automation.AutomationProperties.GetName(t) == name || t is Button { Content: TextBlock x } && x.Text.EndsWith(name))) return t; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) q.Enqueue(VisualTreeHelper.GetChild(d, i)); }
            throw new InvalidOperationException("找不到 " + name);
        }
        void Press(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Go("外觀"); Press("綠"); Check("換重點色", cfg.Accent == "#32D74B"); var sw = Find<CheckBox>("彈跳效果"); sw.IsChecked = false; Check("開關", !cfg.Bouncy);
        var q2 = new Queue<DependencyObject>([page]); SlideBar? bar = null; while (bar == null && q2.TryDequeue(out var d)) { bar = d as SlideBar; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) q2.Enqueue(VisualTreeHelper.GetChild(d, i)); }
        bar!.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, Key.Left) { RoutedEvent = KeyDownEvent }); Check("拉桿", cfg.Opacity == 95);
        Go("膠囊"); Press("天氣"); Check("拿掉天氣", !cfg.IdleItems.Contains("Weather")); Press("天氣"); Check("天氣排到最後", cfg.IdleItems[^1] == "Weather");
        Go("遊戲"); Press("照常顯示"); Check("全螢幕模式", cfg.InGame == FullscreenMode.Keep);
        cfg.TabOrder = [Tab.Ai]; cfg.HiddenTabs = [Tab.Music, Tab.System]; Apply(); island.Open(null); Check("頁面順序", island.AllGroups()[0].Name == "AI" && island.ShownTabs == 8);
        cfg.Scale = 130; Apply(); await Task.Delay(600); Check("放大", Math.Abs(island.Width - 754) < 1); cfg.Scale = 100; Apply();
        return string.Join("\n", o);
    }

    public async Task Shots(string dir)
    {
        int i = 0;
        foreach (var n in sections.Keys)
        {
            Go(n); await Task.Delay(250); UpdateLayout(); var c = (FrameworkElement)Content; var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) { dc.DrawRectangle(Background, null, new(0, 0, c.ActualWidth, c.ActualHeight)); dc.DrawRectangle(new VisualBrush(c), null, new(0, 0, c.ActualWidth, c.ActualHeight)); }
            var rt = new RenderTargetBitmap((int)(c.ActualWidth * 1.5), (int)(c.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32); rt.Render(v);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rt)); using var f = File.Create(Path.Combine(dir, $"set-{i++}.png")); enc.Save(f);
        }
        if (Environment.GetEnvironmentVariable("DI_PART") == "pics") return; string r; try { r = await Poke() + "\n" + await island.Poke() + "\n" + await island.PokePlus() + "\n" + await island.PokeFiles() + "\n" + await island.PokeLink() + "\n" + await island.PokeScene() + "\n" + await island.PokePin(dir); } catch (Exception e) { r = "失敗 " + e; }
        File.WriteAllText(Path.Combine(dir, "poke.txt"), r + "\n");
    }
}
