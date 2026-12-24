using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland.Controls;

static class Paint
{
    public static SolidColorBrush Of(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    static SolidColorBrush Of(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    // 深色底和淺色底各一組，亮黃色這類在淺色底上看不清楚的會換成深一點的
    static readonly Brush[] Night = [Of("#5AC8FA"), Of("#FF6B9E"), Of("#FFD60A"), Of("#32D74B"), Of("#FF9F0A"), Of("#FF5A52"), Of("#C58BFF")], Day = [Of("#0A7FC2"), Of("#D92C6B"), Of("#A87900"), Of("#1C8F38"), Of("#C75F00"), Of("#D8322A"), Of("#8544D1")];
    public static Brush Cyan = Night[0], Pink = Night[1], Yellow = Night[2], Green = Night[3], Orange = Night[4], Red = Night[5], Purple = Night[6];
    public static Brush Ink = Of("#F5F5F7"), Dim = Of("#A1A1AA"), Track = Of("#3AFFFFFF"), Card = Of("#1CFFFFFF"), CardHot = Of("#2EFFFFFF"), Edge = Of("#26FFFFFF"), Base = Of("#0A0A0C"), Page = Of("#131316"), Float = Of("#333339"), On = Of("#32B14A"), Knob = Of("#F5F5F7");
    /// 蓋在別的畫面上的工具列（截圖標註、釘圖）固定深色，不跟著風格變。
    public static readonly Brush White = Of("#F5F5F7"), Gray = Of("#A1A1AA"), WhiteTrack = Of("#3AFFFFFF"), Blue = Night[0]; static readonly Brush DarkText = Of("#0A0A0C");
    public static void KeepDark(FrameworkElement w) { w.Resources["Ink"] = White; w.Resources["Dim"] = Gray; w.Resources["Card"] = Of("#1CFFFFFF"); w.Resources["CardHot"] = Of("#2EFFFFFF"); }

    public const string Fallback = "Segoe UI Variable Text, Microsoft JhengHei UI"; public static FontWeight Weight = FontWeights.Normal; static string font = ""; static double round = 1;
    static Typeface Face = new(new FontFamily(Fallback), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    /// 卡片和按鈕的圓角，跟著動態島的圓角一起變方或變圓。
    public static CornerRadius R(double r) => new(r * round);
    /// 把程式一開始就記住的顏色換成現在這組的。
    public static Brush Now(Brush b) { int i = Array.IndexOf(Night, b); if (i < 0) i = Array.IndexOf(Day, b); return i < 0 ? b : new[] { Cyan, Pink, Yellow, Green, Orange, Red, Purple }[i]; }
    /// 放在這個顏色上面的字。
    public static Brush Over(Brush b) => b is SolidColorBrush s && Shade.Over(s.Color) == Shade.White ? White : DarkText;
    /// 淡淡的底，例如自己說的話、剛複製的那一格。
    public static Brush Soft(Brush b) => Of(Shade.Mix(((SolidColorBrush)Base).Color, ((SolidColorBrush)b).Color, .32));
    /// 和底色太接近就往文字的顏色靠。
    public static Brush Fit(Brush b) => b is SolidColorBrush s && Shade.Contrast(s.Color, ((SolidColorBrush)Base).Color) < 1.9 ? Of(Shade.Mix(s.Color, ((SolidColorBrush)Ink).Color, .5)) : b;

    /// 換一組顏色。回傳「舊的 → 新的」，畫面上已經用著舊顏色的東西照著換。
    public static Dictionary<Brush, Brush> Use(Shade s, IslandStyle style, bool first = false)
    {
        var map = new Dictionary<Brush, Brush>(); void Set(ref Brush now, Color c) { if (((SolidColorBrush)now).Color == c) return; var b = Of(c); map[now] = b; now = b; } void Pick(ref Brush now, Brush b) { if (now != b) { map[now] = b; now = b; } }
        Set(ref Ink, s.Ink); Set(ref Dim, s.Dim); Set(ref Track, s.Track); Set(ref Card, s.Card); Set(ref CardHot, s.CardHot); Set(ref Edge, s.Edge); Set(ref Base, s.Base); Set(ref Page, Shade.Mix(s.Base, s.Ink, .038)); Set(ref Float, Shade.Mix(s.Base, s.Ink, .18));
        var on = s.Accent ?? Color.FromRgb(0x32, 0xB1, 0x4A); Set(ref On, on); Set(ref Knob, Shade.Contrast(on, Shade.White) < 1.35 ? Shade.Black : Shade.White);
        var p = s.Light ? Day : Night; Pick(ref Cyan, p[0]); Pick(ref Pink, p[1]); Pick(ref Yellow, p[2]); Pick(ref Green, p[3]); Pick(ref Orange, p[4]); Pick(ref Red, p[5]); Pick(ref Purple, p[6]);
        var w = style.Bold < 0 ? FontWeights.Light : style.Bold > 0 ? FontWeights.SemiBold : FontWeights.Normal; double r = Math.Clamp(style.Round / 28, 0, 1.15); var f = style.Font == "" ? Fallback : style.Font + ", " + Fallback;
        if (!first && map.Count == 0 && w == Weight && r == round && f == font) return map; (Weight, round, font) = (w, r, f); var ui = new FontFamily(f); Face = new(ui, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        // 一次整包換掉，不要一個一個改，每改一次整個畫面都要重算
        if (Application.Current is { } app) { var d = new ResourceDictionary { ["Ui"] = ui, ["Ink"] = Ink, ["Dim"] = Dim, ["Track"] = Track, ["Card"] = Card, ["CardHot"] = CardHot, ["Base"] = Base, ["On"] = On, ["Knob"] = Knob, ["R12"] = R(12), ["R14"] = R(14) }; app.Resources.MergedDictionaries[0] = d; }
        return map;
    }
    /// 整棵畫面走一遍，用著舊顏色的換成新的；自己畫的控制項重畫。
    public static void Repaint(DependencyObject o, Dictionary<Brush, Brush> map)
    {
        List<(DependencyProperty, Brush)>? hits = null; var e = o.GetLocalValueEnumerator(); while (e.MoveNext()) if (e.Current.Value is Brush b && !e.Current.Property.ReadOnly && map.TryGetValue(b, out var to)) (hits ??= []).Add((e.Current.Property, to));
        if (hits != null) foreach (var (p, b) in hits) o.SetValue(p, b); if (o is Ring or SlideBar or PingBars or WeekBars or Bars) ((UIElement)o).InvalidateVisual();
        foreach (var c in LogicalTreeHelper.GetChildren(o)) if (c is DependencyObject d) Repaint(d, map);
    }
    public static FormattedText Text(string s, double size, Brush b, Visual v) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, b, VisualTreeHelper.GetDpi(v).PixelsPerDip);
}

/// 動態島外圍的陰影或光暈。用幾圈越來越淡的線畫，比內建的模糊效果省很多。
public sealed class Halo : FrameworkElement
{
    Rect at; double round, reach, drop; Pen[] rings = [];
    public Halo() => IsHitTestVisible = false;
    public static double Reach(IslandStyle s) => s.Shine == Shine.None ? 0 : 4 + s.ShineSize * .26;
    public void Dress(IslandStyle s, Color c)
    {
        reach = Reach(s); drop = s.Shine == Shine.Shadow ? reach * .22 : 0; int n = reach == 0 ? 0 : Math.Clamp((int)(reach / 2), 4, 12); rings = new Pen[n]; Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < n; i++) { var b = new SolidColorBrush(Color.FromArgb((byte)((s.Shine == Shine.Shadow ? 74 : 130) * Math.Pow(1 - (double)i / n, 2)), c.R, c.G, c.B)); b.Freeze(); rings[i] = new Pen(b, reach / n + .4); rings[i].Freeze(); } InvalidateVisual();
    }
    public void Around(Rect r, double corner) { if (rings.Length == 0 || r == at && corner == round) return; (at, round) = (r, corner); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc) { if (at.Width < 1) return; double step = reach / Math.Max(1, rings.Length); for (int i = 0; i < rings.Length; i++) { var r = at; double g = (i + .5) * step; r.Offset(0, drop); r.Inflate(g, g); dc.DrawRoundedRectangle(null, rings[i], r, round + g, round + g); } }
}

/// 圓環儀表。Value 0~100，小於 0 表示沒有資料。
public sealed class Ring : FrameworkElement
{
    public string Label { get; set; } = ""; public double Radius { get; set; } = 32;
    double value = -1; string text = "—"; Brush color = Paint.Cyan;
    public void Set(double v, string t, Brush b) { if (Math.Abs(v - value) < .5 && t == text && b == color) return; (value, text, color) = (v, t, b); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double r = Radius, cx = ActualWidth / 2, cy = r + 5;
        dc.DrawEllipse(null, new Pen(Paint.Track, 7), new Point(cx, cy), r, r);
        if (value > 0.5)
        {
            double a = Math.Min(value, 99.9) / 100 * 2 * Math.PI;
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(new Point(cx, cy - r), false, false); c.ArcTo(new Point(cx + r * Math.Sin(a), cy - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true, false); }
            dc.DrawGeometry(null, new Pen(Paint.Now(color), 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
        var t = Paint.Text(text, r > 40 ? 25 : text.Length > 4 ? 12 : 17, value < 0 ? Paint.Dim : Paint.Ink, this); dc.DrawText(t, new Point(cx - t.Width / 2, cy - t.Height / 2));
        var l = Paint.Text(Label, 12, Paint.Dim, this); dc.DrawText(l, new Point(cx - l.Width / 2, cy + r + 9));
    }
}

/// 拉桿。可以拖、點，也可以用方向鍵。
public sealed class SlideBar : FrameworkElement
{
    public double Min { get; set; } = 0; public double Max { get; set; } = 100; public double Step { get; set; } = 1; public Brush Color { get; set; } = Paint.Cyan;
    double value; public double Value { get => value; set { if (IsMouseCaptured) return; this.value = Math.Clamp(value, Min, Max); InvalidateVisual(); } }
    /// 第二個參數：true＝放開了，可以存檔
    public event Action<double, bool>? Changed;
    public SlideBar() { Height = 26; Cursor = Cursors.Hand; IsVisibleChanged += (_, _) => InvalidateVisual(); }

    void To(double v, bool done) { v = Math.Clamp(Math.Round(v / Step) * Step, Min, Max); bool moved = v != value; value = v; InvalidateVisual(); if (moved || done) Changed?.Invoke(v, done); }
    double At(MouseEventArgs e) => Min + (e.GetPosition(this).X - 8) / Math.Max(1, ActualWidth - 16) * (Max - Min);
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (Focusable) Focus(); CaptureMouse(); To(At(e), false); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) To(At(e), false); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (!IsMouseCaptured) return; ReleaseMouseCapture(); To(value, true); e.Handled = true; }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        int d = e.Key is Key.Left or Key.Down ? -1 : e.Key is Key.Right or Key.Up ? 1 : 0; if (d == 0) return;
        To(value + d * Step, true); e.Handled = true;
    }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 16) return; double w = ActualWidth, y = ActualHeight / 2, x = 8 + (w - 16) * Math.Clamp((value - Min) / (Max - Min), 0, 1); // 亮度可能比拉得到的最小值還低
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, ActualHeight));
        dc.DrawRoundedRectangle(Paint.Track, null, new Rect(0, y - 3, w, 6), 3, 3);
        var ink = Paint.Now(Color); dc.DrawRoundedRectangle(ink, null, new Rect(0, y - 3, x, 6), 3, 3);
        dc.DrawEllipse(Paint.Ink, IsKeyboardFocused ? new Pen(ink, 3) : null, new Point(x, y), 8, 8);
    }
}

/// 每一根是一次 Ping，越高越慢，紅色是掉包。
public sealed class PingBars : FrameworkElement
{
    int[] data = [];
    public void Set(int[] d) { data = (int[])d.Clone(); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        if (data.Length == 0) return;
        double step = ActualWidth / data.Length, w = Math.Max(2, step - 3), top = Math.Max(60, data.Max());
        for (int i = 0; i < data.Length; i++)
        {
            int v = data[i]; bool none = v == int.MinValue, lost = v == -1;
            double h = none ? 3 : lost ? ActualHeight : Math.Max(4, ActualHeight * v / top);
            dc.DrawRoundedRectangle(none ? Paint.Track : lost ? Paint.Red : v > 120 ? Paint.Orange : Paint.Green, null, new Rect(i * step, ActualHeight - h, w, h), 1.5, 1.5);
        }
    }
}

/// 最近七天的長條，最右邊是今天。
public sealed class WeekBars : FrameworkElement
{
    public double Floor { get; set; } = 30; double[] v = []; Brush color = Paint.Orange;
    public void Set(double[] minutes, Brush b) { if (v.SequenceEqual(minutes) && b == color) return; (v, color) = (minutes, b); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        if (v.Length == 0) return; double step = ActualWidth / v.Length, h = ActualHeight - 16, max = Math.Max(Floor, v.Max());
        for (int i = 0; i < v.Length; i++)
        {
            double x = i * step + step / 2, y = v[i] <= 0 ? 3 : Math.Max(4, h * v[i] / max); bool today = i == v.Length - 1;
            dc.DrawRoundedRectangle(v[i] <= 0 ? Paint.Track : Paint.Now(color), null, new Rect(x - 6, h - y, 12, y), 3, 3);
            var t = Paint.Text("日一二三四五六"[(int)DateTime.Today.AddDays(i - v.Length + 1).DayOfWeek].ToString(), 10.5, today ? Paint.Ink : Paint.Dim, this); dc.DrawText(t, new Point(x - t.Width / 2, h + 2));
        }
    }
}

/// 播放音樂時跳動的小長條。
public sealed class Bars : FrameworkElement
{
    double t; public void Step() { t += .55; InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        for (int i = 0; i < 4; i++)
        {
            double h = ActualHeight * (.3 + .7 * Math.Abs(Math.Sin(t * (.8 + i * .23) + i * 1.7)));
            dc.DrawRoundedRectangle(Paint.Pink, null, new Rect(i * 5, (ActualHeight - h) / 2, 3, h), 1.5, 1.5);
        }
    }
}
