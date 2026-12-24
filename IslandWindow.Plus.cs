using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 各程式音量、網路紀錄、快速搜尋、錄影、專注模式、新手教學。
public partial class IslandWindow
{
    readonly NetLog net = new(); readonly SearchService search; readonly Recorder rec = new();
    internal NetLog NetHistory => net;

    TextBlock Glyph(string icon, double size, Brush? color = null) => new() { Text = icon, FontFamily = (FontFamily)FindResource("Ico"), FontSize = size, Foreground = color ?? Paint.Ink, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    static void Show(UIElement e, bool on) => e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    static bool ShowInFolder(string path) { try { Process.Start("explorer.exe", $"/select,\"{path}\"").Dispose(); return true; } catch (Exception e) { Log.Write("打開資料夾", e); return false; } }

    void BuildPlusPages()
    {
        XMute.Click += (_, _) => { Audio.Muted = !Audio.Muted; ReadMixer(); };
        XBar.Changed += (v, _) => { Audio.Volume = v; if (Audio.Muted && v > 0) Audio.Muted = false; XText.Text = $"{v:0}%"; };

        NCopy.Click += (_, _) => { bool ok = clips.CopyBack(new(NetReport(), null, DateTime.Now)); NCopy.Content = ok ? "已複製" : "再按一次"; };
        NClear.Click += (_, _) => { net.Clear(); FillNet(); Refit(); };
        net.Changed += (o, down) => Dispatcher.BeginInvoke(() =>
        {
            if (cfg.PopNetwork) Push(down ? new("\uE774", o.Cause == Health.Server ? $"{o.Host} 沒有回應" : "網路斷線了", NetLog.Why(o), Paint.Red, 5, false, Tab.Net) : new("\uE774", o.Cause == Health.Server ? $"{o.Host} 恢復了" : "網路恢復了", "中斷了 " + Long(o.Length), Paint.Green, cfg.PopSeconds, false, Tab.Net));
            if (tab == Tab.Net) { FillNet(); Refit(); }
        });

        SInput.PreviewMouseLeftButtonDown += (_, _) => StartTyping(SInput); SInput.TextChanged += (_, _) => { Show(SHint, SInput.Text == ""); Find(); };
        SInput.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Down or Key.Up) { e.Handled = true; if (hits.Count > 0) { chosen = (chosen + (e.Key == Key.Down ? 1 : hits.Count - 1)) % hits.Count; Mark(); } }
            else if (e.Key == Key.Enter && hits.Count > 0) { e.Handled = true; Go(hits[Math.Clamp(chosen, 0, hits.Count - 1)], Keyboard.Modifiers.HasFlag(ModifierKeys.Control)); }
        };
        KInput.PreviewMouseLeftButtonDown += (_, _) => StartTyping(KInput); KInput.TextChanged += (_, _) => { Show(KHint, KInput.Text == ""); FillClips(); Refit(); };
        clips.Copied += OnCopied;

        rec.Changed += () => Dispatcher.BeginInvoke(() => { if (tab == Tab.Record) { FillRecord(); Refit(); } if (look is Look.Compact or Look.Mini) Refresh(); });
        rec.Done += (file, say) => Dispatcher.BeginInvoke(() =>
        {
            if (hwnd != 0) Native.SetWindowDisplayAffinity(hwnd, 0); lastRecord = file ?? lastRecord; if (tab == Tab.Record) { FillRecord(); Refit(); }
            if (file == null) Push(new("\uE7BA", "沒有錄成功", say, Paint.Red, 8, true, Tab.Record));
            else Push(new("\uE73E", "錄好了", say != "" ? say : $"{Size(new FileInfo(file).Length)}，存在「{Path.GetFileName(Path.GetDirectoryName(file))}」", Paint.Green, 8, true, Tab.Record, "看檔案", () => ShowInFolder(file)));
        });

        BAct.Click += (_, _) => { var go = pop?.Do; popTimer.Stop(); pop = null; Settle(); go?.Invoke(); NextPop(); };
        TFocus.Click += (_, _) => { cfg.FocusMode = !cfg.FocusMode; cfg.Save(); RefreshTimer(); };
    }

    // ───────── 音量 ─────────
    sealed record MixRow(SlideBar Bar, TextBlock Num, Button Mute, TextBlock Name) { public bool Muted; }
    readonly Dictionary<string, MixRow> mix = new(); readonly Dictionary<string, double> wantMix = new(); bool mixBusy, mixSending;
    List<AppSound> fakeSounds = [];

    async void ReadMixer()
    {
        double v = Audio.Volume; bool mute = Audio.Muted; XBar.Value = Math.Max(0, v); XBar.IsEnabled = XMute.IsEnabled = v >= 0; if (!XBar.IsMouseCaptured) XText.Text = v < 0 ? "—" : mute ? "靜音" : $"{v:0}%";
        XMute.Content = mute || v == 0 ? "\uE74F" : "\uE767"; XMute.Foreground = mute ? Paint.Red : Paint.Ink; XMute.ToolTip = mute ? "取消靜音" : "全部靜音";
        if (mixBusy || Mouse.Captured is SlideBar) return; mixBusy = true;
        try
        {
            var all = demo ? fakeSounds : await Task.Run(Audio.Apps); if (tab != Tab.Mixer || Mouse.Captured is SlideBar || mixSending) return;
            if (!all.Select(a => a.Key).SequenceEqual(mix.Keys) || LMix.Children.Count == 0) DrawMixer(all);
            foreach (var a in all)
            {
                var r = mix[a.Key]; r.Bar.Value = a.Volume; r.Num.Text = a.Muted ? "靜音" : $"{a.Volume:0}%"; r.Muted = a.Muted; r.Name.Foreground = a.Playing ? Paint.Ink : Paint.Dim;
                r.Mute.Content = a.Muted || a.Volume == 0 ? "\uE74F" : "\uE767"; r.Mute.Foreground = a.Muted ? Paint.Red : Paint.Dim; r.Mute.ToolTip = a.Muted ? "取消靜音" : "靜音";
            }
        }
        finally { mixBusy = false; }
    }

    void DrawMixer(List<AppSound> all)
    {
        LMix.Children.Clear(); mix.Clear(); if (all.Count == 0) Empty(LMix, "現在沒有程式在用聲音\n開始播放後會自動出現");
        foreach (var a in all)
        {
            var p = new DockPanel { Height = 36, Margin = new(0, 0, 6, 0) }; FrameworkElement i = a.Path != "" && ShortcutIcon(a.Path) is { } img ? new Image { Source = img, Width = 20, Height = 20 } : Glyph(a.Key == "system" ? "\uE7F4" : "\uE8D6", 16, Paint.Dim); i.Width = 22; i.Margin = new(8, 0, 10, 0); p.Children.Add(i);
            var n = Txt(a.Name); n.Width = 128; n.VerticalAlignment = VerticalAlignment.Center; n.ToolTip = a.Name; p.Children.Add(n);
            var num = Txt("", 12.5, Paint.Dim); num.Width = 40; num.TextAlignment = TextAlignment.Right; num.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(num, Dock.Right); p.Children.Add(num);
            var m = Tiny("\uE767", "靜音", () => { }); m.FontSize = 13; DockPanel.SetDock(m, Dock.Right); p.Children.Add(m); var bar = new SlideBar { Color = Tint(Paint.Green), Margin = new(6, 0, 6, 0) }; p.Children.Add(bar);
            var row = mix[a.Key] = new(bar, num, m, n); m.Click += async (_, _) => { bool to = !row.Muted; await Task.Run(() => Audio.SetApp(a.Key, null, to)); ReadMixer(); };
            bar.Changed += (v, _) => { num.Text = $"{v:0}%"; wantMix[a.Key] = v; PushMix(); }; LMix.Children.Add(p);
        }
        Refit();
    }
    /// 拖拉時只送最後一個值。
    async void PushMix()
    {
        if (mixSending) return; mixSending = true;
        while (wantMix.Count > 0) { var (k, v) = wantMix.First(); wantMix.Remove(k); await Task.Run(() => Audio.SetApp(k, v, v > 0 ? false : null)); }
        mixSending = false;
    }

    // ───────── 網路 ─────────
    static string Long(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} 小時 {t.Minutes} 分" : t.TotalMinutes >= 1 ? $"{t.Minutes} 分 {t.Seconds} 秒" : $"{Math.Max(1, t.Seconds)} 秒";
    void RefreshNet()
    {
        var now = net.Now; bool lost = now != null && now.Cause != Health.Server;
        HTitle.Text = lost ? "斷線中 " + Long(DateTime.Now - now!.Start) : now != null ? $"{now.Host} 沒有回應" : sys.HasPing ? "網路正常" : "測量中…"; HTitle.Foreground = lost ? Paint.Red : now != null ? Paint.Orange : Paint.Ink;
        HInfo.Text = now != null ? NetLog.Why(now) : Join(sys.PingMs >= 0 ? $"對外 {sys.PingMs} ms" : "", sys.RouterMs >= 0 ? $"路由器 {sys.RouterMs} ms" : "", $"掉包 {sys.LossPercent:0}%");
    }
    void FillNet()
    {
        RefreshNet(); var all = net.All(); var real = all.Where(o => o.Cause != Health.Server).ToList(); var week = real.Where(o => o.Start.Date > DateTime.Today.AddDays(-7)).ToList();
        HSum.Text = $"今天斷線 {real.Count(o => o.Start.Date == DateTime.Today)} 次" + (week.Count > 0 ? $"，這七天 {week.Count} 次、共 {Long(TimeSpan.FromSeconds(week.Sum(o => o.Length.TotalSeconds)))}" : "，這七天都沒斷過"); HBars.Set(net.Days(), Tint(Paint.Red));
        LNet.Children.Clear(); Show(NTools, all.Count > 0); if (all.Count == 0) { LNet.Children.Add(new TextBlock { Text = "斷線時會自動記下時間、多久、是哪一段出問題", Foreground = Paint.Dim, FontSize = 12, TextAlignment = TextAlignment.Center, Margin = new(0, 10, 0, 6) }); return; }
        foreach (var o in all.Take(40))
        {
            var p = new DockPanel(); var t = Txt(o == net.Now ? "還沒恢復" : Long(o.Length), 13, o.Cause == Health.Server ? Paint.Orange : Paint.Red, true); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new(10, 0, 0, 0); DockPanel.SetDock(t, Dock.Right); p.Children.Add(t);
            var s = new StackPanel(); s.Children.Add(Txt(o.Start.ToString("M/d ddd HH:mm:ss"))); s.Children.Add(Txt(NetLog.Why(o), 12, Paint.Dim)); p.Children.Add(s); LNet.Children.Add(Card(p));
        }
        NCopy.Content = "複製紀錄";
    }
    /// 可以直接貼給網路公司客服看。
    string NetReport() => "網路斷線紀錄\r\n" + string.Join("\r\n", net.All().Select(o => $"{o.Start:yyyy-MM-dd HH:mm:ss}　{(o == net.Now ? "還沒恢復" : Long(o.Length))}　{NetLog.Why(o)}"));

    // ───────── 快速搜尋 ─────────
    List<Hit> hits = []; int chosen, seek; readonly List<Button> hitRows = new(); readonly Dictionary<string, BitmapSource?> hitIcons = new();
    void OpenSearch() { if (look == Look.Full && tab == Tab.Search && typing) { StopTyping(); keepUntil = default; Settle(); return; } Open(Tab.Search); SInput.SelectAll(); StartTyping(SInput); }

    async void Find()
    {
        int me = ++seek; var q = SInput.Text.Trim(); chosen = 0;
        if (q == "") { hits = search.Favorites(); DrawHits(); return; }
        List<Hit> tail = [new(HitKind.Web, $"用瀏覽器搜尋「{Cut(q, 30)}」", "", q, 0), new(HitKind.Ask, $"問 AI「{Cut(q, 30)}」", "", q, 0)];
        var quick = search.Quick(q); var old = hits.Where(h => h.Kind is HitKind.File or HitKind.Folder && SearchService.Score(q, h.Title) > 0).ToList(); hits = [.. quick, .. old, .. tail]; DrawHits(); // 新結果來之前先留著還符合的，畫面才不會閃
        try
        {
            await Task.Delay(140); if (me != seek) return; await search.Warm(); if (me != seek) return; quick = search.Quick(q);
            var files = await Task.Run(() => search.Files(q)); if (me != seek) return; int at = chosen; hits = [.. quick, .. files, .. tail]; DrawHits(); chosen = Math.Min(at, hits.Count - 1); Mark();
        }
        catch (Exception e) { Log.Write("搜尋", e); }
    }

    void DrawHits()
    {
        LFind.Children.Clear(); hitRows.Clear();
        if (hits.Count == 0) LFind.Children.Add(new TextBlock { Text = "可以找程式和檔案，也能直接算\n200*15%　　10公里換英里　　30坪", Foreground = Paint.Dim, TextAlignment = TextAlignment.Center, LineHeight = 22, Margin = new(0, 12, 0, 10) });
        foreach (var h in hits)
        {
            var box = new Grid { Width = 26, Height = 26, Margin = new(0, 0, 10, 0) }; var key = $"{h.Kind}|{(h.Kind == HitKind.File ? Path.GetExtension(h.Target) is ".exe" or ".ico" or ".url" ? h.Target : Path.GetExtension(h.Target) : h.Target)}";
            var (g, c) = h.Kind switch { HitKind.Answer => ("\uE8EF", Paint.Green), HitKind.App => ("\uE71D", Paint.Cyan), HitKind.Folder => ("\uE8B7", Paint.Yellow), HitKind.File => ("\uE7C3", Paint.Dim), HitKind.Web => ("\uE774", Paint.Cyan), _ => ("\uE8BD", Paint.Purple) };
            void Pic(BitmapSource? b) { box.Children.Clear(); box.Children.Add(b != null ? new Image { Source = b } : Glyph(g, 17, c)); }
            if (hitIcons.TryGetValue(key, out var ready)) Pic(ready);
            else { Pic(null); if (h.Kind is HitKind.App or HitKind.File or HitKind.Folder) Task.Run(() => SearchService.Icon(h)).ContinueWith(t => Dispatcher.BeginInvoke(() => { if (hitIcons.Count > 300) hitIcons.Clear(); hitIcons[key] = t.Result; Pic(t.Result); })); }
            var p = new DockPanel(); p.Children.Add(box); var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Txt(h.Title, h.Kind == HitKind.Answer ? 16 : 13, null, h.Kind == HitKind.Answer)); if (h.Info != "" && h.Kind != HitKind.App) s.Children.Add(Txt(h.Info, 11, Paint.Dim)); p.Children.Add(s);
            var b = new Button { Style = (Style)FindResource("Btn"), Content = p, Height = h.Kind == HitKind.Answer ? 50 : 40, Padding = new(10, 0, 10, 0), Margin = new(0, 0, 6, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = h.Kind is HitKind.File or HitKind.Folder ? h.Target + "\nCtrl+Enter 打開所在的資料夾" : null };
            b.Click += (_, _) => Go(h, Keyboard.Modifiers.HasFlag(ModifierKeys.Control)); hitRows.Add(b); LFind.Children.Add(b);
        }
        Mark(); Refit();
    }
    void Mark() { for (int i = 0; i < hitRows.Count; i++) hitRows[i].Background = i == chosen ? (Brush)FindResource("Card") : Brushes.Transparent; if (chosen >= 0 && chosen < hitRows.Count) hitRows[chosen].BringIntoView(); }

    void Go(Hit h, bool folder)
    {
        void Leave() { typing = false; SetEx(Native.WS_EX_NOACTIVATE, true); SInput.Clear(); keepUntil = default; Settle(); NextPop(); } // 不把焦點還給原本的視窗，讓剛打開的程式留在最前面
        switch (h.Kind)
        {
            case HitKind.Answer: if (clips.CopyBack(new(h.Target, null, DateTime.Now)) && hits.IndexOf(h) is >= 0 and var i) { var s = (StackPanel)((DockPanel)hitRows[i].Content).Children[1]; ((TextBlock)s.Children[^1]).Text = "已複製"; } break;
            case HitKind.App:
                try { Process.Start("explorer.exe", $"\"shell:AppsFolder\\{h.Target}\"").Dispose(); cfg.SearchUses[h.Target] = cfg.SearchUses.GetValueOrDefault(h.Target) + 1; cfg.Save(); Leave(); } catch (Exception e) { Log.Write("開程式", e); } break;
            case HitKind.File or HitKind.Folder: if (folder ? ShowInFolder(h.Target) : Run(h.Target)) Leave(); break;
            case HitKind.Web: if (Run(cfg.SearchEngine + Uri.EscapeDataString(h.Target))) Leave(); break;
            case HitKind.Ask: var q = h.Target; SInput.Clear(); Open(Tab.Ai); Ask(q, q, null); break;
        }
    }

    // ───────── 剪貼簿的按鈕 ─────────
    /// 依內容給按鈕；沒有特別能做的就回傳 null。
    (string Name, Action Go)? ClipAction(string text) => ClipKind.Of(text) switch
    {
        ClipSort.Url => ("打開", () => Run(ClipKind.Link(text)!)),
        ClipSort.Path => ("看位置", () => ShowInFolder(text.Trim().Trim('"'))),
        ClipSort.Foreign => ("翻譯", () => { Open(Tab.Ai); keepUntil = DateTime.Now.AddSeconds(20); Ask(Cut(OneLine(text), 200), text, AiService.Translator(text)); }),
        ClipSort.Color when ClipKind.ColorOf(text) is { } c => (text.Trim().StartsWith('#') ? "複製 RGB" : "複製色碼", () => clips.CopyBack(new(text.Trim().StartsWith('#') ? ClipKind.Rgb(c) : ClipKind.Hex(c), null, DateTime.Now))),
        _ => null
    };
    void OnCopied(string text)
    {
        if (!cfg.PopClip || look != Look.Compact || pop != null || ClipAction(text) is not { } act) return;
        var (title, color) = ClipKind.Of(text) switch { ClipSort.Url => ("複製了網址", Paint.Cyan), ClipSort.Color => ("複製了顏色", new SolidColorBrush(ClipKind.ColorOf(text)!.Value)), ClipSort.Path => ("複製了檔案位置", Paint.Yellow), _ => ("複製了外文", Paint.Purple) };
        Push(new("\uE8C8", title, Cut(OneLine(text), 80), color, 4, false, Tab.Clip, act.Name, act.Go));
    }

    // ───────── 專注模式 ─────────
    const string Pomodoro = "番茄鐘"; int held, drift; DateTime nagAt; readonly HashSet<string> excused = new();
    bool Focusing => cfg.FocusMode && timer.Active && !timer.Paused && timer.Label == Pomodoro;
    void StartTimer(string name, double minutes) { held = drift = 0; nagAt = default; excused.Clear(); timer.Start(name, TimeSpan.FromMinutes(minutes)); RefreshTimer(); Refit(); }
    void TimerDone()
    {
        if (cfg.TimerSound) System.Media.SystemSounds.Exclamation.Play();
        if (timer.Label != Pomodoro) { Push(new("\uE916", "時間到！", timer.Label + " 結束了", Paint.Green, 8, true, Tab.Timer)); return; }
        Push(new("\uE916", "專注完成！", held > 0 ? $"剛才先收著 {held} 則通知" : "辛苦了，起來動一動", Paint.Green, 12, true, held > 0 ? Tab.Notice : Tab.Timer, $"休息 {cfg.BreakMinutes:0} 分", () => StartTimer("休息", cfg.BreakMinutes)));
    }
    /// 連續六秒都在看會分心的東西才提醒，三分鐘內不重複。
    void Nag()
    {
        if (!Focusing || demo) { drift = 0; return; }
        var fg = Native.GetForegroundWindow(); Native.GetWindowThreadProcessId(fg, out var pid); if (pid == Environment.ProcessId) return;
        var g = games.Current; string? what = FocusGuard.Find(cfg, Path.GetFileNameWithoutExtension(Native.ProcessPath(pid)), Native.Title(fg), g != null && (pid == g.Pid || games.FullscreenIsGame) ? g.Name : null);
        if (what == null || excused.Contains(what)) { drift = 0; return; }
        if (++drift < 6 || DateTime.Now < nagAt) return; nagAt = DateTime.Now.AddMinutes(3); NagAbout(what);
    }
    void NagAbout(string what) => Push(new("\uE916", "還在專注喔", $"{what} 等一下再看，剩 {Math.Ceiling(timer.Remaining.TotalMinutes):0} 分鐘", Paint.Orange, 9, true, Tab.Timer, "正事要用", () => excused.Add(what)));

    // ───────── 錄影 ─────────
    string? lastRecord;
    internal async void ToggleRecord()
    {
        if (rec.Running) { rec.Stop(); return; } if (rec.Saving || snipping) return;
        int w = Native.GetSystemMetrics(0), h = Native.GetSystemMetrics(1); var area = new Int32Rect(0, 0, w, h);
        if (cfg.RecordRegion)
        {
            var (_, r) = await PickArea("拖曳框選要錄的範圍，按 Esc 取消"); if (r is not { } x) return;
            int rw = Math.Min(w, Math.Max(x.Width, 160)), rh = Math.Min(h, Math.Max(x.Height, 120)); area = new(Math.Min(x.X, w - rw), Math.Min(x.Y, h - rh), rw, rh); // 太小的影片很多顯示卡編不出來
        }
        else TuckAway();
        if (cfg.RecordHideIsland) Native.SetWindowDisplayAffinity(hwnd, 0x11);
        if (rec.Start(new(area, cfg.RecordGif, (int)cfg.RecordFps, cfg.RecordSound, cfg.RecordMic, cfg.RecordFolder == "" ? Recorder.DefaultFolder : cfg.RecordFolder)) is { } no) { Native.SetWindowDisplayAffinity(hwnd, 0); Push(new("\uE7BA", "不能開始錄影", no, Paint.Red, 7, true, Tab.Record)); }
    }

    void FillRecord()
    {
        PRecord.Children.Clear(); bool on = rec.Running || rec.Saving; var big = new DockPanel();
        var go = new Button { Style = (Style)FindResource("Btn"), Background = on ? Paint.Red : (Brush)FindResource("CardHot"), Padding = new(18, 10, 18, 10), IsEnabled = !rec.Saving, Content = new TextBlock { Text = rec.Saving ? "存檔中…" : on ? "停止" : "開始錄影", FontWeight = FontWeights.SemiBold, FontSize = 14 } }; go.Click += (_, _) => ToggleRecord(); DockPanel.SetDock(go, Dock.Right); big.Children.Add(go);
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; recTitle = Txt("", 15, on ? Paint.Red : null, true); recInfo = Txt("", 12, Paint.Dim); recInfo.Margin = new(0, 2, 0, 0); t.Children.Add(recTitle); t.Children.Add(recInfo); big.Children.Add(t);
        PRecord.Children.Add(new Border { Background = (Brush)FindResource("Card"), CornerRadius = new(14), Padding = new(14, 10, 10, 10), Child = big }); RefreshRecord();
        if (!on)
        {
            void Row(string name, params Button[] chips) { var p = new DockPanel { Margin = new(4, 8, 0, 0) }; var n = Txt(name, 12.5, Paint.Dim); n.Width = 58; n.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(n); var w = new WrapPanel(); foreach (var c in chips) w.Children.Add(c); p.Children.Add(w); PRecord.Children.Add(p); }
            Button Pick(string s, bool sel, Action set) => Chip(s, () => { set(); cfg.Save(); FillRecord(); Refit(); }, sel);
            Row("範圍", Pick("整個螢幕", !cfg.RecordRegion, () => cfg.RecordRegion = false), Pick("框選一塊", cfg.RecordRegion, () => cfg.RecordRegion = true));
            Row("格式", Pick("影片 MP4", !cfg.RecordGif, () => cfg.RecordGif = false), Pick($"GIF 動圖（最長 {Recorder.GifSeconds} 秒、沒聲音）", cfg.RecordGif, () => cfg.RecordGif = true));
            if (!cfg.RecordGif)
            {
                Row("聲音", Pick("電腦的聲音", cfg.RecordSound, () => cfg.RecordSound = !cfg.RecordSound), Pick("麥克風", cfg.RecordMic, () => cfg.RecordMic = !cfg.RecordMic));
                Row("順暢度", Pick("一般 30 格", cfg.RecordFps < 60, () => cfg.RecordFps = 30), Pick("順暢 60 格", cfg.RecordFps >= 60, () => cfg.RecordFps = 60));
            }
        }
        if (lastRecord is { } f && File.Exists(f))
        {
            var p = new DockPanel(); var w = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(w, Dock.Right); w.Children.Add(Chip("播放", () => Run(f))); w.Children.Add(Chip("看檔案", () => ShowInFolder(f))); var sh = Chip("放進暫存區", () => { AddToShelf([f]); Select(Tab.Shelf); }); sh.Margin = new(0); w.Children.Add(sh); p.Children.Add(w);
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Txt(Path.GetFileName(f), 12.5)); s.Children.Add(Txt(Size(new FileInfo(f).Length), 11.5, Paint.Dim)); p.Children.Add(s); var c = Card(p, 10); c.Margin = new(0, 10, 0, 0); PRecord.Children.Add(c);
        }
    }
    TextBlock? recTitle, recInfo;
    void RefreshRecord()
    {
        if (recTitle == null || recInfo == null) return; string key = HotkeyOf.GetValueOrDefault(4, "");
        recTitle.Text = rec.Saving ? "正在存檔" : rec.Preparing ? "準備中…" : rec.Running ? "錄影中 " + Clock(rec.Elapsed) : "螢幕錄影"; recInfo.Text = rec.Running ? key == "" ? "點一下膠囊就能停止" : $"按 {key} 也能停止" : key == "" ? "只錄主螢幕" : $"按 {key} 開始和停止";
    }

    // ───────── 新手教學 ─────────
    int guide = -1; bool guideLeft; const int GuideSteps = 5;
    internal void StartGuide() { guide = 0; guideLeft = false; enabled = true; DrawGuide(); Open(null); }
    void EndGuide() { if (guide < 0) return; guide = -1; Show(PGuide, false); cfg.Welcomed = true; cfg.Save(); if (look == Look.Full) Show(Look.Full); keepUntil = DateTime.Now.AddSeconds(2); }
    void GuideTo(int n) { if (n >= GuideSteps) { EndGuide(); return; } guide = n; guideLeft = false; DrawGuide(); if (look == Look.Full) Show(Look.Full); }

    void DrawGuide()
    {
        Show(PGuide, true); LGuide.Children.Clear(); string keep(int id) => HotkeyOf.GetValueOrDefault(id, "") is { Length: > 0 } k ? k : "（沒設定）";
        var (icon, color, title, text) = guide switch
        {
            0 => ("\uE76E", Paint.Yellow, "嗨，我是動態島", "我會待在螢幕最上面，平常只有一小條，\n顯示時間、電腦狀態、正在播的歌。花 30 秒認識我一下。"),
            1 => ("\uE962", Paint.Cyan, "試試看：把滑鼠移開，再移上來", "移開我就縮回去，移上來就展開。\n做一次就會自動到下一步。"),
            2 => ("\uE8A9", Paint.Green, "上面的圖示可以換頁", ""),
            3 => ("\uE765", Paint.Purple, "這幾組快捷鍵最好用", ""),
            _ => ("\uE73E", Paint.Pink, "最後，選你想要的", "之後都可以在右上角的齒輪裡改。")
        };
        var badge = new Border { Width = 46, Height = 46, CornerRadius = new(23), Background = color, HorizontalAlignment = HorizontalAlignment.Center, Child = Glyph(icon, 21, Paint.Of("#0A0A0C")) }; LGuide.Children.Add(badge);
        LGuide.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Margin = new(0, 12, 0, 4) });
        if (text != "") LGuide.Children.Add(new TextBlock { Text = text, Foreground = Paint.Dim, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new(0, 2, 0, 4) });
        if (guide == 2)
        {
            var w = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new(20, 6, 0, 0) };
            foreach (var g in AllGroups()) { var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 4, 0, 4) }; var i = Glyph(g.Icon, 15, g.Color); i.Width = 28; p.Children.Add(i); p.Children.Add(new TextBlock { Text = g.Name, Width = 38, FontWeight = FontWeights.SemiBold }); p.Children.Add(Txt(GuideText(g.Name), 12, Paint.Dim)); w.Children.Add(p); }
            LGuide.Children.Add(w);
        }
        if (guide == 3) foreach (var (id, name, _, _) in Keys) { var p = new DockPanel { Margin = new(70, 5, 70, 0) }; var k = new Border { Background = (Brush)FindResource("CardHot"), CornerRadius = new(8), Padding = new(10, 4, 10, 4), Child = new TextBlock { Text = keep(id), FontSize = 12, FontWeight = FontWeights.SemiBold } }; DockPanel.SetDock(k, Dock.Right); p.Children.Add(k); var n = Txt(name); n.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(n); LGuide.Children.Add(p); }
        if (guide == 4)
        {
            void Turn(string name, string hint, Func<bool> get, Action<bool> set) { var p = new DockPanel { Margin = new(50, 7, 50, 0) }; var c = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = get(), Focusable = false, VerticalAlignment = VerticalAlignment.Center }; c.Click += (_, _) => { set(c.IsChecked == true); cfg.Save(); }; DockPanel.SetDock(c, Dock.Right); p.Children.Add(c); var s = new StackPanel(); s.Children.Add(Txt(name)); s.Children.Add(Txt(hint, 11.5, Paint.Dim)); p.Children.Add(s); LGuide.Children.Add(p); }
            Turn("開機時自動打開", "不用每次自己點", Tray.AutoStart, v => { if (!demo) Tray.SetAutoStart(v); }); Turn("顯示 Windows 通知", "在這裡看 Discord、LINE 等通知", () => cfg.ShowNotifications, v => cfg.ShowNotifications = v); Turn("記住複製過的東西", "只放在記憶體，關掉就清空", () => cfg.WatchClipboard, v => cfg.WatchClipboard = v);
            LGuide.Children.Add(new TextBlock { Text = "要結束我的時候，在右下角小圖示按右鍵。", FontSize = 12, Foreground = Paint.Dim, TextAlignment = TextAlignment.Center, Margin = new(0, 10, 0, 0) });
        }
        var foot = new Grid { Margin = new(0, 16, 0, 0) }; var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < GuideSteps; i++) dots.Children.Add(new Border { Width = i == guide ? 18 : 6, Height = 6, CornerRadius = new(3), Background = i == guide ? Paint.Ink : Paint.Track, Margin = new(3, 0, 3, 0) }); foot.Children.Add(dots);
        if (guide < GuideSteps - 1) { var skip = Chip("跳過", EndGuide); skip.Background = Brushes.Transparent; skip.HorizontalAlignment = HorizontalAlignment.Left; foot.Children.Add(skip); }
        var next = Chip(guide == GuideSteps - 1 ? "開始使用" : "下一步", () => GuideTo(guide + 1), true); next.Margin = new(0); next.HorizontalAlignment = HorizontalAlignment.Right; foot.Children.Add(next); LGuide.Children.Add(foot);
    }
    static string GuideText(string group) => group switch { "系統" => "電腦狀態、斷線紀錄", "控制" => "音量、情境、錄影", "音樂" => "切歌、看進度", "通知" => "所有程式的通知", "檔案" => "暫存、手機傳檔、剪貼簿", "今天" => "待辦、筆記、番茄鐘", "遊戲" => "遊玩時間、FPS", "搜尋" => "程式、檔案、計算", "AI" => "問問題、翻譯", _ => "" };

    // ───────── 開發用 ─────────
    void FakePlus()
    {
        fakeSounds = [new(@"C:\Windows\notepad.exe", "Discord", @"C:\Windows\notepad.exe", 100, false, true), new(@"C:\Windows\explorer.exe", "Microsoft Edge", @"C:\Windows\explorer.exe", 45, false, true), new(@"C:\x\Dinkum.exe", "Dinkum", @"C:\x\Dinkum.exe", 20, true, false), new("system", "系統音效", "", 60, false, false)];
        void Add(double day, double sec, Health h) { var a = DateTime.Now.AddDays(-day); net.Items.Add(new() { Start = a, End = a.AddSeconds(sec), Cause = h, Host = "mc.example.com" }); } Add(.05, 82, Health.Router); Add(1.2, 9, Health.Line); Add(1.3, 340, Health.Server); Add(4, 4000, Health.Adapter);
        cfg.Pins = ["johndoe@example.com", "您好，附件是這週的作業，麻煩老師了。"]; clips.Items.Insert(0, new("#5AC8FA", null, DateTime.Now)); clips.Items.Insert(0, new("Please submit your homework before Friday.", null, DateTime.Now));
    }
    async Task ShotsPlus(Action<string> save)
    {
        const string wall = @"C:\Windows\Web\Wallpaper\Windows\img0.jpg"; chosenFiles.Add(wall); Open(Tab.Shelf); await Task.Delay(700); save("files-a"); toolStep = "compress"; DrawTools(); Refit(); await Task.Delay(500); save("files-b"); toolStep = ""; toolSay = "做好了  ·  4.2 MB → 736 KB"; FillShelf(); Refit(); await Task.Delay(500); save("files-c"); chosenFiles.Clear(); toolSay = "";
        Open(Tab.Search); foreach (var (q, n) in new[] { ("10公里換英里", "a"), ("記事", "b"), ("", "c") }) { SInput.Text = q; await Task.Delay(n == "b" ? 3500 : 900); save("search-" + n); }
        ShowPop(new("\uE8C8", "複製了網址", "https://example.com/很長很長的一段網址會被切掉", Paint.Cyan, 30, false, Tab.Clip, "打開", () => { })); await Task.Delay(600); save("pop-act"); pop = null; popTimer.Stop();
        NagAbout("YouTube"); await Task.Delay(600); save("pop-focus"); pop = null; popTimer.Stop();
        StartGuide(); for (int i = 0; i < GuideSteps; i++) { GuideTo(i); await Task.Delay(600); save("guide-" + i); } EndGuide();
    }

    internal async Task<string> PokePlus()
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info);
        void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        // 新手教學：移開再移上來會到下一步
        cfg.HiddenTabs = []; cfg.TabOrder = []; pops.Clear(); urgent.Clear(); popTimer.Stop(); pop = null; cfg.Welcomed = false; StartGuide(); GuideTo(1); keepUntil = dragOver = default; TryClose(); bool shut = look == Look.Compact; var was = $"{look} 滑鼠在上面={Island.IsMouseOver} 打字={typing} 問AI={asking != null} 抓住={Mouse.Captured}"; Open(null); Check("教學：移開再移上來", shut && guide == 2 && look == Look.Full, $"{was} 第 {guide} 步"); keepUntil = default; TryClose(); Check("教學中不會自己收起來", look == Look.Full); GuideTo(4); GuideTo(5); Check("教學結束後不再出現", guide < 0 && cfg.Welcomed && PGuide.Visibility != Visibility.Visible);
        StartGuide(); Push(new("", "太燙了", "", Paint.Red, 3, true, Tab.System)); Check("教學不會被警告蓋掉", look == Look.Full && guide == 0 && urgent.Count == 1); EndGuide(); keepUntil = default; TryClose(); Check("教學完再跳警告", look == Look.Banner && BTitle.Text == "太燙了"); popTimer.Stop(); pop = null;
        StartGuide(); Open(Tab.Ai); Check("教學中按快捷鍵就離開教學", guide < 0 && tab == Tab.Ai);
        // 專注模式
        keepUntil = default; Settle(); cfg.FocusMode = true; StartTimer(Pomodoro, 25); Push(new("", "a", "b", Paint.Yellow, 3, false, Tab.Notice)); Check("專注時收起一般通知", pop == null && held == 1); NagAbout("YouTube"); Check("分心時會提醒", look == Look.Banner && BAct.Visibility == Visibility.Visible); Press(BAct); Check("按「正事要用」就不再提醒", excused.Contains("YouTube") && look == Look.Compact);
        cfg.TimerSound = false; TimerDone(); Check("專注完成說有幾則通知", BText.Text.Contains("1 則")); Press(BAct); Check("接著休息", timer.Label == "休息" && timer.Active); timer.Stop();
        // 剪貼簿
        pop = null; Settle(); cfg.PopClip = true; OnCopied("https://example.com/x"); Check("複製網址跳出按鈕", look == Look.Banner && (string)BAct.Content == "打開"); popTimer.Stop(); pop = null; Settle(); OnCopied("普通文字"); Check("普通文字不打擾", look == Look.Compact);
        cfg.Pins = []; clips.Items.Clear(); clips.Items.Add(new("常用的一段字", null, DateTime.Now)); clips.Items.Add(new("別的", null, DateTime.Now)); Open(Tab.Clip); KInput.Text = "常用"; Check("搜尋剪貼簿", LClip.Children.Count == 1); KInput.Text = ""; TogglePin("常用的一段字"); clips.Clear(); FillClips(); Check("清除後釘選還在", cfg.Pins.Count == 1 && LClip.Children.Count == 1);
        // 搜尋
        Open(Tab.Search); SInput.Text = "12*12"; Check("搜尋算數", hits[0] is { Kind: HitKind.Answer, Target: "144" }); SInput.Text = "控制台"; await Task.Delay(1200); SInput.Text = "控制"; Check("最後兩列是網路和 AI", hits[^2].Kind == HitKind.Web && hits[^1].Kind == HitKind.Ask); SInput.Text = "";
        // 斷線、音量
        Open(Tab.Net); Check("斷線紀錄文字", NetReport().Contains("路由器") && LNet.Children.Count == 4); Open(Tab.Mixer); await Task.Delay(100); Check("每個程式一條音量", mix.Count == 4 && mix["system"].Num.Text == "60%");
        // 隱藏動態島時的錄影遮罩：設定得上去才代表不會被錄進去
        keepUntil = DateTime.Now.AddSeconds(20); await Task.Delay(700); var c = Island.PointToScreen(new Point(0, 0)); int cw = (int)(Island.ActualWidth * VisualTreeHelper.GetDpi(this).DpiScaleX), ch = (int)(120 * VisualTreeHelper.GetDpi(this).DpiScaleY); int[] Cap() => Native.Capture((int)c.X, (int)c.Y, cw, ch)!;
        static double Far(int[] x, int[] y) => x.Zip(y, (m, n) => (double)Math.Abs((m >> 8 & 255) - (n >> 8 & 255))).Average();
        var with = Cap(); bool set = Native.SetWindowDisplayAffinity(hwnd, 0x11); await Task.Delay(300); var masked = Cap(); Native.SetWindowDisplayAffinity(hwnd, 0); Opacity = 0; await Task.Delay(300); var gone = Cap(); Opacity = 1;
        Check("錄影時錄不到動態島", set && Far(masked, gone) < Math.Max(3, Far(with, gone) * .3), $"遮住後和真的沒有它差 {Far(masked, gone):0.0}，沒遮差 {Far(with, gone):0.0}");
        return string.Join("\n", o);
    }
}
