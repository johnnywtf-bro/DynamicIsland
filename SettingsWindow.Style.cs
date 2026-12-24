using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 設定裡的風格、膠囊文字和自訂按鈕。
public sealed partial class SettingsWindow
{
    void Later() => Dispatcher.BeginInvoke(() => { if (!Searching) Go(now); });
    static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// 設定視窗跟著動態島換顏色，但底一定是不透明的純色，才看得清楚。
    internal void Dress(Dictionary<Brush, Brush> map)
    {
        FontWeight = Paint.Weight; if (map.Count > 0) { Paint.Repaint(this, map); Background = Paint.Page; Foreground = Paint.Ink; TitleColor(); } mark?.Invoke();
    }
    void TitleColor()
    {
        var h = new WindowInteropHelper(this).Handle; if (h == 0) return; var c = ((SolidColorBrush)Paint.Page).Color; DwmSetWindowAttribute(h, 20, Shade.Lum(c) < .4 ? 1 : 0, 4); DwmSetWindowAttribute(h, 35, c.R | c.G << 8 | c.B << 16, 4);
    }

    // ───────── 風格 ─────────
    Action? mark; string sayStyle = ""; bool fontOpen; static List<(string Name, string Show)>? fonts;
    void StylePage()
    {
        var frames = new List<(IslandStyle Style, Border Frame)>(); mark = () => { foreach (var (s, f) in frames) f.BorderBrush = s.Same(cfg) ? Paint.Cyan : Brushes.Transparent; };
        Head("現成的風格", "按一下就套用，下面每一項都能再細調"); Shelf(IslandStyle.Ready, false);
        if (cfg.Styles.Count > 0) { Head("我的風格", "同名再存一次就會蓋過去"); Shelf(cfg.Styles, true); }
        var name = Box("", _ => { }, narrow ? 100 : 130); name.MaxLength = 16; name.ToolTip = "取個名字"; var keep = new StackPanel { Orientation = Orientation.Horizontal }; keep.Children.Add(name); var ok = Button(Text("存起來"), () => Keep(name.Text), true); ok.Margin = new(6, 0, 0, 0); keep.Children.Add(ok); Row("存成我的風格", "把現在的樣子記下來", keep);
        name.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; Keep(name.Text); } };
        var share = new StackPanel { Orientation = Orientation.Horizontal }; share.Children.Add(Button(Text("匯入…"), ImportStyle, true)); var ex = Button(Text("匯出…"), ExportStyle, true); ex.Margin = new(6, 0, 0, 0); share.Children.Add(ex); Row("和朋友分享", "存成一個檔案，只有樣子，不含你的其他設定", share);
        if (sayStyle != "") { Note(sayStyle); sayStyle = ""; }

        TextBlock? clash = null; void Fits() { if (clash == null) return; bool bad = cfg.TextColor != "" && Shade.Make(cfg, 1, true).Ink != Shade.Of(cfg.TextColor, Colors.Red); clash.Text = bad ? "這個字色和底色太接近會看不清楚，先幫你用自動的。" : ""; clash.Visibility = bad ? Visibility.Visible : Visibility.Collapsed; }
        Head("顏色"); Swatches("重點色", [("", "每頁自己的顏色"), ("#5AC8FA", "天空藍"), ("#FF6B9E", "粉紅"), ("#32D74B", "綠"), ("#C58BFF", "紫"), ("#FF9F0A", "橘"), ("#F5F5F7", "白")], () => cfg.Accent, v => cfg.Accent = v);
        Swatches("底色", [("#0A0A0C", "黑"), ("#0B1B33", "深藍"), ("#1B1030", "深紫"), ("#0C2418", "墨綠"), ("#331320", "酒紅"), ("#F7F7FA", "白"), ("#FFE3EC", "淡粉")], () => cfg.Background, v => { cfg.Background = v; Fits(); });
        Swatches("漸層的另一色", [("", "不要漸層"), ("#24103F", "紫"), ("#0B5C6E", "藍綠"), ("#A63D2F", "橘紅"), ("#3A4560", "灰藍"), ("#DFE6FF", "淡藍"), ("#FFFFFF", "白")], () => cfg.Background2, v => { bool flip = cfg.Background2 == "" != (v == ""); cfg.Background2 = v; if (flip) Later(); Fits(); }, "\uE711");
        if (cfg.Background2 != "") One([(90.0, "往下"), (0.0, "往右"), (45.0, "往右下"), (315.0, "往右上")], () => cfg.Angle, v => cfg.Angle = v);
        Swatches("文字顏色", [("", "自動，看底色決定"), ("#F5F5F7", "白"), ("#17171B", "黑"), ("#D2FFE0", "淡綠"), ("#FFF3E4", "米色"), ("#CFE8FF", "淡藍")], () => cfg.TextColor, v => { cfg.TextColor = v; Fits(); }, "\uE8D2");
        clash = Note(""); Fits();
        Slide("不透明度", 40, 100, 5, "%", () => cfg.Opacity, v => cfg.Opacity = v);

        Head("底圖", "會蓋過底色。圖片會另外存一份，原本的檔案搬走也沒關係"); var pic = new StackPanel { Orientation = Orientation.Horizontal };
        if (cfg.Picture != "") { var off = Button(Text("拿掉"), () => { cfg.Picture = ""; Apply(); Go(now); }); pic.Children.Add(off); } pic.Children.Add(Button(Text("選圖片…"), PickPicture, true)); Row("圖片", cfg.Picture == "" ? "沒有用" : "使用中", pic);
        if (cfg.Picture != "") { Slide("調暗", 0, 90, 5, "%", () => cfg.PictureDim, v => { cfg.PictureDim = v; Fits(); }); Slide("取圖片的哪裡", 0, 100, 5, "%", () => cfg.PictureSpot, v => cfg.PictureSpot = v); Note("0% 是最上面，100% 是最下面。"); }

        Head("形狀和邊框"); Slide("圓角", 0, 40, 1, "", () => cfg.Round, v => cfg.Round = v); Slide("邊框粗細", 0, 4, .5, "", () => cfg.EdgeWidth, v => cfg.EdgeWidth = v);
        Swatches("邊框顏色", [("", "自動"), ("#5CFFFFFF", "淡白"), ("#5AC8FA", "天空藍"), ("#FF6B9E", "粉紅"), ("#39FF7A", "螢光綠"), ("#FFC857", "金")], () => cfg.EdgeColor, v => cfg.EdgeColor = v, "\uE8D2");
        Label("外圍"); One([(Shine.None, "沒有"), (Shine.Shadow, "陰影"), (Shine.Glow, "發光")], () => cfg.Shine, v => { cfg.Shine = v; Later(); }); if (cfg.Shine != Shine.None) Slide("外圍大小", 10, 100, 5, "%", () => cfg.ShineSize, v => cfg.ShineSize = v);
        if (cfg.Shine == Shine.Glow) Swatches("發光顏色", [("", "跟著重點色"), ("#00E5FF", "青"), ("#FF4FD8", "桃紅"), ("#39FF7A", "螢光綠"), ("#FFC857", "金"), ("#F5F5F7", "白")], () => cfg.ShineColor, v => cfg.ShineColor = v);

        Head("字型"); Row("字型", cfg.Font == "" ? "預設" : cfg.Font, Button(Text(fontOpen ? "收起來" : "換字型…"), () => { fontOpen = !fontOpen; Go(now); }, true)); if (fontOpen) FontList();
        Label("粗細"); One([(-1, "細"), (0, "標準"), (1, "粗")], () => cfg.Bold, v => cfg.Bold = v);

        Head("動畫"); Slide("速度", 50, 200, 10, "%", () => cfg.Speed, v => cfg.Speed = v); Slide("彈跳程度", 0, 100, 5, "%", () => cfg.Bounce, v => cfg.Bounce = v);
        Label("跳出提醒時"); One([(PopMove.Plain, "平常"), (PopMove.Flash, "閃邊框"), (PopMove.Shake, "抖一下")], () => cfg.PopMove, v => cfg.PopMove = v); page.Children.Add(AtLeft(Button(Text("跳一個試試"), island.TryPop, true))); mark();

        void Shelf(IReadOnlyList<IslandStyle> all, bool mine)
        {
            var g = new UniformGrid { Columns = tiny ? 2 : ActualWidth > 700 ? 4 : 3, Margin = new(-4, 0, -4, 0) }; page.Children.Add(g);
            foreach (var s in all)
            {
                var p = new StackPanel(); p.Children.Add(Mini(s)); var t = new DockPanel { Margin = new(2, 6, 0, 0) }; if (mine) { var x = Button(Glyph("\uE711", 9, Paint.Dim), () => { cfg.Styles.Remove(s); Apply(); island.TidyPictures(); Go(now); }); x.Padding = new(5); x.ToolTip = "刪除這個風格"; System.Windows.Automation.AutomationProperties.SetName(x, "刪除 " + s.StyleName); DockPanel.SetDock(x, Dock.Right); t.Children.Add(x); }
                t.Children.Add(new TextBlock { Text = s.StyleName, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = mine ? TextAlignment.Left : TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center }); p.Children.Add(t);
                var frame = new Border { BorderThickness = new(2), CornerRadius = Paint.R(13), Padding = new(6, 8, 6, 5), Child = p }; frames.Add((s, frame)); var b = Button(frame, () => { island.UseStyle(s); Go(now); }); b.Padding = new(0); b.Margin = new(2); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; System.Windows.Automation.AutomationProperties.SetName(b, s.StyleName); g.Children.Add(b); spots.Add(new(now, head, s.StyleName, "", g));
            }
        }
        void Keep(string n)
        {
            n = n.Trim(); if (n == "") { sayStyle = "先取個名字，才找得到。"; Go(now); return; } var s = ((IslandStyle)cfg).Copy(); s.StyleName = n; int i = cfg.Styles.FindIndex(x => x.StyleName == n); if (i >= 0) cfg.Styles[i] = s; else if (cfg.Styles.Count >= 24) { sayStyle = "最多存 24 個，先刪掉不用的。"; Go(now); return; } else cfg.Styles.Add(s); cfg.StyleName = n; sayStyle = $"「{n}」存好了。"; Apply(); island.TidyPictures(); Go(now);
        }
    }
    void Label(string s) => page.Children.Add(new TextBlock { Text = s, FontSize = 12, Foreground = Paint.Dim, Margin = new(2, 8, 0, 6) });

    /// 小小的動態島，照那個風格畫。
    FrameworkElement Mini(IslandStyle s)
    {
        var d = Shade.Make(s, VisualTreeHelper.GetDpi(this).DpiScaleX, true); var ink = Solid(d.Ink); var font = new FontFamily(s.Font == "" ? Paint.Fallback : s.Font + ", " + Paint.Fallback); var line = new DockPanel { Margin = new(9, 0, 9, 0) };
        var i = Glyph("\uE9D9", 11, Solid(d.Accent ?? (d.Light ? Color.FromRgb(0x0A, 0x7F, 0xC2) : Color.FromRgb(0x5A, 0xC8, 0xFA)))); line.Children.Add(i); var r = new TextBlock { Text = "49°", FontSize = 10, Foreground = Solid(d.Dim), FontFamily = font, FontWeight = FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(r, Dock.Right); line.Children.Add(r); line.Children.Add(new TextBlock { Text = "12:30", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = ink, FontFamily = font, Margin = new(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var body = new Border { Height = 30, Background = d.Back, BorderBrush = Solid(d.Edge), BorderThickness = new(s.EdgeWidth), CornerRadius = new(Math.Min(15, s.Round)), Child = line }; if (s.Shine == Shine.None) return body;
        var g = new Grid(); var halo = new Halo(); var less = s.Copy(); less.ShineSize = 12; halo.Dress(less, d.Glow); g.Children.Add(halo); g.Children.Add(body); g.SizeChanged += (_, _) => halo.Around(new(0, 0, g.ActualWidth, g.ActualHeight), Math.Min(15, s.Round)); return g;
    }

    void PickPicture()
    {
        if (Pick("圖片|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff;*.heic") is not { } f) return;
        try { cfg.Picture = Pictures.Add(f); Apply(); } catch (FileToolException e) { sayStyle = e.Message; } Go(now); if (sayStyle == "") island.TidyPictures();
    }
    void ExportStyle()
    {
        var n = cfg.StyleName == "" ? "我的風格" : cfg.StyleName; var d = new Microsoft.Win32.SaveFileDialog { FileName = string.Concat(n.Split(Path.GetInvalidFileNameChars())) + IslandStyle.Ext, Filter = $"動態島風格|*{IslandStyle.Ext}" }; if (d.ShowDialog(this) != true) return;
        try { IslandStyle.Export(cfg, d.FileName); sayStyle = "匯出好了，把檔案傳給朋友，在這裡按「匯入」就能用。"; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("匯出風格", e); sayStyle = "存不進去，換個資料夾試試。"; } Go(now);
    }
    void ImportStyle() { if (Pick($"動態島風格|*{IslandStyle.Ext}") is { } f) TakeStyle(f); }
    void TakeStyle(string f)
    {
        try
        {
            var s = IslandStyle.Import(f); var n = s.StyleName; for (int i = 2; cfg.Styles.Any(x => x.StyleName == s.StyleName && !x.Same(s)); i++) s.StyleName = $"{(n.Length > 13 ? n[..13] : n)} {i}"; if (cfg.Styles.All(x => x.StyleName != s.StyleName) && cfg.Styles.Count < 24) cfg.Styles.Add(s); island.UseStyle(s); sayStyle = $"換成「{s.StyleName}」了，也存進我的風格。";
        }
        catch (FileToolException e) { sayStyle = e.Message + "。"; }
        Go(now);
    }

    void FontList()
    {
        var box = new StackPanel(); var type = new TextBox { Background = Paint.Card, Foreground = Paint.Ink, CaretBrush = Paint.Ink, BorderBrush = Paint.Track, Padding = new(8, 6, 8, 6), Margin = new(0, 2, 0, 6), MaxLength = 40, ToolTip = "打字找字型" }; Round(type); System.Windows.Automation.AutomationProperties.SetName(type, "找字型"); Label("打字找字型"); page.Children.Add(type); page.Children.Add(box); if (indexing) return;
        void Show()
        {
            box.Children.Clear(); if (fonts == null) { box.Children.Add(new TextBlock { Text = "讀取字型中…", Foreground = Paint.Dim }); return; } var q = type.Text.Trim(); var hit = fonts.Where(f => q == "" || f.Show.Contains(q, StringComparison.CurrentCultureIgnoreCase) || f.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            var w = new WrapPanel(); foreach (var (n, s) in hit.Take(24).Prepend(("", "預設"))) { bool on = cfg.Font == n; var b = Button(new TextBlock { Text = s, FontFamily = new(n == "" ? Paint.Fallback : n + ", " + Paint.Fallback), FontSize = 14, Foreground = on ? Paint.Over(Paint.Cyan) : Paint.Ink }, () => { cfg.Font = n; Apply(); Go(now); }, true); if (on) b.Background = Paint.Cyan; b.Margin = new(0, 0, 6, 6); System.Windows.Automation.AutomationProperties.SetName(b, s); w.Children.Add(b); }
            box.Children.Add(w); if (hit.Count > 24) box.Children.Add(new TextBlock { Text = $"還有 {hit.Count - 24} 種，打字可以找", FontSize = 12, Foreground = Paint.Dim, Margin = new(2, 0, 0, 4) });
        }
        type.TextChanged += (_, _) => Show(); Show(); if (fonts == null) _ = Task.Run(ReadFonts).ContinueWith(t => Dispatcher.BeginInvoke(() => { fonts = t.IsCompletedSuccessfully ? t.Result : []; Show(); }));
    }
    /// 這台電腦裝的字型，中文名稱的排前面。只有圖案、沒有字的不列。
    static List<(string, string)> ReadFonts()
    {
        string[] signs = ["Wingdings", "Webdings", "Marlett", "Symbol", "MDL2", "Icons", "MT Extra", "Emoji", "Barcode"]; var zh = System.Windows.Markup.XmlLanguage.GetLanguage("zh-tw"); var o = new List<(string Name, string Show)>();
        foreach (var f in System.Windows.Media.Fonts.SystemFontFamilies) { var n = f.Source; if (n.IndexOfAny(['\\', '/', '#', ':', ',']) >= 0 || signs.Any(x => n.Contains(x))) continue; o.Add((n, f.FamilyNames.TryGetValue(zh, out var s) ? s : n)); }
        return o.OrderBy(x => x.Show.Any(c => c > 0x2E80) ? 0 : 1).ThenBy(x => x.Show, StringComparer.CurrentCulture).ToList();
    }

    // ───────── 大小與位置 ─────────
    void PlacePage()
    {
        Slide("大小", 70, 150, 5, "%", () => cfg.Scale, v => cfg.Scale = v); Slide("離螢幕上緣", 0, 60, 2, " px", () => cfg.TopGap, v => cfg.TopGap = v);
        Toggle("鎖定位置", "打開後就不會不小心拖動", () => cfg.LockPosition, v => cfg.LockPosition = v); Row("左右位置", "展開後按住空白處可以拖曳", Button(Text("移回正中央"), () => { cfg.OffsetX = 0; Apply(); }, true));
    }

    // ───────── 膠囊 ─────────
    void Pill()
    {
        Head("平常顯示什麼"); One([(false, "從清單挑"), (true, "自己排文字")], () => cfg.PillCustom, v => { cfg.PillCustom = v; Later(); });
        if (!cfg.PillCustom) { Label("照你點的順序排列，第一個會用粗體"); Chips(IslandWindow.IdleChoices, k => cfg.IdleItems.Contains(k), k => { if (!cfg.IdleItems.Remove(k)) cfg.IdleItems.Add(k); }, k => cfg.IdleItems.IndexOf(k) + 1); }
        else
        {
            var t = new TextBox { Text = cfg.PillText, Background = Paint.Card, Foreground = Paint.Ink, CaretBrush = Paint.Ink, BorderBrush = Paint.Track, Padding = new(10, 8, 10, 8), FontSize = 14, MaxLength = 120, Margin = new(0, 2, 0, 6) }; Round(t); System.Windows.Automation.AutomationProperties.SetName(t, "膠囊文字"); page.Children.Add(t); spots.Add(new(now, head, "膠囊文字", "自己排", t));
            var see = Note(""); void See() { var s = island.PillNow(); see.Text = s == "" ? "現在沒有東西可以顯示，會先顯示時間。" : "現在會顯示：" + s; } See(); t.TextChanged += (_, _) => { cfg.PillText = t.Text; Apply(); See(); };
            Label("按一下加進去，{ } 裡的會換成真的數字"); var w = new WrapPanel(); foreach (var (n, _) in IslandWindow.Tokens) { var b = Button(Text(n), () => { int at = t.IsKeyboardFocused || t.CaretIndex > 0 ? t.CaretIndex : t.Text.Length; t.Text = t.Text.Insert(at, "{" + n + "}"); t.CaretIndex = at + n.Length + 2; t.Focus(); }, true); b.Focusable = false; b.Margin = new(0, 0, 6, 6); w.Children.Add(b); } page.Children.Add(w);
            Note("用「｜」分段：第一段是粗體，後面的靠右、顏色比較淡。這台電腦量不到的那一段會自動藏起來。也可以打自己的話和表情符號（表情符號是單色的）。");
        }
        var icons = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var (g, n) in new[] { ("", "預設"), ("none", "不要圖示"), ("\uE735", "星星"), ("\uEB52", "愛心"), ("\uE945", "閃電"), ("\uE706", "太陽"), ("\uE708", "月亮"), ("\uE8D6", "音符") }.Take(narrow ? 6 : 8)) { bool on = cfg.PillIcon == g; var b = Button(Glyph(g switch { "" => "\uE9D9", "none" => "\uE711", _ => g }, 14, on ? Paint.Cyan : Paint.Dim), () => { cfg.PillIcon = g; Apply(); Go(now); }, on); b.Padding = new(7, 6, 7, 6); b.ToolTip = n; System.Windows.Automation.AutomationProperties.SetName(b, "圖示：" + n); icons.Children.Add(b); } Row("圖示", "", icons);
        Note("播放音樂、下載、計時或玩遊戲時，膠囊會自動換成那件事。天氣要先在「計時與天氣」填城市。");
        Head("展開方式"); Toggle("滑鼠移上去就展開", "關掉的話要點一下才展開", () => cfg.OpenOnHover, v => cfg.OpenOnHover = v); Slide("移上去多久才展開", 0, 1000, 50, " 毫秒", () => cfg.HoverDelay, v => cfg.HoverDelay = v);
    }

    // ───────── 自訂按鈕 ─────────
    string macro = "";
    void MacroPage()
    {
        Head("按鈕", "一個按鈕照順序做好幾件事，會出現在「控制」頁"); var m = cfg.Macros.FirstOrDefault(x => x.Id == macro) ?? cfg.Macros.FirstOrDefault();
        if (m != null) Chips([.. cfg.Macros.Select(x => (x.Id, x.Name))], k => k == m.Id, k => { macro = k; Later(); }, null);
        if (cfg.Macros.Count < 12) page.Children.Add(AtLeft(Button(Text(m == null ? "做第一個按鈕" : "新增按鈕"), () => { var n = new Macro(); for (int i = 2; cfg.Macros.Any(x => x.Name == n.Name); i++) n.Name = $"新按鈕 {i}"; cfg.Macros.Add(n); macro = n.Id; Changed(); }, true)));
        if (m == null) { Note("例如「開始讀書」：打開講義資料夾、音量調到 20、開始番茄鐘。"); return; }

        Head(m.Name); Input("名稱", "", () => m.Name, v => { if (v != "") m.Name = v.Length > 12 ? v[..12] : v; Changed(); });
        var icons = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var g in new[] { "\uE945", "\uE7BE", "\uE7FC", "\uE735", "\uE8D6", "\uE716", "\uE80F", "\uE8BD" }.Take(narrow ? 5 : 8)) { var b = Button(Glyph(g, 15, m.Icon == g ? Paint.Cyan : Paint.Dim), () => { m.Icon = g; Changed(); }, m.Icon == g); b.Padding = new(7, 6, 7, 6); icons.Children.Add(b); } Row("圖示", "", icons);
        Head("要做的事", m.Steps.Count == 0 ? "從下面挑，按一下就加進來" : "由上到下一件一件做");
        for (int i = 0; i < m.Steps.Count; i++)
        {
            int at = i; var s = m.Steps[i]; var k = Macro.Kind(s.Do); var p = new StackPanel { Orientation = Orientation.Horizontal }; Editor(p, s, k);
            void Move(int d) { (m.Steps[at], m.Steps[at + d]) = (m.Steps[at + d], m.Steps[at]); Changed(); } Button Small(string icon, string tip, Action go, bool on = true) { var b = Button(Glyph(icon, 11, Paint.Dim), go); b.Padding = new(6, 7, 6, 7); b.ToolTip = tip; b.IsEnabled = on; System.Windows.Automation.AutomationProperties.SetName(b, $"{tip} {at + 1}"); p.Children.Add(b); return b; }
            Small("\uE70E", "往前", () => Move(-1), at > 0); Small("\uE70D", "往後", () => Move(1), at < m.Steps.Count - 1); Small("\uE711", "拿掉", () => { m.Steps.RemoveAt(at); Changed(); }); Row($"{at + 1}. {k.Name}", k.Need is Need.File or Need.Text ? s.Value == "" ? "還沒填" : s.Value : "", p);
        }
        if (m.Steps.Count < 12) { Label("加一件事"); var w = new WrapPanel(); foreach (var k in Macro.Kinds) { var b = Button(Text(k.Name), () => { m.Steps.Add(new() { Do = k.Do, Value = First(k) }); Changed(); }, true); b.Margin = new(0, 0, 6, 6); w.Children.Add(b); spots.Add(new(now, head, k.Name, "", w)); } page.Children.Add(w); }
        var end = new StackPanel { Orientation = Orientation.Horizontal }; var go = Button(Text("試一下"), () => island.RunMacro(m), true); go.IsEnabled = m.Steps.Count > 0; end.Children.Add(go); var del = Button(Text("刪除這個按鈕"), () => { cfg.Macros.Remove(m); macro = ""; Changed(); }, true); del.Margin = new(6, 0, 0, 0); end.Children.Add(del); page.Children.Add(AtLeft(end));

        void Changed() { island.FillMacros(); Apply(); Go(now); }
        string First(StepKind k) => k.Need switch { Need.Number => k.Start.ToString("0"), Need.Scene => cfg.Scenes.FirstOrDefault()?.Id ?? "", Need.Page => Tab.Today.ToString(), Need.Style => IslandStyle.Ready[0].StyleName, _ => "" };
        void Editor(StackPanel p, Step s, StepKind k)
        {
            void Choice((string, string)[] all) { var name = all.FirstOrDefault(a => a.Item1 == s.Value).Item2 ?? "選一個"; var b = Button(new TextBlock { Text = name + "  ▾", MaxWidth = narrow ? 96 : 140, TextTrimming = TextTrimming.CharacterEllipsis }, () => { }, true); System.Windows.Automation.AutomationProperties.SetName(b, k.Name + "：" + name); b.Margin = new(0, 0, 4, 0); p.Children.Add(b);
                b.Click += (_, _) =>
                {
                    var list = new StackPanel(); var drop = new Popup { PlacementTarget = b, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Child = new Border { Background = Paint.Page, BorderBrush = Paint.Track, BorderThickness = new(1), CornerRadius = Paint.R(12), Padding = new(5), Margin = new(0, 4, 0, 0), Child = new ScrollViewer { MaxHeight = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } } };
                    foreach (var (v, n) in all) { var x = Button(new TextBlock { Text = n, Foreground = v == s.Value ? Paint.Cyan : Paint.Ink }, () => { drop.IsOpen = false; s.Value = v; Changed(); }); x.HorizontalContentAlignment = HorizontalAlignment.Left; list.Children.Add(x); } drop.IsOpen = true;
                };
            }
            switch (k.Need)
            {
                case Need.Number: var n = Box(s.Value, v => { s.Value = double.TryParse(v, out var x) ? Math.Clamp(x, k.Min, k.Max).ToString("0.#") : k.Start.ToString("0"); Changed(); }, 50); n.MaxLength = 5; p.Children.Add(n); p.Children.Add(new TextBlock { Text = k.Unit, Foreground = Paint.Dim, Margin = new(5, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center }); break;
                case Need.Text: p.Children.Add(Box(s.Value, v => { s.Value = v; Changed(); }, narrow ? 90 : 150)); break;
                case Need.File: p.Children.Add(Box(s.Value, v => { s.Value = v.Trim('"'); Changed(); }, narrow ? 70 : 120)); var b = Button(Glyph("\uE8E5", 13), () => { if (Pick("所有檔案|*.*") is { } f) { s.Value = f; Changed(); } }); b.Padding = new(7, 6, 7, 6); b.ToolTip = "選檔案或程式"; p.Children.Add(b); break;
                case Need.Scene: Choice([.. cfg.Scenes.Select(x => (x.Id, x.Name))]); break;
                case Need.Page: Choice([.. island.tabs.Select(t => (t.Id.ToString(), t.Name))]); break;
                case Need.Style: Choice([.. cfg.Styles.Concat(IslandStyle.Ready).Select(x => (x.StyleName, x.StyleName)).Distinct()]); break;
            }
        }
    }
}
