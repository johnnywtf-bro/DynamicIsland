using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;

namespace DynamicIsland.Controls;

static class Paint
{
    public static SolidColorBrush Of(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    public static readonly Brush Track = Of("#3AFFFFFF"), Ink = Of("#F5F5F7"), Dim = Of("#A1A1AA");
    public static readonly Brush Cyan = Of("#5AC8FA"), Pink = Of("#FF6B9E"), Yellow = Of("#FFD60A"), Green = Of("#32D74B"), Orange = Of("#FF9F0A"), Red = Of("#FF5A52"), Purple = Of("#C58BFF");
    static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Microsoft JhengHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public static FormattedText Text(string s, double size, Brush b, Visual v) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, b, VisualTreeHelper.GetDpi(v).PixelsPerDip);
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
            dc.DrawGeometry(null, new Pen(color, 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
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
        double w = ActualWidth, y = ActualHeight / 2, x = 8 + (w - 16) * (value - Min) / (Max - Min);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, ActualHeight));
        dc.DrawRoundedRectangle(Paint.Track, null, new Rect(0, y - 3, w, 6), 3, 3);
        dc.DrawRoundedRectangle(Color, null, new Rect(0, y - 3, x, 6), 3, 3);
        dc.DrawEllipse(Paint.Ink, IsKeyboardFocused ? new Pen(Color, 3) : null, new Point(x, y), 8, 8);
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
            dc.DrawRoundedRectangle(v[i] <= 0 ? Paint.Track : color, null, new Rect(x - 6, h - y, 12, y), 3, 3);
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
