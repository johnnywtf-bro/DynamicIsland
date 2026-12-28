using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 音樂：點進度條跳過去、選要控制哪個來源、直接選歌（本機和網頁）。還有鎖定電腦時休息。
public partial class IslandWindow
{
    List<Song>? songs; DateTime songsAt; bool songsBusy, folderOpen, picking; string songSay = ""; const int First = 12, Typed = 30; int songMax = First; List<Song> songHits = []; readonly Dictionary<string, (Button Row, TextBlock Icon)> songRows = new(StringComparer.OrdinalIgnoreCase); IReadOnlyList<Source> shownSources = [];

    void BuildSongPage()
    {
        MSeek.Focusable = false; MSeek.Step = 1; MSeek.Changed += (v, done) => { MPos.Text = Clock(TimeSpan.FromSeconds(v)); if (done) _ = media.Seek(TimeSpan.FromSeconds(v)); };
        OScroll.ScrollChanged += (_, _) => { if (OScroll.VerticalOffset > 0 && OInput.Text.Trim() == "" && OScroll.VerticalOffset + OScroll.ViewportHeight > OScroll.ExtentHeight - 300) MoreSongs(24); };
        MChoose.Click += (_, _) => Select(Tab.Songs);
        OInput.PreviewMouseLeftButtonDown += (_, _) => StartTyping(OInput); OInput.TextChanged += (_, _) => { OHint.Visibility = OInput.Text == "" ? Visibility.Visible : Visibility.Collapsed; songMax = Typed; songSay = ""; folderOpen = false; FillSongs(); OScroll.ScrollToTop(); };
        OInput.KeyDown += (_, e) => { if (e.Key != Key.Enter) return; e.Handled = true; if (LSong.Children.OfType<Button>().FirstOrDefault() is { } b) b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); };
        media.Songs.Failed += n => Dispatcher.BeginInvoke(() => { songSay = $"「{Cut(n, 24)}」放不出來，跳過了"; if (tab == Tab.Songs) FillSongs(); });
    }

    // ───────── 正在播放：有好幾個來源時可以選 ─────────
    void FillSources()
    {
        if (shownSources.SequenceEqual(media.Sources) && MSources.Children.Count == (media.Sources.Count > 1 ? media.Sources.Count : 0)) return; shownSources = media.Sources; MSources.Children.Clear(); if (shownSources.Count < 2) return;
        foreach (var s in shownSources)
        {
            var b = Chip((s.Playing ? "♪ " : "") + s.Name + (s.On ? "" : "：" + Cut(OneLine(s.Title), 12)), () => _ = media.Pick(s.Id), s.On); b.Margin = new(0, 0, 6, 6); b.ToolTip = s.Title + (s.On ? "\n現在控制的是這個" : "\n改成控制這個"); MSources.Children.Add(b);
        }
    }

    // ───────── 選歌 ─────────
    /// 展開的動畫在跑的時候只畫看得到的那幾首，其他的等動完或往下捲再補，才不會頓一下。
    void OpenSongs()
    {
        songSay = ""; folderOpen = false; songMax = First; OScroll.ScrollToTop(); FillSongs(); LoadSongs();
        if (OInput.Text.Trim() != "") _ = Dispatcher.InvokeAsync(async () => { await Task.Delay(600); if (tab == Tab.Songs && songMax < Typed) { songMax = Typed; FillSongs(); } });
    }
    async void LoadSongs(bool force = false)
    {
        if (songsBusy || !force && songs != null && DateTime.UtcNow - songsAt < TimeSpan.FromMinutes(2)) return; songsBusy = true;
        try { var dirs = SongBook.Folders(cfg).ToArray(); var got = await Task.Run(() => SongBook.Scan(dirs, stop)); bool same = songs != null && songs.SequenceEqual(got); songs = got; songsAt = DateTime.UtcNow; if (!same && tab == Tab.Songs) FillSongs(); }
        catch (Exception e) { Log.Write("列出歌曲", e); songs ??= []; }
        finally { songsBusy = false; }
    }

    double SongTop() { Stale(SBar); SBar.Measure(new Size(462, double.PositiveInfinity)); return 114 + SBar.DesiredSize.Height; }

    void FillSongs()
    {
        SBar.Children.Clear(); LSong.Children.Clear(); songRows.Clear(); songHits = []; var q = OInput.Text.Trim(); var url = ClipKind.Link(q);
        void Bar(Button b) { b.Margin = new(0, 0, 6, 6); SBar.Children.Add(b); }
        void Side(bool web) { cfg.SongWeb = web; cfg.Save(); folderOpen = false; songSay = ""; songMax = First; FillSongs(); OScroll.ScrollToTop(); }
        Bar(Chip("本機", () => Side(false), !cfg.SongWeb)); Bar(Chip("網頁", () => Side(true), cfg.SongWeb));
        if (!cfg.SongWeb)
        {
            var mix = Chip(cfg.SongShuffle ? "隨機：開" : "隨機：關", () => { cfg.SongShuffle = !cfg.SongShuffle; cfg.Save(); FillSongs(); }); mix.ToolTip = "下一次點歌時開始算"; Bar(mix);
            Bar(Chip(folderOpen ? "資料夾 ▴" : "資料夾 ▾", () => { folderOpen = !folderOpen; FillSongs(); }));
        }
        else if (clips.Items.FirstOrDefault()?.Text is { } c && ClipKind.Link(c) is { } fresh && cfg.WebSongs.All(w => w.Url != fresh)) { var add = Chip("＋ 剛複製的網址", () => KeepWeb(fresh)); add.ToolTip = fresh; Bar(add); }
        if (songSay != "") Say(songSay); if (folderOpen) Folders();
        if (url != null) { Line("\uE774", Paint.Cyan, "打開這個網址", url, () => OpenWeb(url)); if (cfg.WebSongs.All(w => w.Url != url)) Line("\uE710", Paint.Green, "存到網頁清單", "下次點一下就能放", () => { OInput.Clear(); KeepWeb(url); }); }
        else if (cfg.SongWeb) Webs(q); else Locals(q);
        if (q != "" && url == null) foreach (var (n, at) in SongBook.Sites) Line("\uE721", Paint.Cyan, $"在 {n} 找「{Cut(q, 24)}」", "用瀏覽器打開", () => OpenWeb(at + Uri.EscapeDataString(q)));
        MarkSong(); Refit();
    }
    void Say(string s) => LSong.Children.Add(new TextBlock { Text = s, FontSize = 12, Foreground = Paint.Dim, TextWrapping = TextWrapping.Wrap, Margin = new(6, 2, 6, 6) });

    Button Line(string icon, Brush color, string title, string info, Action go, string tip = "", Button? side = null)
    {
        var p = new DockPanel(); var i = Glyph(icon, 15, color); i.Width = 22; i.Margin = new(0, 0, 8, 0); p.Children.Add(i); if (side != null) { DockPanel.SetDock(side, Dock.Right); p.Children.Add(side); }
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Txt(title)); if (info != "") s.Children.Add(Txt(info, 11, Paint.Dim)); p.Children.Add(s);
        var b = new Button { Style = (Style)FindResource("Btn"), Content = p, Height = 40, Padding = new(10, 0, 6, 0), Margin = new(0, 0, 6, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = tip == "" ? null : tip }; b.Click += (_, e) => { if (e.OriginalSource == b) go(); }; LSong.Children.Add(b); return b;
    }

    void Locals(string q)
    {
        if (songs == null) { Say("正在找歌…"); return; } var hit = SongBook.Find(songs, q);
        if (hit.Count == 0) { Say(q != "" ? "本機沒有這首，可以到網頁找" : "這些資料夾裡沒有歌。按上面的「資料夾」換一個，或到「網頁」存你常聽的連結。"); return; }
        songHits = hit; foreach (var s in hit.Take(songMax)) SongRow(s); if (q != "" && hit.Count > songMax) Say($"還有 {hit.Count - songMax} 首，多打幾個字會更準");
    }
    void SongRow(Song s) { var hit = songHits; var b = Line("\uE8D6", Paint.Dim, s.Name, s.Folder, () => PlaySong(hit, s), s.Path); songRows[s.Path] = (b, (TextBlock)((DockPanel)b.Content).Children[0]); }
    /// 往下捲到快沒了就再補一些。
    void MoreSongs(int n) { if (songHits.Count <= songMax) return; foreach (var s in songHits.Skip(songMax).Take(n)) SongRow(s); songMax += n; MarkSong(); }
    /// 點正在放的那首＝暫停或繼續；點別首就從那首開始，後面照清單放下去。
    void PlaySong(List<Song> all, Song s)
    {
        songSay = ""; if (media.Songs.Loaded && media.Songs.Path.Equals(s.Path, StringComparison.OrdinalIgnoreCase)) { _ = media.Songs.Toggle(); return; }
        var list = all.Select(x => x.Path).ToArray(); int at = all.IndexOf(s); if (cfg.SongShuffle) { (list[0], list[at]) = (list[at], list[0]); Random.Shared.Shuffle(list.AsSpan(1)); at = 0; }
        _ = media.PlaySongs(list, at);
    }
    void MarkSong()
    {
        var now = media.Songs.Loaded ? media.Songs.Path : ""; bool on = media.Sources.Any(x => x.Id == media.Songs.Id && x.Playing);
        foreach (var (path, (row, icon)) in songRows) { bool me = path.Equals(now, StringComparison.OrdinalIgnoreCase); row.Background = me ? (Brush)FindResource("Card") : Brushes.Transparent; icon.Text = me ? on ? "\uE769" : "\uE768" : "\uE8D6"; icon.Foreground = me ? Tint(Paint.Pink) : Paint.Dim; }
    }

    void Webs(string q)
    {
        var hit = cfg.WebSongs.Where(w => q == "" || SearchService.Score(q, w.Name + " " + w.Url) > 0).ToList();
        if (hit.Count == 0 && q == "") Say("把常聽的歌或播放清單存在這裡，點一下就用瀏覽器打開來放。\n在瀏覽器複製網址，回來按「＋ 剛複製的網址」，或直接貼在上面。");
        foreach (var w in hit) Line("\uE774", Paint.Pink, w.Name, new Uri(w.Url).Host.Replace("www.", ""), () => OpenWeb(w.Url), w.Url, Tiny("\uE711", "從清單拿掉", () => { cfg.WebSongs.Remove(w); cfg.Save(); FillSongs(); }));
    }
    /// 先存起來，名字問到了再換上去。
    async void KeepWeb(string url)
    {
        if (cfg.WebSongs.Any(w => w.Url == url)) return; var one = new WebSong { Url = url, Name = new Uri(url).Host.Replace("www.", "") }; cfg.WebSongs.Insert(0, one); cfg.SongWeb = true; cfg.Save(); songSay = ""; FillSongs();
        if (demo) return; one.Name = await SongBook.NameOf(url); cfg.Save(); if (tab == Tab.Songs) FillSongs();
    }
    /// 用瀏覽器打開，動態島自己在放的歌先停下來。
    void OpenWeb(string url)
    {
        if (demo) { rung.Add(url); return; } if (!Run(url)) { songSay = "打不開瀏覽器"; FillSongs(); return; }
        if (media.Songs.Loaded) _ = media.Songs.Pause(); typing = false; SetEx(Native.WS_EX_NOACTIVATE, true); keepUntil = default; Settle(); NextPop(); // 讓剛打開的網頁留在最前面
    }

    void Folders()
    {
        foreach (var d in SongBook.Folders(cfg).ToArray()) Line("\uE8B7", Directory.Exists(d) ? Paint.Yellow : Paint.Red, d, Directory.Exists(d) ? "" : "找不到這個資料夾", () => Run(d), "打開這個資料夾", Tiny("\uE711", "不要找這裡（不會刪除檔案）", () => { cfg.SongFolders = [.. SongBook.Folders(cfg).Where(x => x != d)]; FoldersChanged(); }));
        var add = Chip("＋ 加資料夾", PickFolder); add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new(6, 4, 0, 10); LSong.Children.Add(add);
    }
    void PickFolder()
    {
        picking = true;
        try { var d = new Microsoft.Win32.OpenFolderDialog { Title = "選放歌的資料夾" }; if (d.ShowDialog(this) == true) { var all = SongBook.Folders(cfg); if (!all.Contains(d.FolderName, StringComparer.OrdinalIgnoreCase)) cfg.SongFolders = [.. all, d.FolderName]; FoldersChanged(); } }
        catch (Exception e) { Log.Write("選歌曲資料夾", e); }
        finally { picking = false; keepUntil = DateTime.Now.AddSeconds(6); }
    }
    void FoldersChanged() { cfg.Save(); FillSongs(); LoadSongs(true); }

    // ───────── 鎖定電腦 ─────────
    /// 鎖定後沒人在看：畫面不更新，背景檢查放慢；計時和提醒照常。
    void SawLock(int what)
    {
        bool? now = what switch { 7 or 2 or 4 => true, 8 or 1 or 3 or 5 => false, _ => null }; if (now is not { } on || on == Calm.Locked) return; Calm.Locked = on;
        if (on) { bars.Stop(); keepUntil = default; if (look == Look.Full && !typing) TryClose(); } else Refresh();
        Slow();
    }
    /// 有計時器在跑就維持每秒看一次，時間到才不會慢半拍。
    void Slow() { var want = TimeSpan.FromSeconds(Calm.Locked && !timer.Active ? 3 : 1); if (tick.Interval != want) tick.Interval = want; }

    // ───────── 還原備份之後 ─────────
    internal StatsService Stats => stats; internal NetLog Net => net; internal string NotesFile => notes.FilePath;
    /// 整份設定換掉了，把每個地方都重畫一次。
    internal void Reloaded()
    {
        cfg.Save(); chosenFiles.Clear(); songs = null; hitIcons.Clear(); ApplySettings(); FillShortcuts(); FillTodos(); FillShelf(); FillBlue(); VoiceIcon(); if (!demo) { BindHotkey(); _ = Task.Run(weather.Update); } SettingsChanged?.Invoke();
    }

    // ───────── 開發用 ─────────
    async Task ShotsSongs(Action<string> save)
    {
        var t = new Track("測試歌曲 名稱有點長的那種 Night Drive", "某位歌手", true, null, TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(214), DateTimeOffset.Now, true); var keep = media.Current;
        media.Current = t; media.Sources = [new("a", "Spotify", t.Title, true, true), new("chrome", "Chrome", "三小時讀書用的輕音樂合輯", false, false), new("DynamicIsland.songs", "本機", "晴天", false, false)]; Open(Tab.Music); await Task.Delay(700); save("music-sources");
        media.Current = null; media.Sources = []; Open(Tab.Music); await Task.Delay(700); save("music-none");
        cfg.SongWeb = false; songs = [.. Enumerable.Range(1, 60).Select(i => new Song($@"C:\歌\{i}.mp3", i == 2 ? "一首歌名特別特別長的歌，用來看看太長的時候會不會把旁邊的東西擠出去畫面外面 feat. 很多人" : $"示範歌曲 {i:00}", i % 3 == 0 ? "英文" : "中文"))]; songsAt = DateTime.UtcNow.AddHours(1);
        Open(Tab.Songs); await Task.Delay(700); save("songs-local"); OInput.Text = "歌曲 1"; await Task.Delay(500); save("songs-find"); OInput.Text = "zz"; await Task.Delay(500); save("songs-none"); OInput.Text = "https://www.youtube.com/watch?v=abc"; await Task.Delay(500); save("songs-url"); OInput.Clear(); folderOpen = true; FillSongs(); await Task.Delay(500); save("songs-folder"); folderOpen = false;
        cfg.SongWeb = true; cfg.WebSongs = []; FillSongs(); await Task.Delay(500); save("songs-web0"); cfg.WebSongs = [new() { Name = "三小時讀書用的輕音樂合輯", Url = "https://www.youtube.com/watch?v=abc" }, new() { Name = "我的最愛歌單", Url = "https://open.spotify.com/playlist/x" }]; FillSongs(); await Task.Delay(500); save("songs-web"); cfg.WebSongs = []; cfg.SongWeb = false; songs = null; media.Current = keep;
    }

    internal async Task<string> PokeSongs()
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info); void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Button Named(Panel p, string s) => p.Children.OfType<Button>().First(b => b.Content is TextBlock t && t.Text.StartsWith(s)); Button Row(string s) => LSong.Children.OfType<Button>().First(b => b.Content is DockPanel d && d.Children.OfType<StackPanel>().Any(x => ((TextBlock)x.Children[0]).Text.StartsWith(s)));
        pop = null; urgent.Clear(); popTimer.Stop(); media.Current = new("a", "b", true, null, TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(200), DateTimeOffset.Now, true); media.Sources = []; Open(Tab.Music); await Task.Delay(500); UpdateLayout();
        Check("進度條跟著歌走", Math.Abs(MSeek.Value - 50) < 3 && MSeek.Max == 200 && MSeek.IsHitTestVisible, $"{MSeek.Value:0.0}/{MSeek.Max}"); media.Current = media.Current with { CanSeek = false }; RefreshPage(); Check("不能跳的就按不到", !MSeek.IsHitTestVisible);
        media.Sources = [new("a", "A", "x", true, true), new("b", "B", "y", false, false)]; FillSources(); double tall = PageHeight(); Check("兩個來源才出現選擇", MSources.Children.Count == 2); media.Sources = [media.Sources[0]]; FillSources(); Check("只有一個就不出現", MSources.Children.Count == 0 && PageHeight() < tall);
        media.Current = null; media.Sources = []; RefreshPage(); Check("沒在放歌時可以去選歌", MEmpty.IsVisible); Press(MChoose); Check("到選歌頁", tab == Tab.Songs);
        for (int i = 0; i < 80 && songsBusy; i++) await Task.Delay(50); cfg.SongWeb = false; cfg.WebSongs = []; songsAt = DateTime.UtcNow.AddHours(1); songs = [.. Enumerable.Range(1, 200).Select(i => new Song($@"C:\x\{i}.mp3", $"歌 {i}", "夾"))]; var w = System.Diagnostics.Stopwatch.StartNew(); FillSongs(); UpdateLayout(); o.Add($"資訊 第一次畫 {w.ElapsedMilliseconds}ms");
        Check("先畫看得到的", songRows.Count == 12); for (int i = 0; i < 40 && songRows.Count < 200; i++) { OScroll.ScrollToVerticalOffset(OScroll.VerticalOffset + 400); await Task.Delay(30); } Check("一直捲會補到最後一首", songRows.Count == 200 && LSong.Children.Count == 200, songRows.Count.ToString()); OInput.Text = "歌 17"; Check("找歌名", songRows.Count == 12 && LSong.Children.OfType<Button>().First() == Row("歌 17"), songRows.Count.ToString()); rung.Clear(); Press(Row("在 YouTube 找")); Check("到 YouTube 找", rung is ["https://www.youtube.com/results?search_query=%E6%AD%8C%2017"], string.Join(",", rung));
        OInput.Text = "www.youtube.com/watch?v=1"; Press(Row("存到網頁清單")); Check("存網址", cfg.WebSongs is [{ Url: "https://www.youtube.com/watch?v=1" }] && cfg.SongWeb && OInput.Text == ""); OInput.Text = "javascript:alert(1)"; Check("奇怪的網址不當網址", LSong.Children.OfType<Button>().All(b => b != LSong.Children.OfType<Button>().FirstOrDefault(x => x.ToolTip is string s && s.StartsWith("javascript")))); OInput.Clear();
        rung.Clear(); Press(Row("youtube.com")); Check("點一下打開網頁", rung is ["https://www.youtube.com/watch?v=1"]); Press((Button)((DockPanel)Row("youtube.com").Content).Children[1]); Check("從清單拿掉，不會順便打開", cfg.WebSongs.Count == 0 && rung.Count == 1);
        Press(Named(SBar, "本機")); Press(Named(SBar, "隨機")); Check("隨機開關", cfg.SongShuffle); cfg.SongShuffle = false; Press(Named(SBar, "資料夾")); Check("資料夾展開", folderOpen && LSong.Children.OfType<Button>().Any(b => b.Content is TextBlock { Text: "＋ 加資料夾" }));
        // 鎖定電腦
        SawLock(7); Check("鎖定後放慢", Calm.Locked && tick.Interval.TotalSeconds == 3 && Calm.Of(1, 2, 3) == 3); timer.Start("x", TimeSpan.FromMinutes(5)); Slow(); Check("計時中維持每秒", tick.Interval.TotalSeconds == 1); timer.Stop(); var rest = Calm.Rest(60000, 60000, 60000, stop); SawLock(8); Check("解鎖馬上醒來", !Calm.Locked && tick.Interval.TotalSeconds == 1 && await Task.WhenAny(rest, Task.Delay(1000)) == rest);
        folderOpen = false; songs = null; songRows.Clear(); media.Sources = []; keepUntil = default; Settle(); await Task.Delay(300); return string.Join("\n", o);
    }
}
