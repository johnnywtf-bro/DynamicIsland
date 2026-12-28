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
public sealed partial class SettingsWindow : Window
{
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, in int v, int size);

    readonly Settings cfg; readonly IslandWindow island;
    readonly StackPanel nav = new() { Margin = new(10, 4, 4, 10) }; StackPanel page = new() { Margin = new(8, 4, 18, 24) };
    readonly ScrollViewer scroll; readonly Dictionary<string, (string Icon, Action Build)> sections;
    readonly TextBox find; readonly TextBlock findHint; readonly Button clear, pin, up;
    readonly DispatcherTimer save = new() { Interval = TimeSpan.FromMilliseconds(400) }; string now = "";

    public SettingsWindow(Settings s, IslandWindow w)
    {
        cfg = s; island = w; Title = "動態島設定"; Width = 580; Height = 620; MinWidth = 400; MinHeight = 380; Background = Paint.Page; Foreground = Paint.Ink; FontSize = 13;
        SetResourceReference(FontFamilyProperty, "Ui"); FontWeight = Paint.Weight; WindowStartupLocation = WindowStartupLocation.Manual; UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        sections = new()
        {
            ["風格"] = ("\uE790", StylePage), ["大小與位置"] = ("\uE7F4", PlacePage), ["膠囊"] = ("\uE7C4", Pill), ["頁面"] = ("\uE8A9", Pages),
            ["提醒"] = ("\uEA8F", Alerts), ["自訂提醒"] = ("\uE945", RulePage), ["聲音"] = ("\uE767", SoundPage), ["專注"] = ("\uE7B3", FocusPage), ["情境"] = ("\uE708", ScenePage),
            ["計時與天氣"] = ("\uE916", Daily), ["遊戲"] = ("\uE7FC", Games), ["錄影與搜尋"] = ("\uE7C8", RecordPage), ["捷徑"] = ("\uE71B", Shortcuts), ["按鈕"] = ("\uE945", MacroPage), ["AI"] = ("\uE8BD", AiPage),
            ["快捷鍵"] = ("\uE765", HotkeyPage), ["其他"] = ("\uE712", Other)
        };
        // 最上面：搜尋和置頂
        find = new TextBox { Background = Brushes.Transparent, BorderThickness = new(0), Foreground = Paint.Ink, CaretBrush = Paint.Ink, VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 40 }; System.Windows.Automation.AutomationProperties.SetName(find, "搜尋設定");
        findHint = new TextBlock { Text = "搜尋設定", Foreground = Paint.Dim, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Margin = new(3, 0, 0, 0) };
        clear = Button(Glyph("\uE711", 11, Paint.Dim), () => { find.Clear(); find.Focus(); }); clear.Padding = new(8, 6, 8, 6); clear.ToolTip = "清除"; clear.Visibility = Visibility.Collapsed;
        var type = new Grid(); type.Children.Add(findHint); type.Children.Add(find); var glass = Glyph("\uE721", 13, Paint.Dim); glass.Margin = new(12, 0, 8, 0); glass.IsHitTestVisible = false; DockPanel.SetDock(clear, Dock.Right);
        var line = new DockPanel(); line.Children.Add(glass); line.Children.Add(clear); line.Children.Add(type); var box = new Border { Background = (Brush)Application.Current.FindResource("Card"), CornerRadius = Paint.R(12), Height = 36, Child = line, Cursor = Cursors.IBeam, BorderThickness = new(1), BorderBrush = Brushes.Transparent }; box.MouseLeftButtonDown += (_, _) => find.Focus();
        find.GotKeyboardFocus += (_, _) => box.BorderBrush = Paint.Cyan; find.LostKeyboardFocus += (_, _) => box.BorderBrush = Brushes.Transparent;
        pin = Button(new TextBlock(), () => { cfg.SettingsOnTop = !cfg.SettingsOnTop; Pin(); save.Stop(); save.Start(); }); pin.Height = 36; pin.Margin = new(8, 0, 0, 0); System.Windows.Automation.AutomationProperties.SetName(pin, "置頂"); DockPanel.SetDock(pin, Dock.Right);
        var top = new DockPanel { Margin = new(14, 12, 18, 10) }; top.Children.Add(pin); top.Children.Add(box); Grid.SetColumnSpan(top, 2);

        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new()); g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new());
        scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }; var left = new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }; Grid.SetColumn(scroll, 1); Grid.SetRow(scroll, 1); Grid.SetRow(left, 1);
        // 捲下去之後右下角出現「回到最上面」
        up = Button(Glyph("\uE70E", 14), () => scroll.ScrollToTop(), true); up.Background = Paint.Float; up.Padding = new(11, 11, 11, 11); up.HorizontalAlignment = HorizontalAlignment.Right; up.VerticalAlignment = VerticalAlignment.Bottom; up.Margin = new(0, 0, 20, 16); up.ToolTip = "回到最上面"; System.Windows.Automation.AutomationProperties.SetName(up, "回到最上面"); up.Visibility = Visibility.Collapsed; Grid.SetColumn(up, 1); Grid.SetRow(up, 1);
        scroll.ScrollChanged += (_, _) => up.Visibility = scroll.VerticalOffset > 120 ? Visibility.Visible : Visibility.Collapsed;
        g.Children.Add(top); g.Children.Add(left); g.Children.Add(scroll); g.Children.Add(up); Content = g;

        find.TextChanged += (_, _) => { bool any = find.Text != ""; findHint.Visibility = any ? Visibility.Collapsed : Visibility.Visible; clear.Visibility = any ? Visibility.Visible : Visibility.Collapsed; if (!going) Again(); };
        find.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && find.Text != "") { e.Handled = true; find.Clear(); } else if (e.Key == Key.Enter && Searching && found.Count > 0) { e.Handled = true; Jump(found[0]); } else if (e.Key == Key.Down && Searching) { e.Handled = true; find.MoveFocus(new(FocusNavigationDirection.Down)); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; find.Focus(); find.SelectAll(); } };
        save.Tick += (_, _) => { save.Stop(); cfg.Save(); };
        SourceInitialized += (_, _) => TitleColor(); // 標題列和視窗同色
        island.SettingsChanged += Redraw; Closed += (_, _) => { island.SettingsChanged -= Redraw; save.Stop(); };
        SizeChanged += (_, _) => { var (n, t) = (ActualWidth < 600, ActualWidth < 440); if (narrow != n || tiny != t) { (narrow, tiny) = (n, t); Again(); } };
        Go("風格");
    }
    bool narrow, tiny; // 窄：控制項小一點；很窄：左邊只留圖示

    void Redraw() { if (!Searching && now is "提醒" or "計時與天氣" && Keyboard.FocusedElement is not TextBox) Go(now); }
    void Again() { if (Searching) Results(); else Go(now); }
    void Pin()
    {
        Topmost = cfg.SettingsOnTop; var p = new StackPanel { Orientation = Orientation.Horizontal }; var c = Topmost ? Paint.Cyan : Paint.Dim; p.Children.Add(Glyph(Topmost ? "\uE840" : "\uE718", 14, c)); if (!tiny) p.Children.Add(new TextBlock { Text = "置頂", Margin = new(7, 0, 0, 0), Foreground = c });
        pin.Content = p; pin.Background = (Brush)Application.Current.FindResource(Topmost ? "CardHot" : "Card"); pin.ToolTip = Topmost ? "現在會蓋在其他視窗上面，再按一次取消" : "讓這個視窗一直在最上面";
    }

    void Nav(string on)
    {
        nav.Children.Clear();
        foreach (var (n, icon, parts) in Groups)
        {
            bool yes = parts.Contains(on); var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Glyph(icon, 15, yes ? Paint.Cyan : Paint.Dim)); if (!tiny) row.Children.Add(new TextBlock { Text = n, Width = 64, Margin = new(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = yes ? Paint.Ink : Paint.Dim, FontWeight = yes ? FontWeights.SemiBold : FontWeights.Normal });
            var b = Button(row, () => Go(lastPart.GetValueOrDefault(n, parts[0])), yes); b.ToolTip = tiny ? n : string.Join("、", parts.Select(PartName)); b.Padding = new(11, 8, 8, 8); System.Windows.Automation.AutomationProperties.SetName(b, n); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new(0, 0, 0, 4); nav.Children.Add(b);
        }
    }

    public void Go(string name)
    {
        bool same = now == name && !shownResults; var at = scroll.VerticalOffset; now = name; shownResults = false; index = null; going = true; find.Clear(); going = false; Nav(name); Pin(); page.Children.Clear(); spots.Clear(); head = "";
        var title = new TextBlock { Text = GroupOf(name).Name, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new(2, 0, 0, 10) }; page.Children.Add(title); spots.Add(new(name, "", name, "", title)); Parts(name); top = page.Children.Count;
        sections[name].Build(); if (same) scroll.ScrollToVerticalOffset(at); else scroll.ScrollToTop();
    }

    // ───────── 搜尋 ─────────
    sealed record Spot(string Section, string Head, string Label, string Hint, FrameworkElement? At);
    List<Spot> spots = [], found = []; List<Spot>? index; string head = ""; bool indexing, going, shownResults;
    bool Searching => find.Text.Trim() != "";
    /// 大家可能會用的別種說法，和設定裡寫的字不一樣也找得到。
    static readonly (string Words, string Target)[] Also =
    [
        ("透明 半透明", "不透明度"), ("主題 配色 顏色 背景", "底色"), ("主題 配色 顏色", "重點色"), ("縮放 放大 縮小 字太小 尺寸", "大小"), ("拖動 移動 固定", "鎖定位置"), ("置中 移動", "左右位置"), ("動畫 特效 果凍 q彈", "彈跳程度"), ("主題 外觀 配色 樣式 theme skin", "風格"), ("毛玻璃 透明 霓虹 淺色 深色 粉彩", "現成的風格"), ("背景 桌布 照片", "底圖"), ("背景 照片", "圖片"), ("字體 font", "字型"), ("陰影 光暈 霓虹", "外圍大小"), ("巨集 自動化 一鍵 macro", "按鈕"), ("自訂文字 格式", "膠囊文字"), ("高度 上面 距離", "離螢幕上緣"),
        ("延遲 速度 太敏感", "移上去多久才展開"), ("hover 自動展開", "滑鼠移上去就展開"), ("排序 順序 隱藏 分頁", "上方圖示"), ("靜音 封鎖 不要通知", "不要跳出來的程式"), ("溫度 過熱 顯卡 gpu", "顯示卡超過幾度"), ("電池 沒電", "電量低於多少"), ("剪貼簿 clipboard", "複製後跳出按鈕"),
        ("番茄鐘 pomodoro", "計時器"), ("音效 鈴聲 鈴 吵 ringtone", "聲音"), ("鈴聲 音效", "計時結束的聲音"), ("規則 條件 警報 通知我 監控", "自訂提醒"), ("mp3 鈴聲 自訂聲音", "自己的音效"), ("地點 縣市 氣溫", "城市"), ("勿擾 dnd", "Windows 自己的彈出通知"), ("熱鍵 hotkey 鍵盤 組合鍵", "快捷鍵"), ("資料夾 儲存位置 路徑", "存在哪裡"), ("瀏覽器 搜尋引擎", "快速搜尋"), ("語音 朗讀", "把回答唸出來"), ("ocr 辨識", "截圖抓文字"),
        ("自動啟動 startup 開機", "開機自動啟動"), ("備份 匯出 搬家 換電腦 backup 還原 匯入", "存成一個檔案"), ("匯入 restore 復原", "用備份還原"), ("省電 筆電 battery", "用電池時放慢檢查"), ("reset 重設 還原", "恢復預設值"), ("教學 說明 怎麼用", "新手教學"), ("ip 延遲", "Ping 哪裡"), ("ollama chatgpt openai 人工智慧", "用哪種 AI"), ("api key 密碼", "金鑰")
    ];
    /// 把每一頁在背後排一次，記下有哪些項目。頁面怎麼寫就搜得到什麼，不用另外維護一份清單。
    List<Spot> Index()
    {
        var keep = (page, spots, head, top); top = 0; indexing = true; var all = new List<Spot>();
        try { foreach (var (n, (_, build)) in sections) { (page, spots, head) = (new(), [], ""); build(); all.Add(new(n, "", n, "", null)); all.AddRange(spots.Select(x => x with { Section = n, At = null })); } return all; }
        finally { (page, spots, head, top) = keep; indexing = false; }
    }
    void Results()
    {
        index ??= Index(); var q = find.Text.Trim(); var words = q.Split((char[])[' ', '\u3000'], StringSplitOptions.RemoveEmptyEntries); bool Has(string s, string w) => s.Contains(w, StringComparison.CurrentCultureIgnoreCase);
        int Rank(Spot s)
        {
            string also = string.Join(" ", Also.Where(a => a.Target == s.Label).Select(a => a.Words)); if (!words.All(w => Has(s.Label, w) || Has(s.Head, w) || Has(s.Section, w) || Has(s.Hint, w) || Has(also, w))) return -1;
            return s.Label.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) ? 0 : words.All(w => Has(s.Label, w)) ? 1 : words.Any(w => Has(s.Label, w)) ? 2 : words.Any(w => Has(also, w)) ? 3 : words.Any(w => Has(s.Head, w)) ? 4 : 5;
        }
        found = index.Select(s => (S: s, R: Rank(s))).Where(x => x.R >= 0).OrderBy(x => x.R).Select(x => x.S).DistinctBy(s => (s.Section, s.Label == s.Section || s.Label == s.Head ? "" : s.Head, s.Label)).Take(30).ToList();
        shownResults = true; Nav(""); page.Children.Clear(); spots.Clear(); scroll.ScrollToTop();
        if (found.Count == 0) { page.Children.Add(new TextBlock { Text = $"找不到「{q}」", FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new(2, 8, 0, 2) }); Note("換個說法試試，例如「顏色」「通知」「快捷鍵」。"); return; }
        Note(found.Count == 30 ? "先列出最像的 30 項" : $"找到 {found.Count} 項，按 Enter 開第一項"); ((TextBlock)page.Children[0]).Margin = new(2, 0, 0, 8); var list = new StackPanel();
        foreach (var s in found)
        {
            var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }; var hit = words.FirstOrDefault(w => Has(s.Label, w)); int at = hit == null ? -1 : s.Label.IndexOf(hit, StringComparison.CurrentCultureIgnoreCase);
            if (at < 0) name.Text = s.Label; else { name.Inlines.Add(s.Label[..at]); name.Inlines.Add(new System.Windows.Documents.Run(s.Label.Substring(at, hit!.Length)) { Foreground = Paint.Cyan, FontWeight = FontWeights.SemiBold }); name.Inlines.Add(s.Label[(at + hit.Length)..]); }
            var t = new StackPanel(); t.Children.Add(name); var where = s.Label == s.Section ? PathOf(s.Section) : s.Head == "" || s.Head == s.Label || s.Head == s.Section ? PathOf(s.Section) : $"{PathOf(s.Section)} › {s.Head}"; t.Children.Add(new TextBlock { Text = where, FontSize = 11.5, Foreground = Paint.Dim, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 1, 0, 0) });
            var p = new DockPanel(); var i = Glyph(sections[s.Section].Icon, 15, Paint.Dim); i.Margin = new(0, 0, 12, 0); p.Children.Add(i); var go = Glyph("\uE76C", 11, Paint.Dim); DockPanel.SetDock(go, Dock.Right); p.Children.Add(go); p.Children.Add(t);
            var b = Button(p, () => Jump(s)); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new(14, 7, 12, 7); System.Windows.Automation.AutomationProperties.SetName(b, s.Label); list.Children.Add(b);
        }
        page.Children.Add(new Border { Background = (Brush)Application.Current.FindResource("Card"), CornerRadius = Paint.R(12), Child = list });
    }
    /// 打開那一頁、捲到那一項，亮一下讓人看到在哪。
    void Jump(Spot s)
    {
        Go(s.Section); UpdateLayout(); if (spots.FirstOrDefault(x => x.Label == s.Label && x.Head == s.Head)?.At is not { } at) return;
        scroll.ScrollToVerticalOffset(Math.Max(0, at.TranslatePoint(new(0, 0), page).Y - 80)); if (s.Label == s.Section) return;
        if (at is Border r) { var b = new SolidColorBrush(Color.FromArgb(0x70, 90, 200, 250)); r.Background = b; b.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(Color.FromArgb(0, 90, 200, 250), TimeSpan.FromSeconds(1.8)) { BeginTime = TimeSpan.FromMilliseconds(350) }); }
        else at.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, .25, TimeSpan.FromMilliseconds(260)) { AutoReverse = true, RepeatBehavior = new(2), FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
    }

    /// 套用到動態島，稍等一下再存檔（拉桿拖動時不要每一格都寫硬碟）。
    void Apply() { island.ApplySettings(); save.Stop(); save.Start(); }

    // ───────── 各頁 ─────────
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
            Row(g.Name, "", p, g.Icon, Paint.Now(g.Color));
            if (g.Pages.Length > 1) foreach (var t in g.Pages) Row(island.tabs.First(x => x.Id == t).Name, "", One(t)).Padding = new(42, 7, 10, 7);
        }

        Head("控制頁的排列", "常用的往上移，用不到的關掉");
        var blocks = island.BlockOrder();
        for (int i = 0; i < blocks.Count; i++)
        {
            int at = i; var (id, name, icon, hint) = IslandWindow.Blocks.First(b => b.Id == blocks[at]); var p = new StackPanel { Orientation = Orientation.Horizontal };
            void Move(int d) { var l = island.BlockOrder(); (l[at], l[at + d]) = (l[at + d], l[at]); cfg.ControlOrder = l; Apply(); Go(now); }
            var up = Button(Glyph("\uE70E", 12), () => Move(-1)); up.IsEnabled = at > 0; var down = Button(Glyph("\uE70D", 12), () => Move(1)); down.IsEnabled = at < blocks.Count - 1; up.ToolTip = "往上"; down.ToolTip = "往下";
            System.Windows.Automation.AutomationProperties.SetName(up, name + "往上"); System.Windows.Automation.AutomationProperties.SetName(down, name + "往下"); p.Children.Add(up); p.Children.Add(down);
            var on = Switch(() => !cfg.ControlHidden.Contains(id), v => { cfg.ControlHidden.Remove(id); if (!v) cfg.ControlHidden.Add(id); Later(); }); on.Margin = new(10, 0, 0, 0); p.Children.Add(on); Row(name, hint, p, icon, Paint.Green);
        }
        if (cfg.ControlOrder.Count > 0 || cfg.ControlHidden.Count > 0) page.Children.Add(AtLeft(Button(Text("排回原本的樣子"), () => { cfg.ControlOrder = []; cfg.ControlHidden = []; Apply(); Go(now); }, true)));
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
        Row("計時結束的聲音", "其他提醒的在「提醒 › 聲音」", KindPick("Timer"));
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
        Head("情境", "按一下就一起切換，再按一次回到原本的樣子。在「控制」頁和右下角小圖示的選單都能按");
        var s = cfg.Scenes.FirstOrDefault(x => x.Id == scene) ?? cfg.Scenes.FirstOrDefault(); if (s != null) { Chips([.. cfg.Scenes.Select(x => (x.Id, x.Name))], k => k == s.Id, k => { scene = k; Later(); }, null); }
        if (cfg.Scenes.Count < 10) page.Children.Add(AtLeft(Button(Text("新增情境"), () => { var n = new Services.Scene { Quiet = true }; for (int i = 2; cfg.Scenes.Any(x => x.Name == n.Name); i++) n.Name = $"新情境 {i}"; cfg.Scenes.Add(n); scene = n.Id; Apply(); Go(now); }, true))); if (s == null) return;
        Head(s.Name, island.SceneNow == s ? "正在使用中，改完要關掉再打開才會生效" : ""); Input("名稱", "", () => s.Name, v => { if (v != "") s.Name = v.Length > 12 ? v[..12] : v; Apply(); Later(); });
        var icons = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var g in new[] { "\uE7BE", "\uE7FC", "\uE708", "\uE735", "\uE8D6", "\uE716", "\uE80F", "\uE821" }.Take(narrow ? 5 : 8)) { var b = Button(Glyph(g, 15, s.Icon == g ? Paint.Cyan : Paint.Dim), () => { s.Icon = g; Apply(); Go(now); }, s.Icon == g); b.Padding = new(7, 6, 7, 6); icons.Children.Add(b); } Row("圖示", "", icons);
        Head("聲音"); One([(0, "音量不變"), (1, "靜音"), (2, "調到…")], () => s.Mute ? 1 : s.Volume != null ? 2 : 0, v => { s.Mute = v == 1; s.Volume = v == 2 ? s.Volume ?? 30 : null; Later(); }); if (!s.Mute && s.Volume != null) Slide("音量", 0, 100, 5, "%", () => s.Volume ?? 30, v => s.Volume = v);
        Toggle("關掉麥克風", "", () => s.MicOff, v => s.MicOff = v); Head("螢幕", "只有筆電自己的螢幕能調，外接螢幕多半不支援"); One([(false, "亮度不變"), (true, "調到…")], () => s.Light != null, v => { s.Light = v ? s.Light ?? 50 : null; Later(); }); if (s.Light != null) Slide("亮度", 5, 100, 5, "%", () => s.Light ?? 50, v => s.Light = v);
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
            var k = new PasswordBox { Width = narrow ? 140 : 190, Background = Paint.Card, Foreground = Paint.Ink, CaretBrush = Paint.Ink, BorderBrush = Paint.Track, Padding = new(6, 5, 6, 5) };
            void KeyDone() { if (k.Password == "") return; cfg.OnlineKey = Services.AiService.Lock(k.Password.Trim()); k.Clear(); Apply(); Go(now); }
            Round(k); k.LostKeyboardFocus += (_, _) => KeyDone(); k.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; KeyDone(); } };
            Row("金鑰", cfg.OnlineKey == "" ? "還沒填" : "已加密存好，重填就會換掉", k); if (cfg.OnlineKey != "") page.Children.Add(AtLeft(Button(Text("刪除金鑰"), () => { cfg.OnlineKey = ""; Apply(); Go(now); }, true)));
            Input("模型名稱", "可以直接打，或從下面選", () => cfg.OnlineModel, v => { cfg.OnlineModel = v; Apply(); });
        }
        Head("模型"); var box = new StackPanel(); page.Children.Add(box); void Say(string s) { box.Children.Clear(); box.Children.Add(new TextBlock { Text = s, Foreground = Paint.Dim, TextWrapping = TextWrapping.Wrap }); }
        if (cfg.OnlineAi && cfg.OnlineKey == "") Say("填好金鑰後，這裡會列出可以用的模型。"); else { Say("尋找模型中…"); if (!indexing) _ = Fill(cfg.OnlineAi); }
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
        Toggle("用電池時放慢檢查", "通知、下載、網路等檢查得少一點，比較省電。鎖定電腦時一定會放慢", () => cfg.CalmBattery, v => cfg.CalmBattery = v);
        Head("備份", "設定、待辦、提醒、按鈕、情境、風格、筆記、統計都在裡面。線上 AI 的金鑰不會放進去"); Row("存成一個檔案", "換電腦或重灌前存一份", Button(Text("備份…"), SaveBackup, true)); Row("用備份還原", "會換掉現在的設定，換之前先自動留一份", Button(Text("還原…"), LoadBackup, true)); if (sayBackup != "") Note(sayBackup);
        Head("網路"); Input("Ping 哪裡", "1.1.1.1", () => cfg.PingHost, v => { cfg.PingHost = v == "" ? "1.1.1.1" : v; Apply(); });
        Head("重新開始"); Row("新手教學", "", Button(Text("再看一次"), island.StartGuide, true)); Row("恢復預設值", "待辦、提醒、捷徑、情境、按鈕、自訂提醒和自己存的風格會留著", Button(Text("恢復"), () => { if (MessageBox.Show(this, "要把所有設定恢復成預設值嗎？\n待辦、提醒、捷徑、情境、按鈕、自訂提醒和自己存的風格會留著。", "動態島", MessageBoxButton.OKCancel) == MessageBoxResult.OK) { cfg.Reset(); island.FillMacros(); island.BindHotkey(); island.VoiceIcon(); Apply(); Go(now); } }, true));
    }

    // ───────── 備份 ─────────
    string sayBackup = "";
    void SaveBackup()
    {
        var d = new Microsoft.Win32.SaveFileDialog { FileName = $"動態島備份 {DateTime.Now:yyyy-MM-dd}.zip", Filter = "動態島備份|*.zip" }; if (d.ShowDialog(this) != true) return;
        try { Services.Backup.Save(d.FileName, cfg, island.Stats, island.Net, Settings.Dir, island.NotesFile); sayBackup = "備份好了：" + d.FileName; } catch (Services.FileToolException e) { sayBackup = e.Message + "。"; } Go(now);
    }
    void LoadBackup()
    {
        if (Pick("動態島備份|*.zip") is not { } f) return;
        try
        {
            var p = Services.Backup.Open(f); var what = p.Tell == "" ? "裡面是設定，沒有待辦或提醒" : "裡面有" + p.Tell;
            if (MessageBox.Show(this, $"要換成 {p.At:yyyy-MM-dd HH:mm} 的備份嗎？\n{what}{(p.Notes != null ? "，還有筆記" : "")}。\n\n現在的設定、待辦和筆記會被換掉，換之前會自動存一份。{(p.Settings.Macros.Count + p.Settings.Shortcuts.Count > 0 ? "\n按鈕和捷徑可以開程式，別人給的檔案請先確認信得過。" : "")}", "動態島", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            var kept = Services.Backup.Restore(p, cfg, island.Stats, island.Net, Settings.Dir, island.NotesFile); island.Reloaded(); index = null; sayBackup = "還原好了。原本的存在：" + kept;
        }
        catch (Services.FileToolException e) { sayBackup = e.Message + "。"; }
        Go("其他");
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
        head = s; if (s == now && top > 0 && page.Children.Count == top) { var only = Note(hint); only.Margin = new(2, -4, 0, 10); spots.Add(new(now, s, s, hint, only)); return; } // 和頁名一樣就不用再寫一次
        var t = new TextBlock { Text = s, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new(2, page.Children.Count <= Math.Max(1, top) ? 0 : 16, 0, hint == "" ? 8 : 2) }; page.Children.Add(t); spots.Add(new(now, s, s, hint, t));
        if (hint != "") { var n = Note(hint); n.Margin = new(2, 0, 0, 8); }
    }
    TextBlock Note(string s) { var t = new TextBlock { Text = s, FontSize = 12, Foreground = Paint.Dim, TextWrapping = TextWrapping.Wrap, Margin = new(2, 4, 0, 4) }; page.Children.Add(t); return t; }

    /// 同一區的項目放在同一張卡片裡，中間用細線隔開。
    Border Row(string label, string hint, UIElement control, string icon = "", Brush? color = null)
    {
        var p = new DockPanel(); DockPanel.SetDock(control, Dock.Right); p.Children.Add(control); if (control is FrameworkElement f) f.VerticalAlignment = VerticalAlignment.Center;
        if (icon != "") { var i = Glyph(icon, 16, color); i.Margin = new(0, 0, 12, 0); p.Children.Add(i); }
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 12, 0) }; s.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis });
        if (hint != "") s.Children.Add(new TextBlock { Text = hint, FontSize = 11.5, Foreground = Paint.Dim, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 32, ToolTip = hint, Margin = new(0, 1, 0, 0) });
        p.Children.Add(s); System.Windows.Automation.AutomationProperties.SetName(control, label);
        if (page.Children.Count == 0 || page.Children[^1] is not Border { Tag: "card", Child: StackPanel rows }) page.Children.Add(new Border { Tag = "card", Background = (Brush)Application.Current.FindResource("Card"), CornerRadius = Paint.R(12), Margin = new(0, 0, 0, 5), Child = rows = new StackPanel() });
        var r = new Border { Padding = new(14, 7, 10, 7), MinHeight = 44, BorderBrush = Paint.Card, BorderThickness = new(0, rows.Children.Count > 0 ? 1 : 0, 0, 0), Child = p }; rows.Children.Add(r); spots.Add(new(now, head, label, hint, r)); return r;
    }

    CheckBox Switch(Func<bool> get, Action<bool> set) { var c = new CheckBox { Style = (Style)Application.Current.FindResource("Switch"), IsChecked = get(), VerticalAlignment = VerticalAlignment.Center }; c.Checked += (_, _) => { set(true); Apply(); }; c.Unchecked += (_, _) => { set(false); Apply(); }; return c; }
    void Toggle(string label, string hint, Func<bool> get, Action<bool> set) => Row(label, hint, Switch(get, set));

    void Slide(string label, double min, double max, double step, string unit, Func<double> get, Action<double> set)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal }; var n = new TextBlock { Text = get() + unit, Width = 62, TextAlignment = TextAlignment.Right, Foreground = Paint.Dim, VerticalAlignment = VerticalAlignment.Center };
        var b = new SlideBar { Min = min, Max = max, Step = step, Value = get(), Width = narrow ? 100 : 170, Focusable = true }; b.Changed += (v, _) => { set(v); n.Text = v + unit; Apply(); }; p.Children.Add(b); p.Children.Add(n); Row(label, "", p);
    }

    static void Round(Control c) { var s = new Style(typeof(Border)); s.Setters.Add(new Setter(Border.CornerRadiusProperty, new CornerRadius(8))); c.Resources.Add(typeof(Border), s); }
    TextBox Box(string text, Action<string> set, double width)
    {
        var t = new TextBox { Text = text, Width = width, Background = Paint.Card, Foreground = Paint.Ink, CaretBrush = Paint.Ink, BorderBrush = Paint.Track, Padding = new(6, 5, 6, 5), MaxLength = 500, VerticalAlignment = VerticalAlignment.Center }; Round(t); string last = text;
        void Done() { var v = t.Text.Trim(); if (v == last) return; last = v; set(v); }
        t.LostKeyboardFocus += (_, _) => Done(); t.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Done(); } }; return t;
    }
    void Input(string label, string hint, Func<string> get, Action<string> set) => Row(label, hint, Box(get(), set, narrow ? 140 : 190));

    void Chips((string, string)[] all, Func<string, bool> on, Action<string> click, Func<string, int>? order) { var w = ChipPanel(all, on, click, order); page.Children.Add(w); foreach (var (_, n) in all) spots.Add(new(now, head, n, "", w)); }
    WrapPanel ChipPanel((string Key, string Name)[] all, Func<string, bool> on, Action<string> click, Func<string, int>? order)
    {
        var w = new WrapPanel(); Draw(); return w;
        void Draw()
        {
            w.Children.Clear();
            foreach (var (k, n) in all) { bool yes = on(k); var b = Button(new TextBlock { Text = yes && order != null ? $"{order(k)}  {n}" : n, Foreground = yes ? Paint.Over(Paint.Cyan) : Paint.Ink }, () => { click(k); Apply(); Draw(); }, true); if (yes) { b.Background = Paint.Cyan; } b.Margin = new(0, 0, 6, 6); w.Children.Add(b); }
        }
    }
    void One<T>((T Key, string Name)[] all, Func<T> get, Action<T> set) where T : notnull => Chips(all.Select(a => (a.Key.ToString()!, a.Name)).ToArray(), k => get().ToString() == k, k => set(all.First(a => a.Key.ToString() == k).Key), null);

    void Swatches(string label, (string Hex, string Name)[] all, Func<string> get, Action<string> set, string none = "")
    {
        var w = new StackPanel { Orientation = Orientation.Horizontal }; Row(label, "", w); Draw();
        void Draw()
        {
            w.Children.Clear(); bool custom = all.All(a => !a.Hex.Equals(get(), StringComparison.OrdinalIgnoreCase));
            foreach (var (hex, name) in all) Add(hex != "" ? Paint.Of(hex) : none == "" ? Rainbow() : Paint.Card, name, hex.Equals(get(), StringComparison.OrdinalIgnoreCase), () => set(hex), hex == "" && none != "" ? none : null, true);
            Brush mine; try { mine = custom ? Paint.Of(get()) : Paint.Track; } catch (FormatException) { mine = Paint.Track; }
            Add(mine, "自己挑顏色…", custom, () => { using var d = new System.Windows.Forms.ColorDialog { FullOpen = true }; var own = new System.Windows.Forms.NativeWindow(); own.AssignHandle(new WindowInteropHelper(this).Handle); var ok = d.ShowDialog(own); own.ReleaseHandle(); if (ok == System.Windows.Forms.DialogResult.OK) set($"#{d.Color.R:X2}{d.Color.G:X2}{d.Color.B:X2}"); }, "\uE710", false);
        }
        void Add(Brush fill, string name, bool on, Action go, string? glyph, bool always)
        {
            var g = new Grid { Width = narrow ? 22 : 26, Height = narrow ? 22 : 26 }; g.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = on ? Paint.Ink : Paint.Track, StrokeThickness = on ? 2 : 1 }); g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = fill, Margin = new(4) });
            if (glyph != null && (always || !on)) { var i = Glyph(glyph, 10); i.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(i); }
            var b = Button(g, () => { go(); Apply(); Draw(); }); b.Padding = new(narrow ? 1 : 2); b.ToolTip = name; System.Windows.Automation.AutomationProperties.SetName(b, name); w.Children.Add(b);
        }
    }
    static Brush Rainbow() => new LinearGradientBrush(new GradientStopCollection([new(Color.FromRgb(90, 200, 250), 0), new(Color.FromRgb(255, 107, 158), .5), new(Color.FromRgb(255, 214, 10), 1)]), 45);

    string? Pick(string filter) { var d = new Microsoft.Win32.OpenFileDialog { Filter = filter, DereferenceLinks = false }; return d.ShowDialog(this) == true ? d.FileName : null; }

    // ───────── 開發用 ─────────
    /// 不動滑鼠，直接按每種控制項，確認設定真的有改到。
    async Task<string> Poke()
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info);
        T Find<T>(string name) where T : FrameworkElement
        {
            UpdateLayout(); var q = new Queue<DependencyObject>([page]);
            while (q.TryDequeue(out var d)) { if (d is T t && (System.Windows.Automation.AutomationProperties.GetName(t) == name || t is Button { Content: TextBlock x } && x.Text.EndsWith(name))) return t; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) q.Enqueue(VisualTreeHelper.GetChild(d, i)); }
            throw new InvalidOperationException("找不到 " + name);
        }
        void Press(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Go("風格"); Press("綠"); Check("換重點色", cfg.Accent == "#32D74B"); Check("每一頁都有分組", sections.Keys.OrderBy(x => x).SequenceEqual(Groups.SelectMany(g => g.Parts).OrderBy(x => x))); Go("大小與位置"); var sw = Find<CheckBox>("鎖定位置"); sw.IsChecked = true; Check("開關", cfg.LockPosition); sw.IsChecked = false; Go("風格"); UpdateLayout();
        var q2 = new Queue<DependencyObject>([page]); SlideBar? bar = null; while (bar == null && q2.TryDequeue(out var d)) { bar = d as SlideBar; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) q2.Enqueue(VisualTreeHelper.GetChild(d, i)); }
        bar!.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, Key.Left) { RoutedEvent = KeyDownEvent }); Check("拉桿", cfg.Opacity == 95);
        // 風格頁
        Press("淺色"); Check("按一下就套用", cfg.Background == "#F7F7FA" && ((SolidColorBrush)Background).Color.R > 200); Check("設定視窗也換成淺色", Paint.Page == Background);
        cfg.Round = 5; Apply(); Go("風格"); cfg.Styles.Add(((Services.IslandStyle)cfg).Copy()); cfg.Styles[^1].StyleName = "測試的"; Go("風格"); Press("極簡黑"); Check("換回極簡黑", cfg.Same(Services.IslandStyle.Ready[0])); Press("測試的"); Check("套用自己存的", cfg.Round == 5 && cfg.Background == "#F7F7FA"); Press("刪除 測試的"); Check("刪掉自己存的", cfg.Styles.Count == 0); Press("極簡黑"); cfg.Opacity = 95; Apply();
        Go("膠囊"); Press("自己排文字"); await Task.Delay(120); Check("切到自己排", cfg.PillCustom); Press("星期"); Check("按一下加進去", cfg.PillText.EndsWith("{星期}"), cfg.PillText); Press("從清單挑"); await Task.Delay(120);
        Go("按鈕"); Press("做第一個按鈕"); Press("音量"); Press("換風格"); Check("加動作", cfg.Macros[0].Steps.Count == 2 && cfg.Macros[0].Steps[0].Value == "30" && cfg.Macros[0].Steps[1].Value == "極簡黑"); Press("往前 2"); Check("換順序", cfg.Macros[0].Steps[0].Do == Services.Act.Style); Press("拿掉 1"); Press("刪除這個按鈕"); Check("刪按鈕", cfg.Macros.Count == 0);
        Go("膠囊"); Press("天氣"); Check("拿掉天氣", !cfg.IdleItems.Contains("Weather")); Press("天氣"); Check("天氣排到最後", cfg.IdleItems[^1] == "Weather");
        Go("遊戲"); Press("照常顯示"); Check("全螢幕模式", cfg.InGame == FullscreenMode.Keep);
        // 搜尋、置頂、回到最上面
        find.Text = "透明"; Check("搜尋找得到", found.Any(x => x.Label == "不透明度")); find.Text = "熱鍵"; Check("別種說法也找得到", found.Any(x => x.Section == "快捷鍵")); find.Text = "夕陽"; Check("按鈕上的字找得到", found.Any(x => x.Section == "風格" && x.Label == "夕陽")); find.Text = "zzzz"; Check("找不到有說明", found.Count == 0 && page.Children.Count == 2);
        var time = System.Diagnostics.Stopwatch.StartNew(); index = null; find.Text = "恢復"; o.Add($"{(time.ElapsedMilliseconds < 150 ? "通過" : "失敗")} 搜尋不會卡 {time.ElapsedMilliseconds}ms"); Check("搜尋寫出在哪一組", PathOf("快捷鍵") == "快速操作 › 快捷鍵" && PathOf("其他") == "其他"); var target = found.First(x => x.Label == "恢復預設值"); Jump(target); await Task.Delay(100); Check("跳到那一頁", now == "其他" && find.Text == "" && !shownResults);
        int lost = 0; foreach (var x in Index()) { Jump(x); if (spots.All(y => y.Label != x.Label || y.Head != x.Head || y.At == null || !page.IsAncestorOf(y.At))) { lost++; o.Add("資訊 跳不到 " + x.Section + " " + x.Label); } } Check("每一項都跳得到", lost == 0);
        Go("提醒"); UpdateLayout(); scroll.ScrollToVerticalOffset(9999); for (int i = 0; i < 40 && !up.IsVisible; i++) await Task.Delay(25); Check("捲下去出現回到最上面", up.IsVisible); up.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); for (int i = 0; i < 40 && up.IsVisible; i++) await Task.Delay(25); Check("回到最上面", scroll.VerticalOffset == 0 && !up.IsVisible);
        pin.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Check("置頂", Topmost && cfg.SettingsOnTop); pin.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Check("取消置頂", !Topmost && !cfg.SettingsOnTop);
        // 分組、自訂提醒、聲音
        Go("聲音"); Press("分頁：專注"); Check("上面的標籤換頁", now == "專注"); nav.Children.OfType<Button>().First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "版面").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Check("左邊換組", GroupOf(now).Name == "版面"); nav.Children.OfType<Button>().First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "提醒").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Check("回到那組上次看的", now == "專注");
        Go("自訂提醒"); Press("記憶體太滿"); Check("加一條", cfg.Rules.Count == 1 && cfg.Rules[0].Limit == 90 && ruleOpen == cfg.Rules[0].Id); Find<CheckBox>("記憶體超過 90%").IsChecked = false; Check("關掉一條", !cfg.Rules[0].On); Press("程式關掉時"); Check("沒填完會說", cfg.Rules.Count == 2 && !cfg.Rules[1].Ready); Press("刪除這一條"); Check("刪一條", cfg.Rules.Count == 1); cfg.Rules = [];
        Go("頁面"); Press("捷徑往上"); Check("控制頁換順序", cfg.ControlOrder.IndexOf("Short") == 4 && cfg.ControlOrder.Count == 6); Press("排回原本的樣子"); Check("控制頁排回來", cfg.ControlOrder.Count == 0 && cfg.ControlHidden.Count == 0);
        cfg.TabOrder = [Tab.Ai]; cfg.HiddenTabs = [Tab.Music, Tab.Songs, Tab.System]; Apply(); island.Open(null); Check("頁面順序", island.AllGroups()[0].Name == "AI" && island.ShownTabs == 8);
        cfg.Scale = 130; Apply(); await Task.Delay(600); Check("放大", Math.Abs(island.Width - 754) < 1); cfg.Scale = 100; Apply();
        return string.Join("\n", o);
    }

    internal void ToEnd() => scroll.ScrollToEnd();
    internal void Snap(string file)
    {
        UpdateLayout(); var c = (FrameworkElement)Content; var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) { dc.DrawRectangle(Background, null, new(0, 0, c.ActualWidth, c.ActualHeight)); dc.DrawRectangle(new VisualBrush(c) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, c.ActualWidth, c.ActualHeight) }, null, new(0, 0, c.ActualWidth, c.ActualHeight)); }
        var rt = new RenderTargetBitmap((int)(c.ActualWidth * 1.5), (int)(c.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32); rt.Render(v);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rt)); using var f = File.Create(file); enc.Save(f);
    }
    public async Task Shots(string dir)
    {
        void Shot(string name) => Snap(Path.Combine(dir, name + ".png"));
        if (Environment.GetEnvironmentVariable("DI_PART") != "test")
        {
            int i = 0; foreach (var n in sections.Keys) { Go(n); await Task.Delay(250); Shot($"set-{i++}"); }
            find.Text = "顏色"; await Task.Delay(150); Shot("set-find"); find.Text = "沒這個"; await Task.Delay(100); Shot("set-none"); Go("提醒"); scroll.ScrollToVerticalOffset(200); await Task.Delay(150); Shot("set-up");
            cfg.PillCustom = true; Go("膠囊"); await Task.Delay(150); Shot("set-pill"); cfg.PillCustom = false; cfg.Macros = [new() { Name = "開始讀書", Icon = "\uE7BE", Steps = [new() { Do = Services.Act.Open, Value = @"C:\Users\Public\Documents" }, new() { Do = Services.Act.Volume, Value = "20" }, new() { Do = Services.Act.Scene, Value = "class" }, new() { Do = Services.Act.Lock }] }, new() { Name = "休息" }]; Go("按鈕"); await Task.Delay(150); Shot("set-macro"); cfg.Macros = []; cfg.Rules = [new() { When = Services.When.Ram, Value = "90" }, new() { When = Services.When.AppEnd, Value = "blender", Say = "算圖好了", Sound = "game" }, new() { When = Services.When.Notice, Value = "媽媽" }, new() { When = Services.When.AppStart }]; ruleOpen = cfg.Rules[1].Id; Go("自訂提醒"); await Task.Delay(150); Shot("set-rules"); ruleOpen = cfg.Rules[0].Id; Go("自訂提醒"); await Task.Delay(100); Shot("set-rules2"); cfg.Rules = []; ruleOpen = "";
            fontOpen = true; Go("風格"); for (int k = 0; k < 60 && fonts == null; k++) await Task.Delay(50); scroll.ScrollToVerticalOffset(560); await Task.Delay(200); Shot("set-style2"); scroll.ScrollToVerticalOffset(1130); await Task.Delay(400); Shot("set-style3"); scroll.ScrollToEnd(); await Task.Delay(200); Shot("set-style4"); fontOpen = false;
            double w = Width; Width = 400; await Task.Delay(200); Go("風格"); await Task.Delay(100); Shot("set-tiny"); Width = 760; await Task.Delay(200); Shot("set-wide"); Width = w; await Task.Delay(100);
        }
        if (Environment.GetEnvironmentVariable("DI_PART") == "pics") return; if (Environment.GetEnvironmentVariable("DI_PART") == "set") { string only; try { only = await Poke() + "\n" + await island.PokeControl() + "\n" + await island.PokeRules() + "\n" + await island.PokeStyle(dir); } catch (Exception e) { only = "失敗 " + e; } File.WriteAllText(Path.Combine(dir, "poke.txt"), only + "\n"); return; }
        string r; try { r = await Poke() + "\n" + await island.Poke() + "\n" + await island.PokePlus() + "\n" + await island.PokeFiles() + "\n" + await island.PokeLink() + "\n" + await island.PokeScene() + "\n" + await island.PokeControl() + "\n" + await island.PokeRules() + "\n" + await island.PokeStyle(dir) + "\n" + await island.PokePin(dir) + "\n" + await island.PokeSongs(); } catch (Exception e) { r = "失敗 " + e; }
        File.WriteAllText(Path.Combine(dir, "poke.txt"), r + "\n");
    }
}
