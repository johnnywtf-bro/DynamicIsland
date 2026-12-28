using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 長截圖、釘在螢幕上的圖片。
public partial class IslandWindow
{
    // ───────── 釘圖 ─────────
    readonly List<PinWindow> stuck = new(); internal int StuckCount => stuck.Count; const int MaxStuck = 12;
    internal void CloseStuck() { foreach (var p in stuck.ToArray()) p.Close(); }
    PinWindow? Stick(BitmapSource img, Point? at = null)
    {
        if (stuck.Count >= MaxStuck) { Push(new("\uE7BA", "已經釘很多張了", $"最多 {MaxStuck} 張，先關掉幾張", Paint.Orange, 6, false, Tab.Shelf, "全部關掉", CloseStuck, true)); return null; }
        double k = Native.GetSystemMetrics(0) / SystemParameters.PrimaryScreenWidth; if (!img.IsFrozen) img = (BitmapSource)img.GetAsFrozen(); if (at == null && stuck.Count > 0) at = null;
        var p = new PinWindow(img, at, k, CopyShot, i => SaveShot(i)); if (at == null) { p.Left += stuck.Count % 6 * 26; p.Top += stuck.Count % 6 * 26; } p.Closed += (_, _) => stuck.Remove(p); stuck.Add(p); p.Show(); return p;
    }
    async void StickFiles(List<string> files)
    {
        foreach (var f in files.Take(MaxStuck)) { try { var img = await Task.Run(() => { var b = FileTools.Load(f); if (!b.IsFrozen) b.Freeze(); return b; }); if (Stick(img) == null) return; } catch (Exception e) { if (e is not FileToolException) Log.Write("釘圖片", e); toolSay = Plain(e); toolBad = true; FillShelf(); Refit(); return; } }
        keepUntil = default; TryClose();
    }

    // ───────── 長截圖 ─────────
    TaskCompletionSource<MarkEnd>? longEnd; const int EscKey = 90;
    /// 使用者自己捲，我們負責拍和接。回傳接好的圖和他按了什麼。
    async Task<(BitmapSource?, MarkEnd)> LongShot(Int32Rect r)
    {
        double k = Native.GetSystemMetrics(0) / SystemParameters.PrimaryScreenWidth; var end = longEnd = new(); Hold(); var masks = new List<IntPtr> { hwnd }; masks.AddRange(stuck.Select(p => new WindowInteropHelper(p).Handle));
        var (frame, panel, say, info, view) = LongPanel(r, k, a => end.TrySetResult(a)); foreach (var h in masks) Native.SetWindowDisplayAffinity(h, 0x11); Native.RegisterHotKey(hwnd, EscKey, 0, 0x1B); Stitcher st = new(r.Width, r.Height);
        try
        {
            await Task.Delay(200); using var cam = new ScreenGrab(r.X, r.Y, r.Width, r.Height); await cam.Settle(); var px = new int[r.Width * r.Height]; int lost = 0, shown = 0; DateTime drawn = default;
            while (!end.Task.IsCompleted)
            {
                var got = await Task.Run(() => cam.Into(px) ? st.Add(px, Inside(r)) : Stitcher.Step.Same); lost = got == Stitcher.Step.Lost ? lost + 1 : got == Stitcher.Step.Moved ? 0 : lost;
                (say.Text, say.Foreground) = st.Full ? ("已經到最長了，按複製或存檔", Paint.Orange) : lost > 2 ? ("捲太快接不上，往回捲一點", Paint.Orange) : st.Height == r.Height ? ("在框裡慢慢往下捲", Paint.Ink) : ("接好了，可以繼續捲", Paint.Green); info.Text = $"{st.Width} × {st.Height:N0}";
                if (st.Height != shown && DateTime.UtcNow - drawn > TimeSpan.FromMilliseconds(250)) { view.Source = Small(st, 150, 230); shown = st.Height; drawn = DateTime.UtcNow; }
                await Task.WhenAny(end.Task, Task.Delay(40));
            }
        }
        finally { longEnd = null; frame.Close(); panel.Close(); Native.UnregisterHotKey(hwnd, EscKey); foreach (var h in masks) Native.SetWindowDisplayAffinity(h, h == hwnd && rec.Running && cfg.RecordHideIsland ? 0x11u : 0); }
        var act = await end.Task; return act == MarkEnd.None ? (null, act) : (await Task.Run(() => Join(st)), act);
    }
    static int Inside(Int32Rect r) => Native.GetCursorPos(out var p) && p.X >= r.X && p.X < r.X + r.Width && p.Y >= r.Y && p.Y < r.Y + r.Height ? p.Y - r.Y : -1;
    static BitmapSource Join(Stitcher st)
    {
        var b = new WriteableBitmap(st.Width, st.Height, 96, 96, PixelFormats.Bgr32, null); for (int i = 0; i < st.Height; i++) b.WritePixels(new(0, i, st.Width, 1), st.Row(i), st.Width * 4, 0); b.Freeze(); return b;
    }
    /// 縮小的預覽，只看最後面那段會看不出有沒有接錯，所以整張都縮進去。
    static BitmapSource Small(Stitcher st, int mw, int mh)
    {
        double s = Math.Min(1, Math.Min((double)mw / st.Width, (double)mh / st.Height)); int w = Math.Max(1, (int)(st.Width * s)), h = Math.Max(1, (int)(st.Height * s)), n = Math.Clamp((int)(.5 / s), 1, 4); var o = new int[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int R = 0, G = 0, B = 0, c = 0; for (int j = 0; j < n; j++) { var row = st.Row(Math.Min(st.Height - 1, (int)((y + (j + .5) / n) / s))); for (int i = 0; i < n; i++) { int p = row[Math.Min(st.Width - 1, (int)((x + (i + .5) / n) / s))]; R += p >> 16 & 255; G += p >> 8 & 255; B += p & 255; c++; } } o[y * w + x] = R / c << 16 | G / c << 8 | B / c; }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, o, w * 4); b.Freeze(); return b;
    }

    /// 框線和旁邊的小面板。兩個都不會被拍進去，也不會搶走焦點，滾輪才會送到底下的網頁。
    (Window Frame, Window Panel, TextBlock Say, TextBlock Info, Image View) LongPanel(Int32Rect r, double k, Action<MarkEnd> end)
    {
        Window Make(bool through) { var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false, ShowActivated = false, Title = "長截圖", FontFamily = FontFamily, Foreground = Paint.Ink, UseLayoutRounding = true }; w.SourceInitialized += (_, _) => { var h = new WindowInteropHelper(w).Handle; Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | (through ? Native.WS_EX_TRANSPARENT : 0)); Native.SetWindowDisplayAffinity(h, 0x11); }; return w; }
        double x = r.X / k, y = r.Y / k, w = r.Width / k, h = r.Height / k, W = SystemParameters.PrimaryScreenWidth, H = SystemParameters.PrimaryScreenHeight; var f = Make(true); (f.Left, f.Top, f.Width, f.Height) = (x - 4, y - 4, w + 8, h + 8); f.Content = new Border { BorderBrush = Paint.Cyan, BorderThickness = new(3), CornerRadius = new(3) };
        var s = new StackPanel { Width = 176 }; var say = new TextBlock { Text = "在框裡慢慢往下捲", FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MinHeight = 38 }; var info = Txt("", 12, Paint.Dim); var view = new Image { MaxHeight = 230, MaxWidth = 150, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center }; s.Children.Add(say); s.Children.Add(info); s.Children.Add(new Border { Background = Paint.Card, CornerRadius = new(10), Padding = new(6), Margin = new(0, 8, 0, 10), Height = 242, Child = view });
        var row = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 }; void Add(string t, string tip, MarkEnd a, bool main = false) { var b = Chip(t, () => end(a), main); b.Margin = new(2); b.Padding = new(4, 7, 4, 7); b.HorizontalContentAlignment = HorizontalAlignment.Center; b.ToolTip = tip; row.Children.Add(b); } Add("複製", "複製到剪貼簿", MarkEnd.Copy, true); Add("存檔", "存成 PNG，並放進暫存區", MarkEnd.File); Add("釘住", "釘在螢幕上", MarkEnd.Pin); Add("取消", "不要了（Esc）", MarkEnd.None); s.Children.Add(row);
        var p = Make(false); p.SizeToContent = SizeToContent.WidthAndHeight; p.Content = new Border { Background = Paint.Page, BorderBrush = Paint.Track, BorderThickness = new(1), CornerRadius = new(18), Padding = new(14, 12, 14, 12), Child = s };
        double pw = 206, ph = 420; p.Left = x + w + 14 + pw <= W ? x + w + 14 : x - 14 - pw >= 0 ? x - 14 - pw : W - pw - 24; p.Top = Math.Clamp(y, 8, Math.Max(8, H - ph - 50)); f.Show(); p.Show(); return (f, p, say, info, view); // 兩邊都放不下就疊在框裡，反正拍不到它
    }

    // ───────── 開發用 ─────────
    internal async Task<string> PokePin(string dir)
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info); popTimer.Stop(); pop = null; urgent.Clear(); pops.Clear(); double k = VisualTreeHelper.GetDpi(this).DpiScaleX; void Put(string f, BitmapSource b) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using var s = File.Create(Path.Combine(dir, f)); e.Save(s); }
        double side = cfg.OffsetX; cfg.OffsetX = -9999; away = false; Place(); // 靠到最左邊，使用者自己的動態島正開著時才不會蓋住。 這裡要真的拍螢幕，得搬回來
        // 真的拍螢幕：捲動島上的筆記清單，邊捲邊接，再和一次畫完的整份清單比
        var tmp = Path.Combine(Path.GetTempPath(), $"island-notes-{Environment.ProcessId}.txt"); notes = new(tmp); try
        {
            var born = DateTime.TryParse(Environment.GetEnvironmentVariable("DI_AT"), out var set) ? set : DateTime.Now; // 清單上會寫時間，內容不同結果就可能不同
            for (int i = 0; i < 28; i++) notes.Add($"第 {i + 1} 則　{(i * 7919 + 31) % 9973} 影像分割 {(char)('A' + i % 26)}{i * 137} 的重點" + (i % 3 == 0 ? "\n第二行 " + i * 31 : ""), born.AddMinutes(-i)); pop = null; var slow = System.Diagnostics.Stopwatch.StartNew(); Open(Tab.Note); keepUntil = DateTime.Now.AddMinutes(2); while (slow.ElapsedMilliseconds < 3000 && (Full.Opacity < 1 || Math.Abs(Island.ActualWidth - 500) > 1 || Moving)) await Task.Delay(10); Check("展開不會拖很久", slow.ElapsedMilliseconds < 900, $"{slow.ElapsedMilliseconds}ms {look} {pop?.Title} 全螢幕={games.Fullscreen} 真的警告={realPop}"); await Task.Delay(200); UpdateLayout();
            var sv = (ScrollViewer)LNote.Parent; var at = sv.PointToScreen(new(0, 0)); int gw = (int)((sv.ActualWidth - 14) * k), gh = (int)(sv.ActualHeight * k); using var cam = new ScreenGrab((int)Math.Ceiling(at.X), (int)Math.Ceiling(at.Y), gw, gh - 2); foreach (bool mouse in new[] { false, true }) { sv.ScrollToVerticalOffset(0); Light(); await cam.Settle(); var st = new Stitcher(gw, gh - 2); var px = new int[gw * (gh - 2)]; int lost = 0; var sw = System.Diagnostics.Stopwatch.StartNew(); double work = 0; int times = 0;
            var kd = Environment.GetEnvironmentVariable("DI_KEEP"); var kept = new List<(string, int[])>(); // 接錯時留下拍到的每一張，才查得出原因
            for (double v = 0; ; v += 45 + times % 4 * 15) { sv.ScrollToVerticalOffset(v); Light(); await Task.Delay(70); var t0 = sw.Elapsed; cam.Into(px); if (kd != null) kept.Add(($"{times:00}-{(int)v}-{gw}x{gh - 2}.raw", (int[])px.Clone())); if (st.Add(px, mouse ? (int)(130 * k) : -1) == Stitcher.Step.Lost) lost++; work += (sw.Elapsed - t0).TotalMilliseconds; times++; if (v > sv.ScrollableHeight) break; }
            if (kd != null) { Directory.CreateDirectory(kd); foreach (var (n, q) in kept) File.WriteAllBytes(Path.Combine(kd, n), System.Runtime.InteropServices.MemoryMarshal.AsBytes(q.AsSpan()).ToArray()); }
            int want = (int)Math.Round((sv.ScrollableHeight + sv.ActualHeight) * k) - 2; Put(mouse ? "long-mouse.png" : "long.png", Join(st)); Check("真的捲動真的接" + (mouse ? "，滑鼠停在清單上" : ""), lost == 0 && Math.Abs(st.Height - want) <= 4, $"{st.Width}×{st.Height}，應該 {want}，拍 {times} 次、接不上 {lost} 次，每次 {work / times:0.0}ms");
                // 假裝滑鼠停在清單中間：滑鼠底下那一則變亮，不動使用者真的滑鼠
                void Light() { if (!mouse) return; sv.UpdateLayout(); foreach (Button b in LNote.Children) { double top = b.TranslatePoint(new(0, 0), sv).Y; b.Background = (Brush)FindResource(top <= 130 && top + b.ActualHeight > 130 ? "CardHot" : "Card"); } }
            }
        }
        finally { File.Delete(tmp); cfg.OffsetX = side; Place(); }
        keepUntil = default; Settle();
        // 釘圖
        var pic = Small(Fake(400, 300), 400, 300); var p = Stick(pic, new(200, 260))!; await Task.Delay(200); Check("釘在原本的位置", stuck.Count == 1 && Math.Abs(p.Left - 200) < 1 && Math.Abs(p.ActualWidth - 400 / k) < 1.5, $"{p.Left},{p.Top} {p.ActualWidth}×{p.ActualHeight}"); Check("釘圖不搶焦點", !p.IsActive);
        double cx = p.Left + 100, cy = p.Top + 80; p.Scale(2, new(100, 80)); Check("以滑鼠為中心放大", Math.Abs(p.Left + 200 - cx) < 1 && Math.Abs(p.Top + 160 - cy) < 1 && p.Zoom == 2); p.Scale(99, new(0, 0)); Check("放大不會比螢幕大", p.Zoom == 6 && p.ActualWidth <= SystemParameters.WorkArea.Width && p.ActualHeight <= SystemParameters.WorkArea.Height && Math.Abs(p.ActualHeight - p.Height) < 1.5, $"{p.ActualWidth:0}×{p.ActualHeight:0}"); p.Scale(1, new(0, 0));
        var tall = Stick(Small(Fake(300, 9000), 300, 9000))!; await Task.Delay(150); bool all = tall.Seen < tall.Long; tall.Scroll(1e9); Check("很長的圖不會壓扁，捲得到底", all && tall.Zoom == 1 && Math.Abs(tall.ActualHeight - tall.Height) < 1.5 && Math.Abs(tall.Seen - tall.Long) < 1, $"{tall.Width:0}×{tall.Height:0}，全長 {tall.Long:0}"); while (stuck.Count < MaxStuck) Stick(pic); Check("最多十二張", Stick(pic) == null && stuck.Count == MaxStuck); CloseStuck(); Check("全部關掉", stuck.Count == 0); popTimer.Stop(); pop = null; pops.Clear(); Settle();
        // 面板：框在左、在右、整個螢幕
        int sw0 = Native.GetSystemMetrics(0), sh0 = Native.GetSystemMetrics(1); foreach (var (n, r) in new[] { ("左", new Int32Rect(40, 100, 500, 500)), ("右", new Int32Rect(sw0 - 540, 100, 500, 500)), ("滿", new Int32Rect(0, 0, sw0, sh0)) }) { MarkEnd? hit = null; var (f, q, _, _, v) = LongPanel(r, k, a => hit = a); v.Source = Small(Fake(500, 1600), 150, 230); await Task.Delay(120); bool inside = q.Left >= 0 && q.Left + q.ActualWidth <= SystemParameters.PrimaryScreenWidth + 1 && q.Top + q.ActualHeight <= SystemParameters.PrimaryScreenHeight; bool apart = n == "滿" || q.Left >= (r.X + r.Width) / k || q.Left + q.ActualWidth <= r.X / k; Check("長截圖面板：框" + n, inside && apart && !q.IsActive, $"{q.Left:0},{q.Top:0} {q.ActualWidth:0}×{q.ActualHeight:0}"); if (n == "左") { var b = new RenderTargetBitmap((int)(q.ActualWidth * 2), (int)(q.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32); b.Render((Visual)q.Content); Put("long-panel.png", b); } f.Close(); q.Close(); }
        return string.Join("\n", o);
    }
    static Stitcher Fake(int w, int h) { var s = new Stitcher(w, h); var p = new int[w * h]; for (int i = 0; i < p.Length; i++) p[i] = (i % w * 255 / w) << 16 | (i / w * 255 / h) << 8 | (i / w / 40 % 2 * 120); s.Add(p); return s; }
}
