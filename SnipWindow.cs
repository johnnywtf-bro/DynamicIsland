using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DynamicIsland.Controls;

namespace DynamicIsland;

/// 把主螢幕凍住，讓使用者框一塊。按 Esc 或右鍵取消。
sealed class SnipWindow : Window
{
    readonly int[] px; readonly int w, h; Point? from;
    readonly RectangleGeometry hole = new(); readonly Rectangle frame = new() { Stroke = Paint.Blue, StrokeThickness = 2, Visibility = Visibility.Hidden };
    public Int32Rect? Picked { get; private set; }

    public SnipWindow(int[] pixels, int width, int height, string say = "拖曳框選要抓的文字，按 Esc 取消")
    {
        (px, w, h) = (pixels, width, height); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false; Cursor = Cursors.Cross; Background = Brushes.Black; Title = "框選";
        Left = Top = 0; Width = SystemParameters.PrimaryScreenWidth; Height = SystemParameters.PrimaryScreenHeight;
        var full = new RectangleGeometry(new(0, 0, Width, Height)); var c = new Canvas(); c.Children.Add(frame);
        var tip = new Border { Background = Paint.Of("#E60A0A0C"), CornerRadius = new(16), Padding = new(16, 8, 16, 8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 24, 0, 0), IsHitTestVisible = false, Child = new TextBlock { Text = say, Foreground = Paint.White, FontSize = 14, FontFamily = (FontFamily)Application.Current.FindResource("Ui") } };
        var g = new Grid(); g.Children.Add(new Image { Source = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4), Stretch = Stretch.Fill });
        g.Children.Add(new System.Windows.Shapes.Path { Fill = Paint.Of("#80000000"), Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, hole) }); g.Children.Add(c); g.Children.Add(tip); Content = g;
        MouseLeftButtonDown += (_, e) => { from = e.GetPosition(this); CaptureMouse(); }; MouseRightButtonDown += (_, _) => Close();
        MouseMove += (_, e) => { if (from is { } a) { var r = new Rect(a, e.GetPosition(this)); hole.Rect = r; frame.Visibility = Visibility.Visible; Canvas.SetLeft(frame, r.X - 2); Canvas.SetTop(frame, r.Y - 2); frame.Width = r.Width + 4; frame.Height = r.Height + 4; } };
        MouseLeftButtonUp += (_, e) => { if (from is { } a) { ReleaseMouseCapture(); Picked = ToPixels(new Rect(a, e.GetPosition(this)), ActualWidth, ActualHeight, w, h); Close(); } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); }; Loaded += (_, _) => { Activate(); Focus(); }; Focusable = true;
        Deactivated += (_, _) => { if (IsVisible && from == null && Picked == null) Dispatcher.BeginInvoke(() => { if (IsVisible) Close(); }); };
    }

    /// 開發用：不開視窗，直接畫出框選時的樣子。
    public RenderTargetBitmap Preview(Rect r)
    {
        hole.Rect = r; var c = (FrameworkElement)Content; Content = null; c.Measure(new Size(Width, Height)); c.Arrange(new Rect(0, 0, Width, Height)); c.UpdateLayout();
        var b = new RenderTargetBitmap((int)Width, (int)Height, 96, 96, PixelFormats.Pbgra32); b.Render(c); return b;
    }

    /// 視窗座標換成真正的像素（螢幕可能有放大 125%、200%）。太小的框當成手滑。
    public static Int32Rect? ToPixels(Rect r, double aw, double ah, int w, int h)
    {
        int x0 = (int)Math.Clamp(r.Left * w / aw, 0, w), y0 = (int)Math.Clamp(r.Top * h / ah, 0, h), x1 = (int)Math.Clamp(r.Right * w / aw, 0, w), y1 = (int)Math.Clamp(r.Bottom * h / ah, 0, h);
        return x1 - x0 < 8 || y1 - y0 < 8 ? null : new Int32Rect(x0, y0, x1 - x0, y1 - y0);
    }
    public static int[] Crop(int[] px, int w, Int32Rect r) { var o = new int[r.Width * r.Height]; for (int y = 0; y < r.Height; y++) Array.Copy(px, (r.Y + y) * w + r.X, o, y * r.Width, r.Width); return o; }
}
