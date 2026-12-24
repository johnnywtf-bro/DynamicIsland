using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 截圖標註、情境模式。
public partial class IslandWindow
{
    // ───────── 截圖標註 ─────────
    internal async void StartMark()
    {
        if (longEnd != null) { longEnd.TrySetResult(MarkEnd.Copy); return; } // 長截圖時再按一次快捷鍵＝拍完了
        if (snipping) return; snipping = true; BitmapSource? img = null; var end = MarkEnd.None; Point? at = null;
        try
        {
            keepUntil = default; if (typing) StopTyping(); popTimer.Stop(); pop = null; Show(Look.Hidden); await Task.Delay(320); // 等動態島消失，才不會被拍進去
            int w = Native.GetSystemMetrics(0), h = Native.GetSystemMetrics(1); if (await Task.Run(() => Native.Capture(0, 0, w, h)) is not { } px) return;
            var win = new MarkWindow(px, w, h, cfg); var done = new TaskCompletionSource(); win.Closed += (_, _) => done.TrySetResult(); win.Show(); await done.Task; (img, end) = (win.Result, win.End); double k = w / SystemParameters.PrimaryScreenWidth; if (win.Area is { } r) { at = new(r.X / k, r.Y / k); if (end == MarkEnd.Long) { at = null; (img, end) = await LongShot(r); } } cfg.Save(); // 記住上次用的工具和顏色
        }
        catch (Exception e) { Log.Write("截圖標註", e); }
        finally { snipping = false; if (look != Look.Banner) Settle(); NextPop(); }
        if (img == null) return; if (end == MarkEnd.File) SaveShot(img); else if (end == MarkEnd.Pin) Stick(img, at); else CopyShot(img);
    }
    async void CopyShot(BitmapSource img)
    {
        bool ok = false; for (int i = 0; i < 4 && !(ok = clips.CopyImage(img)); i++) await Task.Delay(120); // 別的程式可能正握著剪貼簿
        Push(ok ? new("\uE8C8", "截圖複製好了", "按 Ctrl+V 就能貼上", Paint.Cyan, 6, false, Tab.Clip, "也存檔", () => SaveShot(img), true) : new("\uE7BA", "沒有複製成功", "可以改成存檔", Paint.Orange, 9, false, Tab.Clip, "存檔", () => SaveShot(img), true));
    }
    void SaveShot(BitmapSource img, string? folder = null)
    {
        try
        {
            var dir = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) is { Length: > 0 } p ? p : Path.GetTempPath(), "動態島截圖"); Directory.CreateDirectory(dir); var name = Path.Combine(dir, $"截圖 {DateTime.Now:yyyy-MM-dd HH.mm.ss}"); var f = name + ".png"; for (int i = 2; File.Exists(f); i++) f = $"{name} {i}.png";
            var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(img)); using (var s = new FileStream(f, FileMode.CreateNew)) e.Save(s); AddToShelf([f]); Push(new("\uE73E", "截圖存好了", "也放進暫存區了", Paint.Green, 6, false, Tab.Shelf, "看檔案", () => ShowInFolder(f), true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("存截圖", e); Push(new("\uE7BA", "截圖存不進去", "硬碟可能滿了，或資料夾不能寫入。先複製起來試試", Paint.Orange, 9, false, Tab.Control, "複製", () => CopyShot(img), true)); }
    }

    // ───────── 情境模式 ─────────
    bool sceneBusy; int sceneHeld; Levels fakeLevels = new(50, false, false, 70);
    internal Scene? SceneNow => cfg.SceneOn is { } o ? cfg.Scenes.FirstOrDefault(s => s.Id == o.Id) : null;
    bool Quiet => SceneNow?.Quiet == true;

    /// 換成某個情境；null＝回到原本的樣子。從一個直接換到另一個時，記住的還是最一開始的樣子。
    internal async Task UseScene(Scene? s)
    {
        if (sceneBusy) return; sceneBusy = true; var old = SceneNow; bool wasQuiet = Quiet;
        try
        {
            var on = cfg.SceneOn; if (s == null && on == null) return;
            var (before, set) = await Task.Run(() => { var now = demo ? fakeLevels : Scenes.Read(); var was = Scenes.Leave(on, now); var to = s == null ? was : Scenes.Enter(s, was); if (demo) fakeLevels = to; else Scenes.Write(now, to); return (was, to); });
            cfg.SceneOn = s == null ? null : new() { Id = s.Id, Before = before, Set = set }; cfg.Save();
        }
        catch (Exception e) { Log.Write("切換情境", e); }
        finally { sceneBusy = false; }
        FillScenes(); if (tab == Tab.Control) { ReadControls(); Refit(); } if (tab == Tab.Mixer) ReadMixer(); RefreshCompact(); if (look is Look.Compact or Look.Mini) Show(look);
        int held = sceneHeld; if (!Quiet) sceneHeld = 0;
        if (s != null) Push(new(s.Icon, s.Name + "模式", Scenes.Tell(s) is { Length: > 0 } t ? t : "這個情境還沒有設定要改什麼", Paint.Purple, 4, false, Tab.Control, "關掉", () => _ = UseScene(null), true));
        else Push(new(old?.Icon ?? "\uE735", (old?.Name ?? "情境") + "模式關掉了", wasQuiet && held > 0 ? $"剛才先收著 {held} 則通知" : "回到原本的樣子", Paint.Purple, 5, false, wasQuiet && held > 0 ? Tab.Notice : Tab.Control, "", null, true));
    }

    internal void FillScenes()
    {
        LScene.Children.Clear(); var on = SceneNow;
        foreach (var s in cfg.Scenes)
        {
            bool me = s == on; var ink = me ? Paint.Over(Tint(Paint.Purple)) : Paint.Ink; var p = new StackPanel { Orientation = Orientation.Horizontal }; var i = Glyph(s.Icon, 13, ink); i.Margin = new(0, 0, 6, 0); p.Children.Add(i); p.Children.Add(new TextBlock { Text = Cut(s.Name, 10), FontSize = 12.5, Foreground = ink });
            var b = new Button { Style = (Style)FindResource("Btn"), Background = me ? Tint(Paint.Purple) : (Brush)FindResource("Card"), Padding = new(12, 6, 12, 6), Margin = new(0, 0, 6, 6), Content = p, ToolTip = me ? "再按一次就回到原本的樣子" : Scenes.Tell(s) }; System.Windows.Automation.AutomationProperties.SetName(b, s.Name); b.Click += (_, _) => _ = UseScene(s == SceneNow ? null : s); LScene.Children.Add(b);
        }
        var edit = Tiny("\uE70F", "編輯情境", () => { OpenSettings(); settings!.Go("情境"); }); edit.Margin = new(0, 1, 0, 6); LScene.Children.Add(edit);
    }

    // ───────── 開發用 ─────────
    static int[] FakeScreen(int w, int h)
    {
        var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { dc.DrawRectangle(Paint.Of("#F4F5F7"), null, new(0, 0, w, h)); dc.DrawRectangle(Paint.Of("#2B3A55"), null, new(0, 0, w, h * .12)); for (int i = 0; i < 14; i++) dc.DrawText(new FormattedText($"第 {i + 1} 行　帳號 student{i * 137}　密碼 Abc{i * 7919}　影像分割作業說明", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Microsoft JhengHei UI"), h / 42.0, Brushes.Black, 1), new(w * .22, h * .2 + i * h / 22.0)); }
        var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(v); var o = new int[w * h]; b.CopyPixels(o, w * 4, 0); return o;
    }
    async Task ShotsScene(Action<string> save, string dir)
    {
        await UseScene(cfg.Scenes[0]); Open(Tab.Control); await Task.Delay(700); save("scene-on"); keepUntil = default; Settle(); await Task.Delay(500); save("scene-pill"); await UseScene(null); await Task.Delay(600); save("scene-off");
        var (keepScenes, keepCuts) = (cfg.Scenes.ToList(), cfg.Shortcuts.ToList()); for (int i = 0; i < 7; i++) cfg.Scenes.Add(new() { Name = "名稱很長的情境" + i }); while (cfg.Shortcuts.Count < 12) cfg.Shortcuts.Add(keepCuts[0]); FillScenes(); FillShortcuts(); Open(Tab.Control); await Task.Delay(700); save("scene-many"); cfg.Scenes = keepScenes; cfg.Shortcuts = keepCuts; FillScenes(); FillShortcuts(); popTimer.Stop(); pop = null; Settle();
        double W = SystemParameters.PrimaryScreenWidth, H = SystemParameters.PrimaryScreenHeight; int w = Native.GetSystemMetrics(0), h = Native.GetSystemMetrics(1); var own = new Settings(); var m = new MarkWindow(FakeScreen(w, h), w, h, own); Point At(double x, double y) => new(W * x, H * y);
        void Put(string f, BitmapSource b) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using var s = File.Create(Path.Combine(dir, f)); e.Save(s); }
        void Drag(MarkTool t, string color, int size, params Point[] p) { m.Use(t); own.MarkColor = color; own.MarkSize = size; m.Down(p[0]); foreach (var q in p.Skip(1)) m.Move(q); m.Up(p[^1]); }
        m.Down(At(.18, .16)); m.Move(At(.8, .8)); m.Up(At(.8, .8)); Drag(MarkTool.Box, "#FF3B30", 1, At(.21, .19), At(.6, .29)); Drag(MarkTool.Arrow, "#FF3B30", 1, At(.74, .4), At(.61, .28)); Drag(MarkTool.Arrow, "#0A84FF", 0, At(.74, .5), At(.66, .5)); Drag(MarkTool.Mosaic, "#FF3B30", 1, At(.29, .33), At(.52, .43)); Drag(MarkTool.Marker, "#FFD60A", 1, At(.22, .485), At(.4, .487), At(.58, .485)); Drag(MarkTool.Oval, "#32D74B", 2, At(.24, .52), At(.36, .6));
        Drag(MarkTool.Pen, "#0A84FF", 1, [.. Enumerable.Range(0, 40).Select(i => At(.4 + i * .005, .66 + Math.Sin(i * .4) * .03))]); Drag(MarkTool.Number, "#FF3B30", 1, At(.2, .24)); Drag(MarkTool.Number, "#FFD60A", 1, At(.2, .38)); m.Use(MarkTool.Text); own.MarkColor = "#FF3B30"; m.Down(At(.63, .4)); m.Write("這裡寫錯了\n要改成 Otsu"); m.EndText(true); own.MarkColor = "#FFFFFF"; m.Down(At(.63, .6)); m.Write("白色的字"); m.EndText(true);
        Put("mark-window.png", m.Preview()); Put("mark-result.png", m.Render()); var full = new MarkWindow(FakeScreen(w, h), w, h, own); full.Down(At(.5, .5)); full.Up(At(.5, .5)); Put("mark-full.png", full.Preview());
    }
    internal async Task<string> PokeScene()
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info); pop = null; urgent.Clear(); pops.Clear(); popTimer.Stop();
        // 先準備好再展開：碰一下就離開要收乾淨，展開後要按得到
        keepUntil = default; Settle(); await Task.Delay(500); warmTest = true; tab = Tab.Control; Warm(); Check("碰到時先排好版、還看不到", warm == Tab.Control && look == Look.Compact && Full.Opacity < .01 && !Full.IsHitTestVisible); Cool(); Check("離開就收乾淨", warm == null && Full.Visibility == Visibility.Collapsed); Warm(); Open(null); await Task.Delay(500); Check("展開後看得到也按得到", look == Look.Full && Full.Opacity == 1 && Full.IsHitTestVisible && warm == null); Warm(); Check("展開時不會重複準備", warm == null);
        await ReadSound(); Check("背景讀音量", volume >= 0 && VBar.Value == volume && VText.Text == XText.Text, VText.Text); warmTest = false; keepUntil = default; Settle(); await Task.Delay(300); Check("收起來後不佔畫面", Full.Visibility == Visibility.Collapsed);
        tab = Tab.Shelf; var wu = WarmUp(); await wu; Check("暖機後回到原本的頁", tab == Tab.Shelf && Full.Visibility == Visibility.Collapsed && look == Look.Compact); wu = WarmUp(); await Task.Delay(120); Open(null); await wu; await Task.Delay(500); Check("暖機到一半展開，還是上次看的頁", tab == Tab.Shelf && look == Look.Full && Full.IsVisible && Full.Opacity == 1 && pages[Tab.Shelf].IsVisible, tab.ToString()); keepUntil = default; Settle(); await Task.Delay(300);
        // 收到一半又展開（滑鼠快速進出），內容不能不見
        var gone = new List<int>(); foreach (int gap in new[] { 0, 15, 40, 70, 95, 110, 130 }) { Open(Tab.Control); await Task.Delay(400); keepUntil = default; Settle(); await Task.Delay(gap); Open(Tab.Control); await Task.Delay(450); if (!Full.IsVisible || Full.Opacity < 1) gone.Add(gap); }
        Check("快速收起又展開不會變空的", gone.Count == 0, string.Join(",", gone)); keepUntil = default; Settle(); await Task.Delay(300);
        // 截圖標註：假螢幕是真螢幕的兩倍大，確認座標有換算
        double W = SystemParameters.PrimaryScreenWidth, H = SystemParameters.PrimaryScreenHeight; int w = (int)(W * 2), h = (int)(H * 2); var px = new int[w * h]; var rnd = new Random(5); for (int i = 0; i < px.Length; i++) px[i] = rnd.Next(1 << 24); var own = new Settings { MarkTool = MarkTool.Mosaic, MarkSize = 0 }; var m = new MarkWindow(px, w, h, own);
        int[] Out(out int ow, out int oh) { var b = m.Render(); (ow, oh) = (b.PixelWidth, b.PixelHeight); var a = new int[ow * oh]; b.CopyPixels(a, ow * 4, 0); for (int i = 0; i < a.Length; i++) a[i] &= 0xFFFFFF; return a; }
        m.Down(new(100, 100)); m.Move(new(400, 300)); m.Up(new(400, 300)); var r = m.Area!.Value; Check("框選換成真像素", r is { X: 200, Y: 200, Width: 600, Height: 400 }, r.ToString()); var plain = Out(out var ow, out var oh); Check("沒畫東西就是原圖", ow == 600 && oh == 400 && Enumerable.Range(0, oh).All(y => Enumerable.Range(0, ow).All(x => plain[y * ow + x] == px[(200 + y) * w + 200 + x])));
        m.Down(new(150, 150)); m.Move(new(250, 200)); m.Up(new(250, 200)); var hid = Out(out ow, out _); bool flat = true, same = true; for (int y = 0; y < 400; y++) for (int x = 0; x < 600; x++) { bool inside = x is >= 100 and < 300 && y is >= 100 and < 200; if (!inside) same &= hid[y * ow + x] == plain[y * ow + x]; else flat &= hid[y * ow + x] == hid[(100 + (y - 100) / 24 * 24) * ow + 100 + (x - 100) / 24 * 24]; } Check("馬賽克裡的細節真的不見", flat); Check("馬賽克外面沒有動到", same);
        m.Undo(); Check("復原", m.Count == 0 && Out(out _, out _).SequenceEqual(plain)); m.Redo(); Check("重做", m.Count == 1 && Out(out _, out _).SequenceEqual(hid)); m.Use(MarkTool.Arrow); m.Down(new(300, 200)); m.Up(new(301, 200)); Check("手滑點一下不算", m.Count == 1); m.Down(new(50, 50)); m.Move(new(300, 200)); m.Up(new(300, 200)); Check("從框外面開始不會畫", m.Count == 1);
        foreach (var t in MarkWindow.Tools.Select(x => x.Tool).Where(t => t != MarkTool.Text)) { m.Use(t); var was = Out(out _, out _); int n = m.Count; m.Down(new(280, 220)); m.Move(new(330, 260)); m.Move(new(900, 900)); m.Up(new(900, 900)); var got = Out(out var gw, out var gh); Check("畫得出來：" + t, m.Count == n + 1 && gw == 600 && gh == 400 && !got.SequenceEqual(was)); }
        m.Use(MarkTool.Text); int c0 = m.Count; m.Down(new(150, 250)); Check("打字框", m.Typing); m.Write("  "); m.EndText(true); Check("空白的字不留", m.Count == c0 && !m.Typing); m.Down(new(150, 250)); m.Write("測試"); m.Down(new(200, 250)); Check("點旁邊就打完", m.Count == c0 + 1 && !m.Typing); m.Close();
        var dir = Directory.CreateTempSubdirectory("island").FullName; try { cfg.Shelf.Clear(); var img = m.Render(); SaveShot(img, dir); SaveShot(img, dir); var fs = Directory.GetFiles(dir); Check("存檔不覆蓋、放進暫存區", fs.Length == 2 && cfg.Shelf.Count == 2); using var s = File.OpenRead(fs[0]); var back = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); Check("存出來的大小", back.PixelWidth == 600 && back.PixelHeight == 400); } finally { cfg.Shelf.Clear(); try { Directory.Delete(dir, true); } catch { } }
        popTimer.Stop(); pop = null; pops.Clear(); keepUntil = default; Settle();

        // 情境：用假的音量和亮度
        fakeLevels = new(50, false, false, 70); cfg.Scenes = Scenes.Defaults(); cfg.SceneOn = null; var (study, game, sleep) = (cfg.Scenes[0], cfg.Scenes[1], cfg.Scenes[2]); await UseScene(study); Check("上課：靜音、其他不動", fakeLevels == new Levels(50, true, false, 70) && SceneNow == study && look == Look.Banner, $"{fakeLevels}"); popTimer.Stop(); pop = null; Settle();
        Push(new("", "a", "b", Paint.Yellow, 3, false, Tab.Notice)); Push(new("", "a", "b", Paint.Yellow, 3, false, Tab.Music)); Check("通知先收著", pop == null && sceneHeld == 1); Push(new("", "提醒", "b", Paint.Yellow, 3, true, Tab.Today)); Check("重要的照樣會跳", pop?.Title == "提醒"); popTimer.Stop(); pop = null; Settle();
        await UseScene(sleep); Check("直接換到睡覺", fakeLevels == new Levels(15, false, false, 10), $"{fakeLevels}"); popTimer.Stop(); pop = null; Settle(); await UseScene(null); Check("關掉回到最一開始", fakeLevels == new Levels(50, false, false, 70) && cfg.SceneOn == null && pop!.Text.Contains("1 則"), pop?.Text ?? ""); popTimer.Stop(); pop = null; Settle();
        await UseScene(sleep); fakeLevels = fakeLevels with { Volume = 30 }; await UseScene(null); Check("中途自己調的不會被蓋掉", fakeLevels == new Levels(30, false, false, 70), $"{fakeLevels}"); fakeLevels = new(-1, false, null, -1); sleep.MicOff = true; await UseScene(sleep); Check("沒有喇叭、麥克風、可調螢幕也不會壞", fakeLevels == new Levels(-1, false, null, -1)); await UseScene(null);
        fakeLevels = new(40, true, false, 70); await UseScene(sleep); Check("原本靜音也照設定", fakeLevels == new Levels(15, false, true, 10)); var json = System.Text.Json.JsonSerializer.Serialize(cfg.SceneOn); var again = System.Text.Json.JsonSerializer.Deserialize<SceneOn>(json)!; Check("重開後還原得回去", Scenes.Leave(again, fakeLevels) == new Levels(40, true, false, 70)); await UseScene(null); popTimer.Stop(); pop = null; Settle();
        return string.Join("\n", o);
    }
}
