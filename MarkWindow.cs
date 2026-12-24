using System.Globalization;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DynamicIsland.Controls;

namespace DynamicIsland;

public enum MarkEnd { None, Copy, File, Pin, Long }
public enum MarkTool { Arrow, Box, Oval, Pen, Marker, Text, Number, Mosaic }

/// 畫上去的一筆。座標和粗細都是螢幕的真像素，存出來才會和看到的一樣清楚。
sealed class Mark { public MarkTool Tool; public Color Color; public double Size; public List<Point> P = new(); public string Text = ""; public double Wrap; public int No; public BitmapSource? Tiles; }

/// 截圖標註：把主螢幕凍住，框一塊，直接在上面畫。截圖只在記憶體裡，按了複製或存檔才會出去。
sealed class MarkWindow : Window
{
    internal static readonly (MarkTool Tool, string Name)[] Tools = [(MarkTool.Arrow, "箭頭"), (MarkTool.Box, "方框"), (MarkTool.Oval, "圓圈"), (MarkTool.Pen, "畫筆"), (MarkTool.Marker, "螢光筆"), (MarkTool.Text, "文字"), (MarkTool.Number, "編號"), (MarkTool.Mosaic, "馬賽克")];
    static readonly (string Hex, string Name)[] Colors = [("#FF3B30", "紅"), ("#FFD60A", "黃"), ("#32D74B", "綠"), ("#0A84FF", "藍"), ("#FFFFFF", "白"), ("#000000", "黑")];
    readonly int[] px; readonly int w, h; readonly double k; readonly Settings cfg;
    readonly RectangleGeometry hole = new(); readonly Rectangle frame = new() { Stroke = Paint.Blue, StrokeThickness = 2, Visibility = Visibility.Hidden };
    readonly Border pad = new() { Background = Brushes.Transparent, Cursor = Cursors.Cross }, tip, bar; readonly TextBlock say; readonly Canvas top = new(); readonly Host host;
    readonly List<Mark> marks = new(), undone = new(); Mark? now; Point? from; TextBox? box; bool sure;
    public Int32Rect? Area { get; private set; } public BitmapSource? Result { get; private set; } public MarkEnd End { get; private set; } internal int Count => marks.Count; internal bool Typing => box != null;

    public MarkWindow(int[] pixels, int width, int height, Settings settings)
    {
        (px, w, h, cfg) = (pixels, width, height, settings); Paint.KeepDark(this); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; Background = Brushes.Black; Title = "截圖標註"; Foreground = Paint.White; FontFamily = (FontFamily)Application.Current.FindResource("Ui");
        Left = Top = 0; Width = SystemParameters.PrimaryScreenWidth; Height = SystemParameters.PrimaryScreenHeight; k = w / Width; host = new(k); InputMethod.SetIsInputMethodEnabled(this, false); Focusable = true;
        say = new TextBlock { Foreground = Paint.White, FontSize = 14 }; tip = new Border { Background = Paint.Of("#E60A0A0C"), CornerRadius = new(16), Padding = new(16, 8, 16, 8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 24, 0, 0), IsHitTestVisible = false, Child = say };
        bar = new Border { Background = Paint.Of("#F2141417"), BorderBrush = Paint.Of("#33FFFFFF"), BorderThickness = new(1), CornerRadius = new(16), Padding = new(7, 6, 7, 6), Visibility = Visibility.Collapsed, Cursor = Cursors.Arrow, MaxWidth = Width - 16 };
        var c = new Canvas { IsHitTestVisible = false }; c.Children.Add(frame); top.Children.Add(bar); var g = new Grid { ClipToBounds = true };
        g.Children.Add(new Image { Source = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4), Stretch = Stretch.Fill }); g.Children.Add(host); g.Children.Add(new System.Windows.Shapes.Path { Fill = Paint.Of("#80000000"), Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new(0, 0, Width, Height)), hole) });
        g.Children.Add(c); g.Children.Add(pad); g.Children.Add(top); g.Children.Add(tip); Content = g; Restart();

        pad.MouseLeftButtonDown += (_, e) => { pad.CaptureMouse(); Down(e.GetPosition(this)); }; pad.MouseMove += (_, e) => { if (pad.IsMouseCaptured) Move(e.GetPosition(this)); }; pad.MouseLeftButtonUp += (_, e) => { if (pad.IsMouseCaptured) { pad.ReleaseMouseCapture(); Up(e.GetPosition(this)); } };
        pad.LostMouseCapture += (_, _) => { if (now != null && Mouse.LeftButton != MouseButtonState.Released) { host.Remove(now); now = null; } if (Mouse.LeftButton != MouseButtonState.Released) from = null; }; pad.MouseRightButtonDown += (_, _) => { if (box != null) EndText(true); else if (Area == null) Close(); else if (marks.Count == 0) Restart(); };
        PreviewKeyDown += Keys; Loaded += (_, _) => { Activate(); Focus(); };
        // 還沒框好就切走＝不截了。框好之後切到別的視窗要讓開，回來再蓋上去，畫到一半的東西才不會不見
        Activated += (_, _) => Topmost = true; Deactivated += (_, _) => { if (Area != null) Topmost = false; else if (IsVisible && from == null) Dispatcher.BeginInvoke(() => { if (IsVisible) Close(); }); };
    }
    void Say(string s) { say.Text = s; tip.Visibility = s == "" ? Visibility.Collapsed : Visibility.Visible; }
    void Restart() { Area = null; hole.Rect = Rect.Empty; frame.Visibility = Visibility.Hidden; bar.Visibility = Visibility.Collapsed; Say("拖曳框一塊，點一下就是整個螢幕，按 Esc 取消"); }

    // ───────── 滑鼠 ─────────
    Point In(Point p) { var r = Area!.Value; return new(Math.Clamp(p.X * k, r.X, r.X + r.Width), Math.Clamp(p.Y * k, r.Y, r.Y + r.Height)); }
    double Px(double thin, double mid, double thick) => (cfg.MarkSize switch { 0 => thin, 2 => thick, _ => mid }) * k;
    double Line => Px(3, 5, 9);

    internal void Down(Point p)
    {
        sure = false; if (Area is not { } r) { from = p; return; } Say(""); if (box != null) { EndText(true); return; } // 點旁邊＝這段字打完了
        if (!new Rect(r.X, r.Y, r.Width, r.Height).Contains(p.X * k, p.Y * k)) return; var a = In(p);
        if (cfg.MarkTool == MarkTool.Text) { StartText(a); return; }
        now = new() { Tool = cfg.MarkTool, Color = (Color)ColorConverter.ConvertFromString(cfg.MarkColor), Size = cfg.MarkTool == MarkTool.Mosaic ? Px(12, 20, 36) : cfg.MarkTool == MarkTool.Number ? Px(13, 17, 24) : Line, P = [a, a], No = marks.Count(m => m.Tool == MarkTool.Number) + 1 };
        host.Draw(now);
    }
    internal void Move(Point p)
    {
        if (Area == null) { if (from is { } a) { hole.Rect = new Rect(a, p); Outline(hole.Rect); } return; } if (now == null) return; var b = In(p);
        if (now.Tool is MarkTool.Pen or MarkTool.Marker) { if ((b - now.P[^1]).Length < 2) return; if (now.P is [var x, var y] && x == y) now.P.RemoveAt(1); now.P.Add(b); }
        else if (now.Tool == MarkTool.Number) now.P = [b, b]; else { now.P[1] = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? Even(now.P[0], b, now.Tool) : b; if (now.Tool == MarkTool.Mosaic) now.Tiles = Tile(now.P[0], now.P[1], now.Size); }
        host.Draw(now);
    }
    internal void Up(Point p)
    {
        if (Area == null) { if (from is not { } a) return; from = null; Pick(SnipWindow.ToPixels(new Rect(a, p), Width, Height, w, h) ?? new Int32Rect(0, 0, w, h)); return; }
        if (now is not { } m) return; Move(p); now = null; if (m.Tool is MarkTool.Arrow or MarkTool.Box or MarkTool.Oval or MarkTool.Mosaic && (m.P[1] - m.P[0]).Length < 5 * k) { host.Remove(m); return; } Add(m); // 手滑點一下不算
    }
    /// 按住 Shift：框變正方形、箭頭變水平垂直或 45 度。
    Point Even(Point a, Point b, MarkTool t)
    {
        var v = b - a; var r = Area!.Value; if (t == MarkTool.Arrow) { double g = Math.Round(Math.Atan2(v.Y, v.X) / (Math.PI / 4)) * Math.PI / 4; b = a + new Vector(Math.Cos(g), Math.Sin(g)) * v.Length; } else { double s = Math.Min(Math.Abs(v.X), Math.Abs(v.Y)); b = a + new Vector(Math.Sign(v.X) * s, Math.Sign(v.Y) * s); }
        return new(Math.Clamp(b.X, r.X, r.X + r.Width), Math.Clamp(b.Y, r.Y, r.Y + r.Height));
    }
    void Add(Mark m) { marks.Add(m); undone.Clear(); DrawBar(); }
    internal void Undo() { if (box != null) { EndText(false); return; } if (marks.Count == 0) return; var m = marks[^1]; marks.RemoveAt(marks.Count - 1); undone.Add(m); host.Remove(m); DrawBar(); }
    internal void Redo() { if (undone.Count == 0) return; var m = undone[^1]; undone.RemoveAt(undone.Count - 1); marks.Add(m); host.Draw(m); DrawBar(); }

    void Outline(Rect r) { frame.Visibility = Visibility.Visible; Canvas.SetLeft(frame, r.X - 2); Canvas.SetTop(frame, r.Y - 2); frame.Width = r.Width + 4; frame.Height = r.Height + 4; }
    internal void Pick(Int32Rect r) { Area = r; hole.Rect = new(r.X / k, r.Y / k, r.Width / k, r.Height / k); Outline(hole.Rect); Say("選工具直接畫。畫之前按右鍵可以重新框"); bar.Visibility = Visibility.Visible; DrawBar(); }

    // ───────── 鍵盤和打字 ─────────
    void Keys(object s, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (box != null) { if (e.Key == Key.Escape) EndText(false); else if (e.Key == Key.Enter && !shift) EndText(true); else if (e.Key == Key.Enter) { int at = box.SelectionStart; box.SelectedText = "\n"; box.Select(at + 1, 0); } else return; e.Handled = true; return; }
        if (e.Key == Key.Escape) { e.Handled = true; Leave(); return; } if (Area == null) return; e.Handled = true;
        if (e.Key == Key.Enter || ctrl && e.Key == Key.C) Done(MarkEnd.Copy); else if (ctrl && e.Key == Key.S) Done(MarkEnd.File); else if (ctrl && e.Key == Key.T) Done(MarkEnd.Pin); else if (ctrl && (e.Key == Key.Y || shift && e.Key == Key.Z)) Redo(); else if (ctrl && e.Key == Key.Z) Undo();
        else if (!ctrl && e.Key is >= Key.D1 and <= Key.D8) Use(Tools[e.Key - Key.D1].Tool); else e.Handled = false;
    }
    /// 畫了東西才會多問一次，免得手滑全沒了。
    void Leave() { if (marks.Count == 0 || sure) { Close(); return; } sure = true; Say("再按一次 Esc 就不要這張了"); }

    void StartText(Point a)
    {
        double size = Px(18, 26, 40) / k; var b = box = new TextBox { FontSize = size, FontWeight = FontWeights.SemiBold, FontFamily = FontFamily, Foreground = Paint.Of(cfg.MarkColor), CaretBrush = Paint.Of(cfg.MarkColor), Background = Paint.Of(Bright((Color)ColorConverter.ConvertFromString(cfg.MarkColor)) ? "#66000000" : "#66FFFFFF"), BorderBrush = Paint.Blue, BorderThickness = new(1), Padding = new(2, 0, 2, 0), MinWidth = 60, MaxLength = 1000, TextWrapping = TextWrapping.Wrap, Tag = a };
        var r = Area!.Value; b.MaxWidth = Math.Max(60, (r.X + r.Width - a.X) / k); InputMethod.SetIsInputMethodEnabled(b, true); Canvas.SetLeft(b, a.X / k); Canvas.SetTop(b, a.Y / k - size * .7); top.Children.Add(b); Dispatcher.BeginInvoke(() => { b.Focus(); Keyboard.Focus(b); });
    }
    internal void Write(string s) { if (box != null) box.Text = s; }
    internal void EndText(bool keep)
    {
        if (box is not { } b) return; box = null; top.Children.Remove(b); Focus(); var a = (Point)b.Tag; if (!keep || b.Text.Trim() == "") return;
        var m = new Mark { Tool = MarkTool.Text, Color = ((SolidColorBrush)b.Foreground).Color, Size = b.FontSize * k, Text = b.Text.TrimEnd(), Wrap = b.MaxWidth * k, P = [new(a.X + 5 * k, a.Y - b.FontSize * .7 * k + k)] }; host.Draw(m); Add(m);
    }

    // ───────── 工具列 ─────────
    internal void Use(MarkTool t) { EndText(true); cfg.MarkTool = t; DrawBar(); }
    void DrawBar()
    {
        pad.Cursor = cfg.MarkTool == MarkTool.Text ? Cursors.IBeam : Cursors.Cross; var p = new WrapPanel(); bar.Child = p; bool mosaic = cfg.MarkTool == MarkTool.Mosaic; int n = 1;
        Button Add(object content, string name, Action go, bool on = false, double width = 34) { var b = new Button { Style = (Style)Application.Current.FindResource("Btn"), Content = content, Width = width, Height = 32, Padding = new(0), HorizontalContentAlignment = HorizontalAlignment.Center, Background = on ? (Brush)FindResource("CardHot") : Brushes.Transparent, ToolTip = name }; System.Windows.Automation.AutomationProperties.SetName(b, name); b.Click += (_, _) => go(); p.Children.Add(b); return b; }
        void Gap() => p.Children.Add(new Border { Width = 1, Height = 20, Background = Paint.WhiteTrack, Margin = new(6, 0, 6, 0) });
        foreach (var (t, name) in Tools) Add(ToolIcon(t, cfg.MarkTool == t ? Paint.Blue : Paint.White), $"{name}（{n++}）", () => Use(t), cfg.MarkTool == t); Gap();
        foreach (var (hex, name) in Colors) { bool on = !mosaic && hex == cfg.MarkColor; var g = new Grid { Width = 22, Height = 22, Opacity = mosaic ? .3 : 1 }; g.Children.Add(new Ellipse { Stroke = on ? Paint.White : Brushes.Transparent, StrokeThickness = 2 }); g.Children.Add(new Ellipse { Fill = Paint.Of(hex), Stroke = Paint.Of("#66FFFFFF"), StrokeThickness = 1, Margin = new(4) }); Add(g, name, () => { EndText(true); cfg.MarkColor = hex; DrawBar(); }, false, 26).IsEnabled = !mosaic; } Gap();
        foreach (var (i, d, name) in new[] { (0, 5.0, "細"), (1, 9.0, "中"), (2, 14.0, "粗") }) Add(new Ellipse { Width = d, Height = d, Fill = cfg.MarkSize == i ? Paint.Blue : Paint.White }, name, () => { EndText(true); cfg.MarkSize = i; DrawBar(); }, cfg.MarkSize == i, 28); Gap();
        TextBlock Ico(string s) => new() { Text = s, FontFamily = (FontFamily)Application.Current.FindResource("Ico"), FontSize = 14 }; TextBlock T(string s, Brush b) => new() { Text = s, FontSize = 13, Foreground = b };
        Button u = Add(Ico("\uE7A7"), "復原（Ctrl+Z）", Undo), r = Add(Ico("\uE7A6"), "重做（Ctrl+Y）", Redo); u.IsEnabled = marks.Count > 0; r.IsEnabled = undone.Count > 0; u.Opacity = u.IsEnabled ? 1 : .35; r.Opacity = r.IsEnabled ? 1 : .35; Gap();
        var lon = Add(T("長截圖", Paint.White), marks.Count > 0 ? "已經畫了東西，要先復原才能改拍長截圖" : "框裡的內容邊捲邊接成一張", () => Done(MarkEnd.Long), false, 58); lon.IsEnabled = marks.Count == 0; lon.Opacity = lon.IsEnabled ? 1 : .35; ToolTipService.SetShowOnDisabled(lon, true); Add(T("釘住", Paint.White), "釘在螢幕上（Ctrl+T）", () => Done(MarkEnd.Pin), false, 48);
        Add(T("取消", Paint.Gray), "不要這張（Esc）", Close, false, 48); Add(T("存檔", Paint.White), "存成 PNG，並放進暫存區（Ctrl+S）", () => Done(MarkEnd.File), false, 48); var ok = Add(new TextBlock { Text = "複製", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Paint.Of("#0A0A0C") }, "複製到剪貼簿（Enter）", () => Done(MarkEnd.Copy), false, 58); ok.Background = Paint.Blue;
        // 放在框的下面；放不下就上面；再不行就疊在框裡
        bar.Measure(new Size(Width - 16, double.PositiveInfinity)); var s = bar.DesiredSize; var f = hole.Rect; double y = f.Bottom + 12; if (y + s.Height > Height - 8) y = f.Top - 12 - s.Height; if (y < 8) y = Math.Min(f.Bottom, Height) - s.Height - 14;
        Canvas.SetLeft(bar, Math.Clamp(f.Right - s.Width, 8, Math.Max(8, Width - s.Width - 8))); Canvas.SetTop(bar, y);
    }
    static FrameworkElement ToolIcon(MarkTool t, Brush b)
    {
        FrameworkElement Shape(string d, bool fill = false) => new System.Windows.Shapes.Path { Data = Geometry.Parse(d), Stroke = fill ? null : b, Fill = fill ? b : null, StrokeThickness = 1.7, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 16, Height = 16 };
        FrameworkElement Ico(string s) => new TextBlock { Text = s, FontFamily = (FontFamily)Application.Current.FindResource("Ico"), FontSize = 15, Foreground = b };
        if (t == MarkTool.Number) { var g = new Grid { Width = 17, Height = 17 }; g.Children.Add(new Ellipse { Stroke = b, StrokeThickness = 1.5 }); g.Children.Add(new TextBlock { Text = "1", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = b, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }); return g; }
        return t switch
        {
            MarkTool.Arrow => Shape("M2,14 L14,2 M6,2 H14 V10"), MarkTool.Box => Shape("M2,3 H14 V13 H2 Z"), MarkTool.Oval => Shape("M8,2 A6,6 0 1 1 7.99,2 Z"), MarkTool.Pen => Ico("\uE76D"), MarkTool.Marker => Ico("\uE7E6"),
            MarkTool.Text => new TextBlock { Text = "T", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = b }, _ => Shape("M1,1 H6 V6 H1 Z M11,1 H15 V6 H11 Z M6,6 H11 V11 H6 Z M1,11 H6 V15 H1 Z M11,11 H15 V15 H11 Z", true)
        };
    }

    // ───────── 畫 ─────────
    /// 每一筆一層，畫新的時候不用重畫舊的。
    sealed class Host : FrameworkElement
    {
        readonly VisualCollection all; readonly Dictionary<Mark, DrawingVisual> of = new(); readonly ScaleTransform down;
        public Host(double k) { all = new(this); down = new(1 / k, 1 / k); down.Freeze(); IsHitTestVisible = false; }
        public void Draw(Mark m) { if (!of.TryGetValue(m, out var v)) { of[m] = v = new() { Transform = down }; all.Add(v); } using var dc = v.RenderOpen(); Paint1(dc, m); }
        public void Remove(Mark m) { if (of.Remove(m, out var v)) all.Remove(v); }
        protected override int VisualChildrenCount => all.Count; protected override Visual GetVisualChild(int i) => all[i];
    }
    static bool Bright(Color c) => c.R * .299 + c.G * .587 + c.B * .114 > 150;
    static void Paint1(DrawingContext dc, Mark m)
    {
        var b = new SolidColorBrush(m.Color); b.Freeze(); Pen Pen(Brush x, double t) { var p = new Pen(x, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; p.Freeze(); return p; } Point a = m.P[0], z = m.P[^1]; var face = new Typeface(new FontFamily("Segoe UI Variable Text, Microsoft JhengHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        switch (m.Tool)
        {
            case MarkTool.Box: dc.DrawRectangle(null, Pen(b, m.Size), new Rect(a, z)); break;
            case MarkTool.Oval: var o = new Rect(a, z); dc.DrawEllipse(null, Pen(b, m.Size), new(o.X + o.Width / 2, o.Y + o.Height / 2), o.Width / 2, o.Height / 2); break;
            case MarkTool.Arrow:
                var v = z - a; if (v.Length < 1) break; double head = Math.Min(m.Size * 4.6, v.Length * .6); v.Normalize(); var side = new Vector(-v.Y, v.X) * head * .52; var neck = z - v * head; dc.DrawLine(Pen(b, m.Size), a, neck);
                var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(z, true, true); c.PolyLineTo([neck + side, neck - side], true, true); } g.Freeze(); dc.DrawGeometry(b, Pen(b, m.Size * .3), g); break;
            case MarkTool.Pen: case MarkTool.Marker:
                bool hi = m.Tool == MarkTool.Marker; if (hi) { b = new SolidColorBrush(m.Color) { Opacity = .4 }; b.Freeze(); } var pen = Pen(b, m.Size * (hi ? 4.5 : 1)); if (m.P.Count < 2 || a == z && m.P.Count == 2) { dc.DrawEllipse(b, null, a, pen.Thickness / 2, pen.Thickness / 2); break; }
                var line = new StreamGeometry(); using (var c = line.Open()) { c.BeginFigure(a, false, false); for (int i = 1; i < m.P.Count - 1; i++) c.QuadraticBezierTo(m.P[i], m.P[i] + (m.P[i + 1] - m.P[i]) / 2, true, true); c.LineTo(z, true, true); } line.Freeze(); dc.DrawGeometry(null, pen, line); break;
            case MarkTool.Text:
                var ft = new FormattedText(m.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, m.Size, b, 1) { MaxTextWidth = Math.Max(20, m.Wrap) }; dc.DrawGeometry(null, Pen(Paint.Of(Bright(m.Color) ? "#CC000000" : "#E6FFFFFF"), m.Size * .16), ft.BuildGeometry(a)); dc.DrawText(ft, a); break; // 描一圈邊，什麼底色上都看得到
            case MarkTool.Number:
                dc.DrawEllipse(b, Pen(Paint.Of(Bright(m.Color) ? "#99000000" : "#FFFFFFFF"), m.Size * .13), z, m.Size, m.Size); var no = new FormattedText(m.No.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, m.Size * (m.No > 9 ? 1.0 : 1.2), Bright(m.Color) ? Brushes.Black : Brushes.White, 1); dc.DrawText(no, new(z.X - no.Width / 2, z.Y - no.Height / 2)); break;
            case MarkTool.Mosaic: if (m.Tiles is { } t) { var r = Whole(a, z); dc.DrawImage(t, new(r.X, r.Y, r.Width, r.Height)); } break;
        }
    }
    static Int32Rect Whole(Point a, Point b) { int x0 = (int)Math.Floor(Math.Min(a.X, b.X)), y0 = (int)Math.Floor(Math.Min(a.Y, b.Y)), x1 = (int)Math.Ceiling(Math.Max(a.X, b.X)), y1 = (int)Math.Ceiling(Math.Max(a.Y, b.Y)); return new(x0, y0, x1 - x0, y1 - y0); }

    /// 每一格換成平均色。原本的細節已經不在裡面，存出去的圖還原不回來。
    BitmapSource? Tile(Point a, Point b, double size)
    {
        var r = Whole(a, b); int n = Math.Max(4, (int)size); if (r.Width < 1 || r.Height < 1) return null; var o = new int[r.Width * r.Height];
        for (int cy = 0; cy < r.Height; cy += n) for (int cx = 0; cx < r.Width; cx += n)
        {
            int ex = Math.Min(cx + n, r.Width), ey = Math.Min(cy + n, r.Height), c = (ex - cx) * (ey - cy); long R = 0, G = 0, B = 0; for (int y = cy; y < ey; y++) for (int x = cx; x < ex; x++) { int p = px[(r.Y + y) * w + r.X + x]; R += p >> 16 & 255; G += p >> 8 & 255; B += p & 255; }
            int avg = (int)(R / c) << 16 | (int)(G / c) << 8 | (int)(B / c); for (int y = cy; y < ey; y++) Array.Fill(o, avg, y * r.Width + cx, ex - cx);
        }
        var s = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgr32, null, o, r.Width * 4); s.Freeze(); return s;
    }

    internal BitmapSource Render()
    {
        var r = Area!.Value; var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.NearestNeighbor);
        using (var dc = v.RenderOpen()) { dc.DrawImage(BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgr32, null, SnipWindow.Crop(px, w, r), r.Width * 4), new(0, 0, r.Width, r.Height)); dc.PushTransform(new TranslateTransform(-r.X, -r.Y)); foreach (var m in marks) Paint1(dc, m); }
        var t = new RenderTargetBitmap(r.Width, r.Height, 96, 96, PixelFormats.Pbgra32); t.Render(v); var flat = new FormatConvertedBitmap(t, PixelFormats.Bgr32, null, 0); var o = new WriteableBitmap(flat); o.Freeze(); return o;
    }
    void Done(MarkEnd how) { EndText(true); try { if (how != MarkEnd.Long) Result = Render(); End = how; } catch (Exception e) when (e is OutOfMemoryException or System.Runtime.InteropServices.COMException) { Log.Write("截圖標註", e); Say("記憶體不夠，框小一點再試"); return; } Close(); }

    /// 開發用：不開視窗，直接畫出現在的樣子。
    internal RenderTargetBitmap Preview() { var c = (FrameworkElement)Content; c.Measure(new Size(Width, Height)); c.Arrange(new Rect(0, 0, Width, Height)); c.UpdateLayout(); var b = new RenderTargetBitmap((int)Width, (int)Height, 96, 96, PixelFormats.Pbgra32); b.Render(c); return b; }
}
