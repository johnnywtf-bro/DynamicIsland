using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 檔案暫存區、提醒、最吃資源的程式、藍牙。
public partial class IslandWindow
{
    static string Cut(string s, int n) => s.Length > n ? s[..n] + "…" : s;
    Button Chip(string text, Action go, bool on = false) { var b = new Button { Style = (Style)FindResource("Btn"), Background = on ? Paint.Ink : (Brush)FindResource("Card"), Padding = new(11, 5, 11, 5), Margin = new(0, 0, 6, 0), Content = new TextBlock { Text = text, FontSize = 12, Foreground = on ? Paint.Over(Paint.Ink) : Paint.Ink } }; b.Click += (_, _) => go(); return b; }
    Button Tiny(string icon, string tip, Action go) { var b = new Button { Style = (Style)FindResource("IconBtn"), Content = icon, FontSize = 11, Width = 28, Height = 28, Foreground = Paint.Dim, ToolTip = tip }; b.Click += (_, _) => go(); return b; }

    void BuildMorePages()
    {
        // 暫存區：檔案拖到膠囊上就自動打開
        Island.DragEnter += OnDrag; Island.DragOver += OnDrag; Island.Drop += OnDrop;
        FClear.Click += (_, _) => { cfg.Shelf.Clear(); ShelfChanged(); }; DragSource(FAll, () => cfg.Shelf.ToArray());

        RInput.PreviewMouseLeftButtonDown += (_, _) => StartTyping(RInput);
        RInput.TextChanged += (_, _) =>
        {
            RHint.Visibility = RInput.Text == "" ? Visibility.Visible : Visibility.Collapsed; if (RInput.Text == "") picked = timed = false;
            var w = WhenParser.Parse(RInput.Text, DateTime.Now); if (!picked) { timed = w.Found; (rAt, rRepeat) = (w.At, w.Repeat); } DrawComposer(); // 手動調過就不再猜
        };
        RInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; AddReminder(); } }; RAdd.Click += (_, _) => AddReminder();

        blue.Changed += () => Dispatcher.BeginInvoke(() => { FillBlue(); LowBattery(); Refresh(); if (tab == Tab.Control) Refit(); });
        blue.Connected += d => Dispatcher.BeginInvoke(() => { if (cfg.PopBluetooth) Push(new(d.Audio ? "\uE7F6" : "\uE702", d.Name, d.Battery >= 0 ? $"已連線 · 電量 {d.Battery}%" : "已連線", Paint.Cyan, cfg.PopSeconds, false, Tab.Control)); });
        blue.Disconnected += d => Dispatcher.BeginInvoke(() => { budsWarned.Remove(d.Name); if (cfg.PopBluetooth) Push(new("\uE702", d.Name, "已斷線", Paint.Dim, cfg.PopSeconds * .75, false, Tab.Control)); });
        FillBlue(); DrawSort();
    }

    // ───────── 檔案暫存區 ─────────
    bool dragOut; DateTime dragOver;
    void OnDrag(object s, DragEventArgs e)
    {
        bool ok = !dragOut && e.Data.GetDataPresent(DataFormats.FileDrop); e.Effects = ok ? DragDropEffects.Copy | DragDropEffects.Link : DragDropEffects.None;
        if (ok && (e.Effects & e.AllowedEffects) == 0) e.Effects = e.AllowedEffects & DragDropEffects.Move; else e.Effects &= e.AllowedEffects;
        e.Handled = true; if (!ok) return;
        dragOver = DateTime.Now.AddSeconds(1); if (look != Look.Full || tab != Tab.Shelf) Open(Tab.Shelf);
        FInfo.Text = "放開就會先存在這裡";
    }
    void OnDrop(object s, DragEventArgs e)
    {
        e.Handled = true; if (dragOut || e.Data.GetData(DataFormats.FileDrop) is not string[] files) { e.Effects = DragDropEffects.None; return; }
        // 回報「複製」：就算來源想搬移，也不能讓它以為檔案已經被搬走而刪掉原檔
        e.Effects = e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : DragDropEffects.None;
        AddToShelf(files); keepUntil = DateTime.Now.AddSeconds(2);
    }
    internal void AddToShelf(IEnumerable<string> files)
    {
        foreach (var f in files.Reverse()) { cfg.Shelf.RemoveAll(x => x.Equals(f, StringComparison.OrdinalIgnoreCase)); cfg.Shelf.Insert(0, f); }
        if (cfg.Shelf.Count > 60) cfg.Shelf.RemoveRange(60, cfg.Shelf.Count - 60); ShelfChanged();
    }
    void ShelfChanged() { SharePhone(); chosenFiles.RemoveAll(f => !cfg.Shelf.Contains(f)); cfg.Save(); FillShelf(); Refit(); }

    void DragSource(FrameworkElement e, Func<string[]> files, Action? click = null)
    {
        Point? from = null;
        e.MouseLeftButtonDown += (_, x) => { from = x.GetPosition(this); x.Handled = true; }; e.MouseLeftButtonUp += (_, _) => { if (from != null) { from = null; click?.Invoke(); } }; e.MouseLeave += (_, x) => { if (x.LeftButton != MouseButtonState.Pressed) from = null; };
        e.MouseMove += (_, x) =>
        {
            if (from is not { } p || x.LeftButton != MouseButtonState.Pressed || (x.GetPosition(this) - p).Length < 6) return; from = null;
            var list = files().Where(f => File.Exists(f) || Directory.Exists(f)).ToArray(); if (list.Length == 0) { FillShelf(); return; }
            dragOut = true; DragDropEffects done;
            try { done = DragDrop.DoDragDrop(e, new DataObject(DataFormats.FileDrop, list), DragDropEffects.Copy | DragDropEffects.Link); } // 不給「搬移」，原檔永遠留在原地
            catch (Exception ex) { Log.Write("拖出檔案", ex); done = DragDropEffects.None; }
            finally { dragOut = false; }
            if (done != DragDropEffects.None && cfg.ShelfAutoRemove) { cfg.Shelf.RemoveAll(list.Contains); ShelfChanged(); }
            keepUntil = DateTime.Now.AddSeconds(1); NextPop();
        };
    }

    void FillShelf()
    {
        LShelf.Children.Clear(); DrawTools(); bool any = cfg.Shelf.Count > 0; FInfo.Text = any ? $"{cfg.Shelf.Count} 個" + (chosenFiles.Count > 0 ? $"，選了 {chosenFiles.Count} 個" : "，按住拖走，點一下選取") : ""; FAll.Visibility = FClear.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        if (!any) { LShelf.Children.Add(new TextBlock { Text = "把檔案拖到動態島上，先放在這裡\n換到別的視窗後再拖出去", Width = 450, Foreground = Paint.Dim, TextAlignment = TextAlignment.Center, LineHeight = 22, Margin = new(0, 14, 0, 0) }); return; }
        foreach (var f in cfg.Shelf)
        {
            bool dir = Directory.Exists(f), there = dir || File.Exists(f); var s = new StackPanel { Width = 92 };
            FrameworkElement pic = there && !dir && Thumb(f) is { } img ? new Image { Source = img, Height = 44, Stretch = Stretch.Uniform } : new TextBlock { Text = !there ? "\uE7BA" : "\uE8B7", FontFamily = (FontFamily)FindResource("Ico"), FontSize = 32, Height = 44, Foreground = there ? Paint.Yellow : Paint.Red, HorizontalAlignment = HorizontalAlignment.Center };
            s.Children.Add(pic); var name = Path.GetFileName(f.TrimEnd('\\')); var n = Txt(name == "" ? f : name, 11.5); n.TextAlignment = TextAlignment.Center; n.Margin = new(0, 6, 0, 0); s.Children.Add(n);
            string info = !there ? "找不到了" : dir ? "資料夾" : ""; if (info == "") try { info = Size(new FileInfo(f).Length); } catch { }
            var z = Txt(info, 10.5, Paint.Dim); z.TextAlignment = TextAlignment.Center; s.Children.Add(z);
            var g = new Grid(); g.Children.Add(s); var x = Tiny("\uE711", "從清單拿掉（不會刪除檔案）", () => { cfg.Shelf.Remove(f); ShelfChanged(); }); x.Width = x.Height = 22; x.HorizontalAlignment = HorizontalAlignment.Right; x.VerticalAlignment = VerticalAlignment.Top; x.Margin = new(0, -6, -6, 0); g.Children.Add(x);
            int nth = chosenFiles.IndexOf(f); if (nth >= 0) g.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new(9), Background = Paint.Green, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new(-3, -5, 0, 0), Child = new TextBlock { Text = $"{nth + 1}", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Paint.Over(Paint.Green), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            var b = new Border { Child = g, Background = (Brush)FindResource("Card"), BorderThickness = new(1.5), BorderBrush = nth >= 0 ? Paint.Green : Brushes.Transparent, CornerRadius = Paint.R(12), Padding = new(5.5, 7.5, 5.5, 5.5), Margin = new(0, 0, 6, 6), Cursor = Cursors.Hand, ToolTip = f + "\n點一下選取，按兩下打開，按住拖出去" };
            b.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Run(f); }; DragSource(b, () => chosenFiles.Contains(f) ? [.. chosenFiles] : [f], () => { if (!chosenFiles.Remove(f)) chosenFiles.Add(f); toolStep = ""; FillShelf(); Refit(); }); LShelf.Children.Add(b);
        }
    }

    static BitmapSource? Thumb(string f)
    {
        if (Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp")
            try { using var st = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelHeight = 88; b.StreamSource = st; b.EndInit(); b.Freeze(); return b; } catch { }
        return ShortcutIcon(f);
    }

    // ───────── 提醒 ─────────
    DateTime rAt = DateTime.Now.AddHours(1); Repeat rRepeat; int rEarly; bool picked, timed;
    static readonly int[] Earlies = [0, 5, 10, 30, 60, 1440];
    static string EarlyName(int m) => m switch { 0 => "準時", >= 1440 => $"提早 {m / 1440} 天", >= 60 => $"提早 {m / 60} 小時", _ => $"提早 {m} 分" };
    static string RepeatName(Repeat r) => r switch { Repeat.Daily => "每天", Repeat.Weekdays => "平日", Repeat.Weekly => "每週", _ => "只一次" };

    /// 從打的字猜時間，猜錯也能用按鈕調。
    void DrawComposer()
    {
        RRow.Children.Clear(); if (RInput.Text == "" && !picked) rAt = WhenParser.Parse("", DateTime.Now).At;
        if (!timed) { RRow.Children.Add(Chip("＋ 加上提醒時間", () => { timed = picked = true; DrawComposer(); })); return; }
        void Step(string text, Action down, Action up)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal }; p.Children.Add(Tiny("\uE76B", "往前", () => { down(); Picked(); })); p.Children.Add(new TextBlock { Text = text, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, MinWidth = 40, TextAlignment = TextAlignment.Center }); p.Children.Add(Tiny("\uE76C", "往後", () => { up(); Picked(); }));
            RRow.Children.Add(new Border { Child = p, Margin = new(0, 0, 4, 0) });
        }
        void Picked() { picked = true; DrawComposer(); }
        void Clock15(int d) { var t = rAt.AddMinutes(d * 15); rAt = t.AddMinutes(-(t.Minute % 15)); }
        Step(rAt.Date == DateTime.Today ? "今天" : rAt.Date == DateTime.Today.AddDays(1) ? "明天" : rAt.ToString("M/d ddd"), () => { if (rAt.Date > DateTime.Today) rAt = rAt.AddDays(-1); }, () => rAt = rAt.AddDays(1));
        Step(rAt.ToString("HH:mm"), () => Clock15(rAt.Minute % 15 == 0 ? -1 : 0), () => Clock15(1));
        var a = Chip(RepeatName(rRepeat), () => { rRepeat = (Repeat)(((int)rRepeat + 1) % 4); Picked(); }, rRepeat != Repeat.None); a.ToolTip = "按一下換重複方式"; RRow.Children.Add(a);
        var b = Chip(EarlyName(rEarly), () => { rEarly = Earlies[(Array.IndexOf(Earlies, rEarly) + 1) % Earlies.Length]; Picked(); }, rEarly > 0); b.ToolTip = "按一下換提早多久，提早和準時都會提醒"; RRow.Children.Add(b);
        RRow.Children.Add(Tiny("\uE711", "不要提醒，只記成待辦", () => { timed = false; picked = true; DrawComposer(); }));
        if (rAt <= DateTime.Now) RRow.Children.Add(new TextBlock { Text = "這個時間已經過了，往後調一下", FontSize = 12, Foreground = Paint.Red, Margin = new(8, 4, 0, 2) });
    }

    void AddReminder()
    {
        if (RInput.Text.Trim() == "") { StartTyping(RInput); return; }
        if (!timed)
        {
            int at = cfg.Todos.FindIndex(t => t.Done); cfg.Todos.Insert(at >= 0 ? at : cfg.Todos.Count, new() { Text = RInput.Text.Trim() });
            cfg.Save(); RInput.Clear(); FillTodos(); Refit(); return;
        }
        if (rAt <= DateTime.Now) { DrawComposer(); return; }
        var text = WhenParser.Parse(RInput.Text, DateTime.Now).Text; bool soon = rEarly > 0 && DateTime.Now >= rAt.AddMinutes(-rEarly);
        cfg.Reminders.Add(new() { Text = text == "" ? "提醒" : text, At = rAt, Repeat = rRepeat, Early = rEarly, EarlyDone = soon }); cfg.Save();
        picked = timed = false; rEarly = 0; RInput.Clear(); FillTodos(); DrawComposer(); Refit();
    }
    Reminder? NextReminder() => cfg.Reminders.Where(r => !r.Done && r.At > DateTime.Now).MinBy(r => r.At);

    void Remind()
    {
        var now = DateTime.Now; bool any = false;
        foreach (var r in cfg.Reminders)
            if (r.Check(now) is { } say) { any = true; if (cfg.TimerSound) System.Media.SystemSounds.Exclamation.Play(); Push(new("\uE823", r.Text, say, Paint.Orange, 10, true, Tab.Today)); }
        if (cfg.Reminders.RemoveAll(r => r.Done && now - r.At > TimeSpan.FromDays(2)) > 0) any = true;
        if (any) { cfg.Save(); if (tab == Tab.Today) { FillTodos(); Refit(); } }
    }

    /// 有時間的在上面照時間排，沒時間的在下面，做完的沉到最底。
    void FillTodos()
    {
        LTodo.Children.Clear();
        if (cfg.Todos.Count + cfg.Reminders.Count == 0) { LTodo.Children.Add(new TextBlock { Text = "今天沒有事情，好好休息", Foreground = Paint.Dim, TextAlignment = TextAlignment.Center, Margin = new(0, 14, 0, 14) }); return; }
        void Again() { cfg.Save(); FillTodos(); Refit(); }
        void Line(string icon, Brush color, string tip, Action? check, string text, string info, bool done, UIElement? side, Action remove)
        {
            var p = new DockPanel { Margin = new(0, 0, 4, 0) }; var x = Tiny("\uE711", "刪除", remove); DockPanel.SetDock(x, Dock.Right); p.Children.Add(x); if (side != null) { DockPanel.SetDock(side, Dock.Right); p.Children.Add(side); }
            var row = new DockPanel(); row.Children.Add(new TextBlock { Text = icon, FontFamily = (FontFamily)FindResource("Ico"), FontSize = 16, Foreground = color, Margin = new(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = done ? Paint.Dim : Paint.Ink, TextDecorations = done ? TextDecorations.Strikethrough : null }); if (info != "") s.Children.Add(Txt(info, 11.5, Paint.Dim)); row.Children.Add(s);
            var b = new Button { Style = (Style)FindResource("Btn"), Content = row, Padding = new(8, 5, 8, 5), HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = tip == "" ? null : tip }; if (check != null) b.Click += (_, _) => check(); else b.Cursor = Cursors.Arrow; p.Children.Add(b); LTodo.Children.Add(p);
        }
        foreach (var r in cfg.Reminders.OrderBy(r => r.Done ? 0 : 1).ThenBy(r => r.At))
        {
            UIElement side; var left = r.At - DateTime.Now;
            if (r.Done) { var again = Chip("10 分鐘後再提醒", () => { r.At = DateTime.Now.AddMinutes(10); r.Early = 0; r.Done = false; Again(); }); again.VerticalAlignment = VerticalAlignment.Center; side = again; }
            else { var t = Txt(Reminder.Left(left), 12.5, left < TimeSpan.FromHours(24) ? Paint.Orange : Paint.Ink, true); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new(8, 0, 4, 0); side = t; }
            bool loop = r.Repeat != Repeat.None; Action done = () => { cfg.Reminders.Remove(r); cfg.Todos.Add(new() { Text = r.Text, Done = true }); Again(); };
            Line(loop ? "\uE8EE" : "\uE739", loop ? Paint.Cyan : Paint.Dim, loop ? "會一直重複，不要了就按右邊刪除" : "做完了", loop ? null : done, r.Text, Join(r.At.ToString("M/d ddd HH:mm"), r.Done ? "已提醒" : loop ? RepeatName(r.Repeat) : "", r.Early > 0 ? EarlyName(r.Early) : ""), false, side, () => { cfg.Reminders.Remove(r); Again(); });
        }
        foreach (var d in cfg.Todos.ToArray())
            Line(d.Done ? "\uE73D" : "\uE739", d.Done ? Paint.Green : Paint.Dim, "", () => { d.Done = !d.Done; cfg.Todos = [.. cfg.Todos.Where(t => !t.Done), .. cfg.Todos.Where(t => t.Done)]; Again(); }, d.Text, "", d.Done, null, () => { cfg.Todos.Remove(d); Again(); });
        if (cfg.Todos.Count(t => t.Done) > 2) LTodo.Children.Add(Chip("清掉做完的", () => { cfg.Todos.RemoveAll(t => t.Done); Again(); }));
    }

    int playTold;
    void Playing()
    {
        if (games.Current is not { } g || cfg.PlayLimit <= 0) { playTold = 0; return; }
        var t = DateTime.Now - g.Since; int n = (int)(t.TotalMinutes / cfg.PlayLimit); if (n > playTold) Push(new("\uE7FC", $"已經玩 {Span(t)} 了", "起來走走、喝口水再繼續", Paint.Orange, 7, true, Tab.Game)); playTold = n;
    }

    // ───────── 最吃資源的程式 ─────────
    ProcSort sort = ProcSort.Memory; List<ProcUse> uses = []; bool measuring; readonly Dictionary<string, BitmapSource?> icons = new();
    void DrawSort()
    {
        LSort.Children.Clear();
        foreach (var (k, n) in new[] { (ProcSort.Memory, "記憶體"), (ProcSort.Cpu, "CPU"), (ProcSort.Gpu, "GPU") }) LSort.Children.Add(Chip(n, () => { sort = k; DrawSort(); FillProcs(); }, sort == k));
    }
    async void StartProcs()
    {
        if (measuring || endAsk != null) return; measuring = true;
        try
        {
            if (uses.Count == 0) { FillProcs(); await Task.Run(procs.Sample); await Task.Delay(800); } // CPU 要有前後兩次才算得出來
            uses = await Task.Run(procs.Sample); if (tab == Tab.Procs && endAsk == null) FillProcs();
        }
        catch (Exception e) { Log.Write("程式排行", e); }
        finally { measuring = false; }
    }
    static UIElement Gap() { var b = new Border { Width = 32 }; DockPanel.SetDock(b, Dock.Right); return b; }
    void FillProcs()
    {
        LProcs.Children.Clear(); if (uses.Count == 0) { Empty(LProcs, "測量中…"); return; }
        GTotal.Text = sort switch { ProcSort.Cpu => $"總共 {sys.Cpu:0}%", ProcSort.Gpu => sys.Gpu >= 0 ? $"總共 {sys.Gpu:0}%" : "", _ => $"{sys.RamUsedGb:0.0} / {sys.RamTotalGb:0.0} GB" };
        var top = ProcessService.Order(uses, sort).Take(6).ToList(); if (top.Count == 0) { Empty(LProcs, "現在沒有程式在用顯示卡"); return; }
        double max = Math.Max(1e-6, top.Max(Of)); double Of(ProcUse u) => sort switch { ProcSort.Cpu => u.Cpu, ProcSort.Gpu => u.Gpu > 0 ? u.Gpu : u.Vram / 1e12, _ => u.Memory };
        foreach (var u in top)
        {
            if (endAsk?.Exe == u.Exe) { LProcs.Children.Add(EndRow(endAsk)); continue; }
            if (!icons.TryGetValue(u.Exe, out var ico)) icons[u.Exe] = ico = u.Path == "" ? null : ShortcutIcon(u.Path);
            var p = new DockPanel { Height = 40, ToolTip = u.Path == "" ? u.Exe : u.Path }; FrameworkElement i = ico != null ? new Image { Source = ico, Width = 22, Height = 22 } : new TextBlock { Text = "\uE950", FontFamily = (FontFamily)FindResource("Ico"), FontSize = 18, Width = 22, Foreground = Paint.Dim, VerticalAlignment = VerticalAlignment.Center }; i.Margin = new(4, 0, 12, 0); p.Children.Add(i);
            if (ProcessService.CanEnd(u)) { var x = Tiny("\uE711", "結束這個程式", () => AskEnd(u)); x.Margin = new(4, 0, 0, 0); DockPanel.SetDock(x, Dock.Right); p.Children.Add(x); } else p.Children.Add(Gap());
            string main = sort switch { ProcSort.Cpu => $"{u.Cpu:0.0}%", ProcSort.Gpu => $"{u.Gpu:0}%", _ => Size(u.Memory) }, side = sort switch { ProcSort.Cpu => Size(u.Memory), ProcSort.Gpu => u.Vram > 0 ? "顯存 " + Size(u.Vram) : "", _ => $"CPU {u.Cpu:0.0}%" };
            var num = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 100 }; var m = Txt(main, 13, null, true); m.TextAlignment = TextAlignment.Right; num.Children.Add(m); if (side != "") { var d = Txt(side, 11, Paint.Dim); d.TextAlignment = TextAlignment.Right; num.Children.Add(d); } DockPanel.SetDock(num, Dock.Right); p.Children.Add(num);
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Txt(u.Name + (u.Count > 1 ? $"（{u.Count} 個）" : ""), 13)); var bar = new Grid { Height = 4, Margin = new(0, 4, 0, 0) }; bar.Children.Add(new Border { Background = Paint.Track, CornerRadius = new(2) }); double part = Math.Clamp(Of(u) / max, 0, 1); var fill = new Grid(); fill.ColumnDefinitions.Add(new() { Width = new(part, GridUnitType.Star) }); fill.ColumnDefinitions.Add(new() { Width = new(1 - part, GridUnitType.Star) }); bar.Children.Add(fill);
            fill.Children.Add(new Border { Background = Tint(sort switch { ProcSort.Cpu => Paint.Cyan, ProcSort.Gpu => Paint.Green, _ => Paint.Purple }), CornerRadius = new(2) }); s.Children.Add(bar); p.Children.Add(s); LProcs.Children.Add(p);
        }
    }

    // ───────── 開發用 ─────────
    internal async Task<string> Poke()
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info);
        DragEventArgs Drag(RoutedEvent ev, DragDropEffects allow)
        {
            var a = (DragEventArgs)typeof(DragEventArgs).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)[0].Invoke([new DataObject(DataFormats.FileDrop, new[] { Environment.ProcessPath! }), DragDropKeyStates.LeftMouseButton, allow, Island, new Point(5, 5)]);
            a.RoutedEvent = ev; Island.RaiseEvent(a); return a;
        }
        cfg.Shelf.Clear(); cfg.HiddenTabs = []; ApplySettings(); keepUntil = default; Settle(); await Task.Delay(300);
        Drag(DragDrop.DragEnterEvent, DragDropEffects.All); Check("拖到膠囊上會打開暫存區", look == Look.Full && tab == Tab.Shelf);
        var d = Drag(DragDrop.DropEvent, DragDropEffects.All); Check("放下後進暫存區，回報複製", cfg.Shelf.Count == 1 && d.Effects == DragDropEffects.Copy, d.Effects.ToString());
        d = Drag(DragDrop.DropEvent, DragDropEffects.Move); Check("來源只准搬移時不搬走原檔", d.Effects == DragDropEffects.None && cfg.Shelf.Count == 1);

        cfg.Reminders.Clear(); cfg.Todos.Clear(); Open(Tab.Remind); RInput.Text = "買牛奶"; AddReminder(); Check("沒寫時間就是待辦", cfg.Todos.Count == 1 && cfg.Reminders.Count == 0); RInput.Text = "明天下午三點 交作業"; Check("打字自動填時間", rAt == DateTime.Today.AddDays(1).AddHours(15)); RAdd.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check("加入提醒", cfg.Reminders.Count == 1 && cfg.Reminders[0].Text == "交作業" && RInput.Text == ""); keepUntil = DateTime.Now.AddMinutes(1);
        cfg.Reminders.Clear(); pop = null; typing = true; cfg.Reminders.Add(new() { Text = "測試", At = DateTime.Now }); cfg.TimerSound = false; Remind(); Check("打字時提醒先排隊", look == Look.Full && urgent.Count == 1); typing = false; Settle(); NextPop(); Check("打完字就跳出來", look == Look.Banner && BTitle.Text == "測試");
        if (uses.Count == 0) Open(Tab.Procs); for (int i = 0; i < 8 && uses.Count == 0; i++) await Task.Delay(500); sort = ProcSort.Cpu; Check("程式排行由大到小", ProcessService.Order(uses, sort).Take(5).Select(u => u.Cpu).ToArray() is { Length: 5 } c && c.SequenceEqual(c.OrderDescending()));
        return string.Join("\n", o);
    }

    // ───────── 藍牙 ─────────
    readonly HashSet<string> budsWarned = new();
    void FillBlue()
    {
        LBlue.Children.Clear();
        foreach (var d in blue.Items)
        {
            var p = new DockPanel { Height = 30 }; p.Children.Add(new TextBlock { Text = d.Audio ? "\uE7F6" : "\uE702", FontFamily = (FontFamily)FindResource("Ico"), FontSize = 15, Width = 36, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Paint.Cyan });
            var t = Txt(d.Battery >= 0 ? $"{d.Battery}%" : "沒有回報電量", d.Battery >= 0 ? 13 : 11.5, d.Battery < 0 ? Paint.Dim : d.Battery <= 20 ? Paint.Red : Paint.Green, d.Battery >= 0); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new(8, 0, 6, 0); DockPanel.SetDock(t, Dock.Right); p.Children.Add(t);
            var n = Txt(d.Name); n.VerticalAlignment = VerticalAlignment.Center; n.Margin = new(8, 0, 0, 0); p.Children.Add(n); LBlue.Children.Add(p);
        }
    }
    void LowBattery()
    {
        foreach (var d in blue.Items.Where(d => d.Battery >= 0))
            if (d.Battery > 25) budsWarned.Remove(d.Name); else if (d.Battery <= 20 && budsWarned.Add(d.Name) && cfg.PopBluetooth) Push(new("\uE851", d.Name, $"電量只剩 {d.Battery}%", Paint.Red, 5, true, Tab.Control));
    }
}
