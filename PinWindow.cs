using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Controls;

namespace DynamicIsland;

/// 釘在螢幕最上層的圖片。拖曳移動；滾輪放大縮小，圖比視窗長時改成上下捲；Ctrl+滾輪一定是縮放；Shift+滾輪調透明度。點它不會搶走正在用的視窗。
sealed class PinWindow : Window
{
    readonly BitmapSource img; readonly Border bar; readonly TextBlock info; readonly System.Windows.Threading.DispatcherTimer hush = new() { Interval = TimeSpan.FromSeconds(1) }; double zoom = 1; Point grab; Point? down;
    internal double Zoom => zoom; readonly double wide, tall, roomW, roomH; double ox, oy; readonly Image pic; // wide、tall＝100% 時的大小，ox、oy＝圖比視窗大時看到哪裡
    internal double Seen => oy + Height; internal double Long => tall * zoom; bool Over => tall * zoom > Height + 1;

    /// at＝原本在螢幕上的哪裡（視窗座標）；沒給就放正中央。k＝幾個像素算一格。
    public PinWindow(BitmapSource image, Point? at, double k, Action<BitmapSource> copy, Action<BitmapSource> save)
    {
        img = image; (wide, tall) = (img.PixelWidth / k, img.PixelHeight / k); Paint.KeepDark(this); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = false; Title = "釘住的圖"; Cursor = Cursors.SizeAll; UseLayoutRounding = true; FontFamily = (FontFamily)Application.Current.FindResource("Ui"); Foreground = Paint.White;
        var area = SystemParameters.WorkArea; (roomW, roomH) = (area.Width * .9, area.Height * .88); double fit = Math.Min(1, Math.Min(roomW / wide, roomH / tall)); zoom = wide * fit < Math.Min(wide, 320) * .8 ? Math.Min(1, roomW / wide) : fit; // 很長的圖縮到放得下會看不清楚，就照原寬、用捲的
        var g = new Grid { ClipToBounds = true }; var hold = new Canvas(); pic = new Image { Source = img, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }; RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality); hold.Children.Add(pic); g.Children.Add(hold); var edge = new Border { BorderBrush = Paint.Of("#80808080"), BorderThickness = new(1) }; g.Children.Add(edge);
        info = new TextBlock { FontSize = 12, Foreground = Paint.White }; var tag = new Border { Background = Paint.Of("#D90A0A0C"), CornerRadius = new(9), Padding = new(9, 4, 9, 4), Margin = new(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Child = info, Visibility = Visibility.Collapsed, IsHitTestVisible = false }; g.Children.Add(tag);
        var row = new StackPanel { Orientation = Orientation.Horizontal }; bar = new Border { Background = Paint.Of("#E60A0A0C"), CornerRadius = new(11), Padding = new(3), Margin = new(6), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = row, Visibility = Visibility.Collapsed, Cursor = Cursors.Arrow }; g.Children.Add(bar); Content = g;
        void Add(string icon, string name, Action go, bool always = false) { var b = new Button { Style = (Style)Application.Current.FindResource("IconBtn"), Content = icon, FontSize = 12, Width = 28, Height = 26, ToolTip = name, Tag = always }; System.Windows.Automation.AutomationProperties.SetName(b, name); b.Click += (_, _) => go(); row.Children.Add(b); }
        Add("\uE8C8", "複製", () => copy(img)); Add("\uE74E", "存檔", () => save(img)); Add("\uE9A6", "原本的大小", () => Scale(1, new(ActualWidth / 2, ActualHeight / 2))); Add("\uE711", "關掉", Close, true);
        hush.Tick += (_, _) => { hush.Stop(); tag.Visibility = Visibility.Collapsed; }; void Tell(string s) { info.Text = s; tag.Visibility = Visibility.Visible; hush.Stop(); hush.Start(); }
        MouseEnter += (_, _) => { edge.BorderBrush = Paint.Blue; bool small = ActualWidth < 150; foreach (Button b in row.Children) b.Visibility = small && b.Tag is false ? Visibility.Collapsed : Visibility.Visible; bar.Visibility = Visibility.Visible; }; MouseLeave += (_, _) => { edge.BorderBrush = Paint.Of("#80808080"); bar.Visibility = Visibility.Collapsed; };
        MouseWheel += (_, e) => { double n = e.Delta / 120.0; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { Opacity = Math.Clamp(Opacity + n * .1, .2, 1); Tell($"透明度 {(1 - Opacity) * 100:0}%"); } else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Scale(zoom * Math.Pow(1.12, n), e.GetPosition(this)); Tell($"{zoom * 100:0}%"); } else if (Over) { Scroll(-n * 90); Tell($"{Seen / Long * 100:0}%　Ctrl+滾輪縮放"); } else { Scale(Math.Min(zoom * Math.Pow(1.12, n), Math.Max(zoom, Math.Min(roomW / wide, roomH / tall))), e.GetPosition(this)); Tell($"{zoom * 100:0}%"); } }; // 一般滾輪只放大到剛好放得下，不然會突然變成捲動
        MouseLeftButtonDown += (_, e) => { grab = e.GetPosition(this); down = grab; CaptureMouse(); }; MouseMove += (_, e) => { if (down == null) return; var p = e.GetPosition(this); Left += p.X - grab.X; Top += p.Y - grab.Y; }; MouseLeftButtonUp += (_, _) => { down = null; ReleaseMouseCapture(); }; LostMouseCapture += (_, _) => down = null;
        Size(); if (at is { } a && zoom == 1) (Left, Top) = (a.X, a.Y); else (Left, Top) = (area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE); HwndSource.FromHwnd(h)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool done) => { if (msg != Native.WM_MOUSEACTIVATE) return 0; done = true; return 3; }); };
        Closed += (_, _) => hush.Stop();
    }
    void Size() { Width = Math.Min(wide * zoom, roomW); Height = Math.Min(tall * zoom, roomH); pic.Width = wide * zoom; pic.Height = tall * zoom; Scroll(0); }
    internal void Scroll(double by) { ox = Math.Clamp(ox, 0, Math.Max(0, wide * zoom - Width)); oy = Math.Clamp(oy + by, 0, Math.Max(0, tall * zoom - Height)); Canvas.SetLeft(pic, -ox); Canvas.SetTop(pic, -oy); }
    /// 以滑鼠指的地方為中心縮放。
    internal void Scale(double to, Point p)
    {
        to = Math.Clamp(to, Math.Min(1, 40 / Math.Min(wide, tall)), 6); if (to > .96 && to < 1.04) to = 1; double u = (p.X + ox) / zoom, v = (p.Y + oy) / zoom, w0 = Width, h0 = Height, x = Left + p.X, y = Top + p.Y; zoom = to; Size();
        // 放得下就讓滑鼠底下的點不動；放不下時視窗照比例留在原地，改移動裡面的圖
        double px = wide * zoom > Width + 1 ? p.X * Width / w0 : u * zoom, py = tall * zoom > Height + 1 ? p.Y * Height / h0 : v * zoom; Left = x - px; Top = y - py; ox = u * zoom - px; oy = v * zoom - py; Scroll(0);
    }
}
