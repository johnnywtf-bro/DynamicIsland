using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

public enum Tab { System, Control, Music, Notice, Download, Game, Timer, Today, Clip, Ai, Remind, Shelf, Procs, Mixer, Net, Record, Search, Phone, Note, Songs }
enum Look { Compact, Banner, Full, Mini, Hidden }
sealed record Pop(string Icon, string Title, string Text, Brush Color, double Seconds, bool Alert, Tab Tab, string Act = "", Action? Do = null, bool Mine = false, string Sound = ""); // Mine＝使用者自己剛按的，專注時也要讓他看到結果

public partial class IslandWindow : Window
{
    readonly Settings cfg; readonly CancellationToken stop;
    readonly SystemMonitor sys; readonly MediaService media = new(); readonly NotificationService notices = new();
    readonly DownloadService downloads = new(); readonly GameService games; readonly ClipboardService clips;
    readonly AiService ai; readonly MinecraftGuard guard; readonly FpsService fps = new(); readonly WeatherService weather; readonly Countdown timer = new(); readonly BluetoothService blue = new(); readonly ProcessService procs = new(); readonly StatsService stats = StatsService.Load();

    internal readonly (Tab Id, string Icon, string Name, Brush Color, double Height)[] tabs =
    [
        (Tab.System, "\uE9D9", "狀態", Paint.Cyan, 246), (Tab.Procs, "\uE950", "程式排行", Paint.Purple, 352), (Tab.Net, "\uE774", "網路紀錄", Paint.Cyan, 380), (Tab.Control, "\uE9E9", "快速控制", Paint.Green, 300), (Tab.Mixer, "\uE767", "音量", Paint.Green, 380), (Tab.Record, "\uE7C8", "錄影", Paint.Red, 330), (Tab.Music, "\uE8D6", "正在播放", Paint.Pink, 190), (Tab.Songs, "\uE8D6", "選歌", Paint.Pink, 396), (Tab.Notice, "\uEA8F", "通知", Paint.Yellow, 300),
        (Tab.Download, "\uE896", "下載", Paint.Green, 250), (Tab.Game, "\uE7FC", "遊戲", Paint.Orange, 268), (Tab.Timer, "\uE916", "計時器", Paint.Red, 224), (Tab.Today, "\uE787", "待辦與提醒", Paint.Yellow, 400), (Tab.Shelf, "\uE7B8", "暫存區", Paint.Green, 384), (Tab.Phone, "\uE8EA", "手機傳檔", Paint.Green, 330), (Tab.Note, "\uE70B", "筆記", Paint.Yellow, 400), (Tab.Clip, "\uE77F", "剪貼簿", Paint.Cyan, 360), (Tab.Search, "\uE721", "搜尋", Paint.Cyan, 420), (Tab.Ai, "\uE8BD", "AI", Paint.Purple, 340)
    ];
    /// 上方圖示一組一個；同一組有好幾頁時，下面再出現小分頁。
    internal sealed record Group(string Name, string Icon, Brush Color, Tab[] Pages);
    internal static readonly Group[] Groups =
    [
        new("系統", "\uE9D9", Paint.Cyan, [Tab.System, Tab.Procs, Tab.Net]), new("控制", "\uE9E9", Paint.Green, [Tab.Control, Tab.Mixer, Tab.Record]), new("音樂", "\uE8D6", Paint.Pink, [Tab.Music, Tab.Songs]), new("通知", "\uEA8F", Paint.Yellow, [Tab.Notice]),
        new("檔案", "\uE8B7", Paint.Green, [Tab.Shelf, Tab.Phone, Tab.Download, Tab.Clip]), new("今天", "\uE787", Paint.Yellow, [Tab.Today, Tab.Note, Tab.Timer]), new("遊戲", "\uE7FC", Paint.Orange, [Tab.Game]), new("搜尋", "\uE721", Paint.Cyan, [Tab.Search]), new("AI", "\uE8BD", Paint.Purple, [Tab.Ai])
    ];
    static Group GroupOf(Tab t) => Groups.First(g => g.Pages.Contains(t));
    readonly Dictionary<Group, Button> tabButtons = new(); readonly Dictionary<Group, Tab> lastIn = new(); readonly Dictionary<Tab, FrameworkElement> pages;
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(1) }, hover = new(), bars = new() { Interval = TimeSpan.FromMilliseconds(110) }, popTimer = new();
    readonly Queue<Pop> pops = new(), urgent = new();

    Look look = Look.Compact; Tab tab = Tab.System; Pop? pop;
    IntPtr hwnd, before; bool typing, hot, demo, enabled = true; int ticks; DateTime keepUntil;
    List<SteamGame> recent = []; CancellationTokenSource? asking; byte[]? shownCover; bool answered;

    public bool Enabled { get => enabled; set { enabled = value; Settle(); NextPop(); } }

    public IslandWindow(Settings settings, CancellationToken ct)
    {
        cfg = settings; stop = ct;
        sys = new(cfg, net); search = new(cfg); games = new(cfg); clips = new(cfg, Dispatcher); ai = new(cfg); guard = new(cfg, games); weather = new(cfg);
        InitializeComponent();
        pages = new() { [Tab.System] = PSystem, [Tab.Control] = PControl, [Tab.Timer] = PTimer, [Tab.Today] = PToday, [Tab.Shelf] = PShelf, [Tab.Procs] = PProcs, [Tab.Music] = PMusic, [Tab.Notice] = PNotice, [Tab.Download] = PDown, [Tab.Game] = PGame, [Tab.Clip] = PClip, [Tab.Ai] = PAi, [Tab.Mixer] = PMixer, [Tab.Net] = PNet, [Tab.Record] = PRecord, [Tab.Search] = PSearch, [Tab.Phone] = PPhone, [Tab.Note] = PNote, [Tab.Songs] = PSongs };
        foreach (var g in Groups)
        {
            var b = new Button { Style = (Style)FindResource("IconBtn"), Content = g.Icon, ToolTip = g.Name, Width = 44, Margin = new(1, 0, 1, 0) };
            b.Click += (_, _) => Select(lastIn.TryGetValue(g, out var l) && !cfg.HiddenTabs.Contains(l) ? l : g.Pages.First(p => !cfg.HiddenTabs.Contains(p))); tabButtons[g] = b;
        }
        ArrangeTabs(); Select(VisibleTabs()[0]);
        demo = Environment.GetCommandLineArgs().Contains("--shots"); away = demo && !(Environment.GetEnvironmentVariable("DI_SMOOTH") == "1" && Environment.GetEnvironmentVariable("DI_SHORT") == "2"); // 只有要和真的螢幕比對時才留在畫面上

        Island.SizeChanged += (_, _) => Shape();
        Island.MouseEnter += (_, _) => { Hover(true); Warm(); }; Island.MouseLeave += (_, _) => { Hover(false); Cool(); }; still.Tick += (_, _) => { still.Stop(); Rest(); if (look != Look.Full && warm == null && !rec.Running && longEnd == null) Native.FullSpeed(false); };
        hover.Tick += (_, _) => { hover.Stop(); bool ask = look == Look.Banner && pop?.Do != null; if (MouseOver) { if (ask) popTimer.Stop(); /* 有按鈕的橫幅要讓人按得到，不能一碰就展開 */ else if (cfg.OpenOnHover && (look is Look.Compact or Look.Banner)) Open(pop?.Tab); } else { if (ask && !popTimer.IsEnabled) { popTimer.Interval = TimeSpan.FromSeconds(2); popTimer.Start(); } TryClose(); } };
        Full.MouseLeftButtonDown += DragStart; Full.MouseMove += DragMoveX; Full.MouseLeftButtonUp += (_, _) => { if (Full.IsMouseCaptured) { Full.ReleaseMouseCapture(); cfg.Save(); } };
        Island.MouseLeftButtonUp += (_, _) => { if (look is Look.Compact or Look.Banner) Open(pop?.Tab); };
        Gear.Click += (_, _) => OpenSettings();
        BuildNewPages();

        MPlay.Click += (_, _) => _ = media.Toggle(); MNext.Click += (_, _) => _ = media.Next(); MPrev.Click += (_, _) => _ = media.Previous();
        KClear.Click += (_, _) => clips.Clear();
        GFps.Click += async (_, _) => { if (fps.Running) fps.Stop(); else if (await fps.Start() is { } why) Push(new("\uE7BA", "FPS", why, Paint.Orange, 4, true, Tab.Game)); };
        AInput.PreviewMouseLeftButtonDown += (_, _) => StartTyping(AInput); AInput.TextChanged += (_, _) => AHint.Visibility = AInput.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        AInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Ask(); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { keepUntil = default; StopTyping(); Settle(); } };
        Deactivated += (_, _) => { if (typing && !demo) { StopTyping(); TryClose(); } };
        ASend.Click += (_, _) => { if (asking != null) asking.Cancel(); else Ask(); };
        AMic.Click += async (_, _) => { StartTyping(AInput); await Task.Delay(200); Native.PressWinH(); };
        ASnip.Click += (_, _) => StartSnip();
        AVoice.Click += (_, _) => { cfg.SpeakAnswers = !cfg.SpeakAnswers; if (!cfg.SpeakAnswers) ai.Hush(); cfg.Save(); VoiceIcon(); };
        VoiceIcon();

        void Ui(Action a) => Dispatcher.BeginInvoke(a);
        media.Changed += song => Ui(() =>
        {
            if (song && cfg.PopMusic && media.Current is { Playing: true } m && look == Look.Compact) Push(new("\uE8D6", m.Title, m.Artist, Paint.Pink, cfg.PopSeconds * .65, false, Tab.Music));
            Refresh(); if (tab == Tab.Music) { FillSources(); Refit(); } else if (tab == Tab.Songs) MarkSong();
        });
        notices.Arrived += n => Ui(() => { if (SawNotice(n)) return; if (cfg.ShowNotifications && !cfg.MutedApps.Contains(n.App)) Push(new("\uEA8F", n.Title == "" ? n.App : n.Title, n.Body == "" ? n.App : n.Body, Paint.Yellow, cfg.PopSeconds, false, Tab.Notice, Sound: SoundOf("Notice"))); });
        notices.Changed += () => Ui(() => { if (tab == Tab.Notice) { FillNotices(); Refit(); } });
        downloads.Completed += (n, s) => Ui(() => { if (!SawDownload(n) && cfg.PopDownload) Push(new("\uE73E", "下載完成", n, Paint.Green, cfg.PopSeconds, false, Tab.Download, Sound: SoundOf("Download"))); });
        games.Started += g => Ui(() => { if (cfg.PopGame) Push(new("\uE7FC", g.Name, "開始計時，玩得開心！", Paint.Orange, cfg.PopSeconds, false, Tab.Game)); });
        games.Ended += g => Ui(() => { if (cfg.PopGame) Push(new("\uE7FC", g.Name, "這次玩了 " + Span(DateTime.Now - g.Since), Paint.Orange, cfg.PopSeconds, false, Tab.Game)); LoadRecent(); });
        games.FullscreenChanged += () => Ui(() => { if (look != Look.Full && look != Look.Banner && !snipping) Settle(); });
        guard.Danger += (a, b) => Ui(() => Push(new("\uEB52", a, b, Paint.Red, 4, true, Tab.Game, Sound: SoundOf("Warn"))));
        clips.Changed += () => Ui(() => { if (tab == Tab.Clip) { FillClips(); Refit(); } });
        fps.Changed += () => Ui(Refresh); weather.Changed += () => Ui(() => { Refresh(); SettingsChanged?.Invoke(); });

        tick.Tick += (_, _) => Tick(); bars.Tick += (_, _) => CBars.Step();
        popTimer.Tick += (_, _) => { popTimer.Stop(); pop = null; if (look == Look.Banner) Settle(); NextPop(); };
        Loaded += OnLoaded;
    }

    // ───────── 視窗 ─────────
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        hwnd = new WindowInteropHelper(this).Handle;
        SetEx(Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, true); // 不出現在 Alt+Tab、點它不會搶走遊戲焦點
        HwndSource.FromHwnd(hwnd)!.AddHook(Hook);
        Place(); Shape();
        if (demo) { foreach (var k in Keys) HotkeyOf[k.Id] = k.Auto[0]; return; }
        Native.AddClipboardFormatListener(hwnd); Native.WTSRegisterSessionNotification(hwnd, 0);
        BindHotkey();
    }

    async void OnLoaded(object s, RoutedEventArgs e)
    {
        Theme(); if (!filming) sys.Start(stop); tick.Start(); Settle(); LoadRecent();
        if (demo) return;
        _ = Dispatcher.InvokeAsync(async () => { try { await Task.Delay(6000, stop); await WarmUp(); } catch (OperationCanceledException) { } catch (Exception e) { Log.Write("暖機", e); } }, DispatcherPriority.Background);
        weather.Start(stop); blue.Start(stop); downloads.Start(stop); games.Start(stop); guard.Start(stop);
        if (Settings.Recovered) Push(new("\uE7BA", "設定檔壞了", "已經換回上次打開時的設定", Paint.Orange, 10, true, Tab.System));
        if (!cfg.Welcomed) _ = Task.Delay(1200).ContinueWith(_ => Dispatcher.BeginInvoke(StartGuide));
        await media.Start(); await notices.Start(stop);
    }

    IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        switch (msg)
        {
            case Native.WM_MOUSEACTIVATE when !typing: handled = true; return 3; // MA_NOACTIVATE
            case Native.WM_CLIPBOARDUPDATE: clips.OnUpdate(); break;
            case Native.WM_HOTKEY when w == 2: StartSnip(); break;
            case Native.WM_HOTKEY when w == 3: OpenSearch(); break;
            case Native.WM_HOTKEY when w == 4: ToggleRecord(); break;
            case Native.WM_HOTKEY when w == 5: OpenNote(); break;
            case Native.WM_HOTKEY when w == 6: StartMark(); break;
            case Native.WM_HOTKEY when w == EscKey: longEnd?.TrySetResult(MarkEnd.None); break;
            case Native.WM_HOTKEY: if (look == Look.Full && tab == Tab.Ai) { StopTyping(); keepUntil = default; Settle(); } else { Open(Tab.Ai); StartTyping(AInput); } break;
            case Native.WM_WTSSESSION_CHANGE: SawLock((int)w); break;
            case Native.WM_SETTINGCHANGE: // 工作列搬到上面時要讓開
            case Native.WM_DISPLAYCHANGE: Dispatcher.BeginInvoke(Place, DispatcherPriority.Background); break;
        }
        return 0;
    }

    void SetEx(int bits, bool on) { int s = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE), n = on ? s | bits : s & ~bits; if (n != s) Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, n); }

    void Place()
    {
        double k = cfg.Scale / 100; Root.LayoutTransform = new ScaleTransform(k, k); Width = 580 * k; Height = (440 + cfg.TopGap + Halo.Reach(cfg)) * k;
        Island.Margin = new(0, cfg.TopGap, 0, 0);
        double room = Math.Max(0, (SystemParameters.PrimaryScreenWidth - 200 * k) / 2);
        cfg.OffsetX = Math.Clamp(cfg.OffsetX, -room, room);
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2 + cfg.OffsetX; Top = SystemParameters.WorkArea.Top; if (away) { Left -= 9000; if (settings != null) settings.Left = Left - 700; } // 測試時搬到看不到的地方，不要擋住使用者的畫面
    }

    void Shape()
    {
        double w = Island.ActualWidth, h = Island.ActualHeight, r = Math.Min(h / 2, cfg.Round), t = cfg.EdgeWidth; if (w < 3 || h < 3 || w <= 2 * t || h <= 2 * t) return;
        if (Island.CornerRadius.TopLeft != r) Island.CornerRadius = new(r); Body.Clip = new RectangleGeometry(new(0, 0, w - 2 * t, h - 2 * t), Math.Max(0, r - t), Math.Max(0, r - t)); Glow.Around(new((ActualWidth / (cfg.Scale / 100) - w) / 2, cfg.TopGap, w, h), r);
    }

    double dragFrom, offsetFrom;
    void DragStart(object s, MouseButtonEventArgs e) { if (cfg.LockPosition) return; dragFrom = PointToScreen(e.GetPosition(this)).X; offsetFrom = cfg.OffsetX; Full.CaptureMouse(); }
    void DragMoveX(object s, MouseEventArgs e)
    {
        if (!Full.IsMouseCaptured) return;
        cfg.OffsetX = offsetFrom + (PointToScreen(e.GetPosition(this)).X - dragFrom) / VisualTreeHelper.GetDpi(this).DpiScaleX; Place();
    }

    public void ApplySettings()
    {
        Place(); Theme(); ArrangeTabs(); FillPresets(); FillScenes(); FillMacros();
        if (!VisibleTabs().Contains(tab)) Select(VisibleTabs()[0]); else Select(tab);
        if (look is not (Look.Full or Look.Banner)) Settle(); Refresh();
    }
    public void CleanUp()
    {
        longEnd?.TrySetResult(MarkEnd.None); CloseStuck(); phone.Dispose(); toolBusy?.Cancel(); rec.Finish(); net.Save(); tick.Stop(); bars.Stop(); fps.Stop(); ai.Dispose(); settings?.Close(); stats.Save(); cfg.Save();
        Native.RemoveClipboardFormatListener(hwnd); Native.WTSUnRegisterSessionNotification(hwnd); PauseHotkey(); media.Songs.Stop();
    }

    // ───────── 形狀切換 ─────────
    /// 沒有特別的事時該長什麼樣子。
    void Settle()
    {
        if (!enabled) { Show(Look.Hidden); return; }
        var mode = !games.Fullscreen ? FullscreenMode.Keep : games.FullscreenIsGame ? cfg.InGame : cfg.InVideo;
        Show(mode switch { FullscreenMode.Hide => Look.Hidden, FullscreenMode.Mini => Look.Mini, _ => Look.Compact });
    }

    void Show(Look next)
    {
        var was = look; look = next; RefreshCompact();
        var (w, h) = next switch
        {
            Look.Full => (500.0, PageHeight()), Look.Banner => (pop?.Do != null ? 440 : 366, 58), Look.Mini => (compactWidth, 26), Look.Hidden => (60, 10), _ => (compactWidth, 36)
        };
        Banner.Width = pop?.Do != null ? 404 : 330; Show(BAct, pop?.Do != null); BAct.Content = pop?.Act;
        if (next == Look.Full) { Full.Height = fullHeight = h - 2; Full.IsHitTestVisible = true; Full.Visibility = Visibility.Visible; Hold(); UpdateLayout(); } // 先排好版再開始動
        else { warm = null; if (next != was) Hold(); }
        bool grow = h > Island.ActualHeight;
        var ease = grow ? (IEasingFunction)new BackEase { Amplitude = cfg.Bounce * .0056, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = Pace(grow ? 360 : 260);
        Island.BeginAnimation(WidthProperty, new DoubleAnimation(w, time) { EasingFunction = ease });
        Island.BeginAnimation(HeightProperty, new DoubleAnimation(h, time) { EasingFunction = ease });
        Island.BeginAnimation(OpacityProperty, new DoubleAnimation(next == Look.Hidden ? 0 : next == Look.Mini ? .82 : 1, time));
        Layer(Compact, next is Look.Compact or Look.Mini); Layer(Banner, next == Look.Banner); Layer(Full, next == Look.Full);
        SetEx(Native.WS_EX_TRANSPARENT, next is Look.Mini or Look.Hidden || next == Look.Banner && games.Fullscreen); // 全螢幕時滑鼠直接穿過去
        sys.Active = next == Look.Full || games.Current != null;
    }

    double fullHeight;
    /// 清單頁依內容長短決定高度，內容少就不要留一大片空白。
    double PageHeight()
    {
        if (guide >= 0) { PGuide.Measure(new Size(498, double.PositiveInfinity)); return PGuide.DesiredSize.Height + 2; }
        double sub = SubTabs.Visibility == Visibility.Visible ? 36 : 0, max = tabs.First(t => t.Id == tab).Height, min = 170;
        if (tab is Tab.Control or Tab.Game or Tab.Timer or Tab.Mixer or Tab.Record or Tab.Phone or Tab.Music) { var p = pages[tab]; Stale(p); p.Measure(new Size(462, double.PositiveInfinity)); return p.DesiredSize.Height + 72 + sub; }
        (Panel? list, double extra) = tab switch { Tab.Shelf => (LShelf, 98 + ToolsHeight()), Tab.Notice => (LNotice, 70), Tab.Download => (LDown, 70), Tab.Clip => (LClip, 114), Tab.Search => (LFind, 114), Tab.Songs => (LSong, SongTop()), Tab.Note => (LNote, 116 + QBox.ActualHeight), Tab.Net => (LNet, NTools.Visibility == Visibility.Visible ? 180 : 150), Tab.Today => (LTodo, 218), _ => ((Panel?)null, 0.0) };
        if (list == null) return max + sub;
        if (tab == Tab.Today) min = 260;
        Stale(list); list.Measure(new Size(458, double.PositiveInfinity));
        return Math.Clamp(list.DesiredSize.Height + extra, min, max) + sub;
    }
    /// 裡面的東西剛變過、還沒重排時，WPF 只有最裡面那層知道，從外面量會拿到舊的高度。先把這件事往外傳。
    static bool Stale(UIElement e)
    {
        bool bad = !e.IsMeasureValid; for (int i = 0, n = VisualTreeHelper.GetChildrenCount(e); i < n; i++) if (VisualTreeHelper.GetChild(e, i) is UIElement { Visibility: not Visibility.Collapsed } c && Stale(c)) bad = true;
        if (bad && e.IsMeasureValid) e.InvalidateMeasure(); return bad;
    }
    void Refit() { if (look == Look.Full && Math.Abs(PageHeight() - 2 - fullHeight) > 2) Show(Look.Full); }

    static readonly HashSet<FrameworkElement> shown = []; static double rush = 1;
    static void Layer(FrameworkElement e, bool on)
    {
        if (on) { shown.Add(e); e.Visibility = Visibility.Visible; } else shown.Remove(e);
        var a = new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds((on ? 220 : 110) / rush)) { BeginTime = TimeSpan.FromMilliseconds(on ? 90 / rush : 0) };
        if (!on) a.Completed += (_, _) => { if (!shown.Contains(e) && e.Opacity < .05) e.Visibility = Visibility.Collapsed; }; // 淡出到一半又被叫回來就別藏，不然會展開成空的
        e.BeginAnimation(OpacityProperty, a);
    }

    void Hover(bool inside) { if (demo) return; hover.Stop(); hover.Interval = TimeSpan.FromMilliseconds(inside ? Math.Max(1, cfg.HoverDelay) : 350); hover.Start(); if (inside) keepUntil = default; }

    /// 展開。t 為 null 時維持上次看的頁面。
    public void Open(Tab? t)
    {
        if (warmBack is { } mine) { tab = mine; warmBack = null; } // 正在暖機，回到使用者上次看的頁
        if (!enabled) { enabled = true; }
        if (guide >= 0) { if (t != null && pop == null) EndGuide(); else if (guide == 1 && guideLeft) GuideTo(2); }
        popTimer.Stop(); pop = null; keepUntil = MouseOver ? default : DateTime.Now.AddSeconds(6); // 用快捷鍵開的，滑鼠不在上面也先留著
        if (t is { } id) tab = id == Tab.Remind ? Tab.Today : id;
        bool ready = warm == tab; warm = null; if (!ready) Select(tab); RefreshPage(); Show(Look.Full);
    }

    // ───────── 讓動畫順 ─────────
    readonly DispatcherTimer still = new() { Interval = TimeSpan.FromMilliseconds(480) }; Tab? warm;
    bool Moving => still.IsEnabled;
    bool MouseOver => !demo && Island.IsMouseOver; // 測試時使用者可能正在用滑鼠，不能算進去
    /// 動態島從來不是最前面的視窗，Windows 會把它丟到省電的小核慢慢畫。動畫和展開的時候請它全速，收起來就還回去。
    void Hold() { Native.FullSpeed(true); still.Stop(); still.Start(); }
    /// 動完了再清掉用過的記憶體。讓它自己挑時間的話，偶爾會剛好在動畫中間清，那一格會卡 15 到 30 毫秒。
    void Rest() { if (GC.GetTotalAllocatedBytes() is var now && now - eaten > 3_000_000) { eaten = now; GC.Collect(0, GCCollectionMode.Forced, true); } }
    long eaten;
    /// 滑鼠一碰到就先在底下排版好，等真的展開時就不會頓一下。
    void Warm()
    {
        if (demo && !warmTest || look != Look.Compact || !cfg.OpenOnHover || pop != null || guide >= 0 || warm != null || !enabled) return;
        if (warmBack is { } mine) { tab = mine; warmBack = null; }
        Select(tab); RefreshPage(); Full.IsHitTestVisible = false; Full.Height = Math.Max(0, PageHeight() - 2); Full.BeginAnimation(OpacityProperty, null); Full.Opacity = .004; shown.Add(Full); Full.Visibility = Visibility.Visible; Hold(); UpdateLayout(); warm = tab;
    }
    void Cool() { if (warm == null) return; warm = null; if (look == Look.Full) return; shown.Remove(Full); Full.Opacity = 0; Full.Visibility = Visibility.Collapsed; Hold(); }
    /// 每一頁第一次打開都要多花十幾到幾十毫秒準備。開機後閒著時先在底下各排一次，之後打開就不會頓。
    async Task WarmUp()
    {
        bool Free() => look == Look.Compact && enabled && !MouseOver && pop == null && guide < 0 && warm == null && !typing && games.Current == null; if (!Free()) return; var (was, seen) = (tab, lastIn.ToArray()); warmBack = was;
        foreach (var t in new[] { Tab.System, Tab.Net, Tab.Clip, Tab.Today, Tab.Note, Tab.Shelf, Tab.Music, Tab.Timer, Tab.Game, Tab.Record, Tab.Notice, Tab.Download, Tab.Control })
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); if (!Free() || warmBack == null) break;
            Select(t); RefreshPage(); Full.IsHitTestVisible = false; Full.Height = Math.Max(0, PageHeight() - 2); Full.BeginAnimation(OpacityProperty, null); Full.Opacity = .004; shown.Add(Full); Full.Visibility = Visibility.Visible; UpdateLayout(); await Task.Delay(40);
            if (look != Look.Compact || warm != null) break; shown.Remove(Full); Full.Opacity = 0; Full.Visibility = Visibility.Collapsed; // 使用者剛好打開了就讓給他
        }
        bool taken = warmBack == null; warmBack = null; var now = tab; lastIn.Clear(); foreach (var (g, t) in seen) lastIn[g] = t; if (taken) lastIn[GroupOf(now)] = now; else if (look == Look.Compact) Select(was); else tab = was;
    }
    Tab? warmBack;
    bool warmTest;

    void TryClose()
    {
        if (look != Look.Full || MouseOver || Full.IsMouseCaptured || Mouse.Captured is SlideBar || guide >= 0 && guide != 1 || tab == Tab.Phone && phone.Running && !phone.Seen && DateTime.Now < phoneHold || typing || picking || asking != null || dragOut || DateTime.Now < dragOver || DateTime.Now < keepUntil) return;
        guideLeft = true; Settle(); NextPop();
    }

    void Select(Tab t)
    {
        if (t == Tab.Remind) t = Tab.Today; // 舊版的提醒頁已經併進來
        tab = t; var mine = GroupOf(t); lastIn[mine] = t;
        foreach (var x in tabs) pages[x.Id].Visibility = x.Id == t ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (g, b) in tabButtons) { bool on = g == mine; b.Foreground = on ? Tint(g.Color) : Paint.Dim; b.Background = on ? (Brush)FindResource("Card") : Brushes.Transparent; }
        SubTabs.Children.Clear(); var inside = mine.Pages.Where(p => p == t || !cfg.HiddenTabs.Contains(p)).ToList(); SubTabs.Visibility = inside.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (inside.Count > 1) foreach (var p in inside) SubTabs.Children.Add(Chip(tabs.First(x => x.Id == p).Name, () => Select(p), p == t));
        if (typing) StopTyping(); sys.WatchRouter = t == Tab.Net; ForgetEnd(); if (t == Tab.Phone) FillPhone(); if (t == Tab.Note) { noteSay = ""; noteGone = null; FillNotes(); } if (t == Tab.Mixer) ReadMixer(); if (t == Tab.Net) FillNet(); if (t == Tab.Record) FillRecord(); if (t == Tab.Search) { _ = search.Warm(); Find(); }
        if (t == Tab.Music) FillSources(); if (t == Tab.Songs) OpenSongs(); if (t == Tab.Notice) FillNotices(); if (t == Tab.Clip) FillClips(); if (t == Tab.Download) FillDownloads(); if (t == Tab.Today) { FillTodos(); DrawComposer(); } if (t == Tab.Shelf) { toolStep = ""; FillShelf(); } if (t == Tab.Procs) StartProcs(); if (t == Tab.Control) ReadControls(); if (t is Tab.Timer or Tab.Game) RefreshPage();
        if (look == Look.Full) { RefreshPage(); Show(Look.Full); }
    }

    void Push(Pop p)
    {
        // 警告和提醒不能漏掉：正在打字、上一個還沒消失、或動態島被關掉時先排隊
        if (p.Alert) { Ring(p.Sound); if (urgent.Count < 10) urgent.Enqueue(p); if (enabled && guide < 0 && !typing && !dragOut && pop?.Alert != true) { pops.Clear(); popTimer.Stop(); ShowPop(urgent.Dequeue()); } return; }
        if ((Focusing || Quiet) && !p.Mine) { if (p.Tab == Tab.Notice) { if (Focusing) held++; if (Quiet) sceneHeld++; } return; } // 專注和安靜的情境時，一般的先收著
        if (!enabled || guide >= 0 || look is Look.Full or Look.Hidden) return;
        if (pops.Count < 4) { pops.Enqueue(p); Ring(p.Sound, false); } NextPop();
    }
    void NextPop()
    {
        if (pop != null || !enabled || guide >= 0 || typing || look is Look.Full or Look.Banner) return;
        if (urgent.TryDequeue(out var u)) ShowPop(u); else if (look != Look.Hidden && pops.TryDequeue(out var p)) ShowPop(p);
    }
    void ShowPop(Pop p)
    {
        pop = p; BIcon.Text = p.Icon; BBadge.Background = p.Alert || p.Do != null ? Paint.Now(p.Color) : Tint(p.Color); BIcon.Foreground = Paint.Over(BBadge.Background); BTitle.Text = OneLine(p.Title); BText.Text = OneLine(p.Text);
        Island.BorderBrush = p.Alert ? p.Color : Paint.Edge;
        Show(Look.Banner); PopEffect(p.Color); popTimer.Interval = TimeSpan.FromSeconds(p.Seconds); popTimer.Start();
    }

    // ───────── 每秒更新 ─────────
    string? realPop; bool away;
    void Tick()
    {
        ticks++; if (Calm.Locked) Slow();
        if (ticks % 4 == 0 && !Calm.Locked) Native.SetWindowPos(hwnd, -1, 0, 0, 0, 0, 0x13); // 別的置頂視窗可能蓋過來
        if (look == Look.Full) TryClose();
        if (demo) realPop ??= sys.GpuTemp >= cfg.GpuWarnTemp ? $"顯示卡 {sys.GpuTemp:0}°C" : null; // 測試時真的警告不能插進來，不然結果會跟著電腦當下的狀況變
        else if (sys.GpuTemp >= cfg.GpuWarnTemp && !hot) { hot = true; Push(new("\uE7BA", $"顯示卡 {sys.GpuTemp:0}°C，太燙了", "降低畫質或墊高筆電讓它喘口氣", Paint.Red, 6, true, Tab.System, Sound: SoundOf("Warn"))); }
        else if (sys.GpuTemp >= 0 && sys.GpuTemp < cfg.GpuWarnTemp - 6) hot = false;
        if (timer.Finished()) TimerDone();
        net.Host = cfg.PingHost; phone.Expire(); Nag(); Remind(); Playing(); Count(); if (!demo) { Power(); Watch(); } if (!Calm.Locked) Refresh();
    }

    void Refresh() { if (look is Look.Compact or Look.Mini) { var w = compactWidth; RefreshCompact(); if (w != compactWidth) Show(look); } else if (look == Look.Full && !Moving) RefreshPage(); }

    double compactWidth = 190, idleWidth = 0;
    void RefreshCompact()
    {
        if (look != Look.Banner && pop == null && Island.BorderBrush != Paint.Edge) Island.BorderBrush = Paint.Edge; // 沒變就不要重設，不然每秒都會重畫整個視窗
        string icon, text, right; Brush color; bool music = false, bare = false; double width;
        var g = games.Current; var d = downloads.Items.FirstOrDefault();
        string temp = sys.GpuTemp >= 0 ? $"{sys.GpuTemp:0}°" : "", rate = g != null && fps.Get(GamePid(g)) is > 0 and var f ? $"{f} FPS" : "";
        if (rec.Running || rec.Saving) (icon, text, right, color, width) = ("\uE7C8", rec.Saving ? "存檔中…" : rec.Preparing ? "準備中…" : "錄影中", rec.Saving || rec.Preparing ? "" : Clock(rec.Elapsed), Paint.Red, 180);
        else if (phone.Busy > 0) (icon, text, right, color, width) = ("\uE8EA", phone.Now, "", Paint.Green, 260);
        else if (look == Look.Mini && timer.Active) (icon, text, right, color, width) = ("\uE916", Clock(timer.Remaining), Join(rate, temp), Paint.Red, 190);
        else if (look == Look.Mini)
            (icon, text, right, color, width) = ("\uE7FC", g != null ? Clock(DateTime.Now - g.Since) : DateTime.Now.ToString("HH:mm"), Join(rate, temp, sys.PingMs >= 0 ? $"{sys.PingMs}ms" : ""), Paint.Orange, rate == "" ? 190 : 240);
        else if (timer.Active) (icon, text, right, color, width) = (timer.Paused ? "\uE769" : "\uE916", timer.Label, Clock(timer.Remaining), Paint.Red, 210);
        else if (media.Current is { Playing: true } m) { (icon, text, right, color, width) = ("\uE8D6", OneLine(m.Title), "", Paint.Pink, 250); music = true; }
        else if (d != null) (icon, text, right, color, width) = ("\uE896", d.Name, d.Percent >= 0 ? $"約 {d.Percent:0}%" : Speed(d.Bps), Paint.Green, 270);
        else if (g != null) (icon, text, right, color, width) = ("\uE7FC", g.Name, Join(rate, Clock(DateTime.Now - g.Since)), Paint.Orange, 270);
        else
        {
            var parts = cfg.PillCustom ? PillParts(cfg.PillText) : cfg.IdleItems.Select(Idle).Where(s => s != "").ToList(); if (parts.Count == 0) parts.Add(Idle("Time")); var scene = SceneNow; if (scene != null) parts.Insert(0, Cut(scene.Name, 8));
            (icon, text, right, color) = (scene?.Icon ?? (cfg.PillIcon is "" or "none" ? "\uE9D9" : cfg.PillIcon), parts[0], Join(parts.Skip(1).ToArray()), scene != null ? Paint.Purple : Paint.Cyan);
            // 數字每秒都在變，寬度差很多才跟著改，不然膠囊會一直抖
            bare = cfg.PillIcon == "none" && scene == null; double need = (bare ? 40 : 66) + Paint.Text(text, 12.5, Paint.Ink, this).Width + (right == "" ? 0 : Paint.Text(right, 12, Paint.Ink, this).Width + 14);
            width = idleWidth = need > idleWidth || idleWidth - need > 30 ? Math.Clamp(Math.Ceiling(need / 10) * 10, 100, 470) : idleWidth;
        }

        CLeft.Visibility = bare ? Visibility.Collapsed : Visibility.Visible; CIcon.Text = icon; CIcon.Foreground = rec.Running ? Paint.Red : Tint(color); CText.Text = text; CRight.Text = right; compactWidth = width;
        bool cover = music && Cover() != null; CCover.Visibility = cover ? Visibility.Visible : Visibility.Collapsed; CIcon.Visibility = cover ? Visibility.Collapsed : Visibility.Visible;
        CBars.Visibility = music ? Visibility.Visible : Visibility.Collapsed; CRight.Visibility = music ? Visibility.Collapsed : Visibility.Visible;
        if (music && look == Look.Compact) bars.Start(); else bars.Stop();
    }

    uint GamePid(Game g) => g.Pid != 0 ? g.Pid : games.ForegroundPid;

    ImageBrush? Cover()
    {
        var c = media.Current?.Cover;
        if (!ReferenceEquals(c, shownCover))
        {
            shownCover = c; MCover.Background = (Brush)FindResource("Card"); CCover.Background = null; MNote.Visibility = Visibility.Visible;
            if (c != null) try
                {
                    var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 260; b.StreamSource = new MemoryStream(c); b.EndInit(); b.Freeze();
                    MCover.Background = CCover.Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill }; MNote.Visibility = Visibility.Collapsed;
                }
                catch (Exception e) { Log.Write("封面圖", e); }
        }
        return CCover.Background as ImageBrush;
    }

    void RefreshPage()
    {
        switch (tab)
        {
            case Tab.System:
                static Brush Heat(double v, Brush ok) => v >= 90 ? Paint.Red : v >= 75 ? Paint.Orange : ok;
                RCpu.Set(sys.Cpu, $"{sys.Cpu:0}%", Heat(sys.Cpu, Paint.Cyan));
                RGpu.Set(sys.Gpu, sys.Gpu < 0 ? "—" : $"{sys.Gpu:0}%", Heat(sys.Gpu, Paint.Green));
                RRam.Set(sys.Ram, $"{sys.Ram:0}%", Heat(sys.Ram, Paint.Purple)); RRam.ToolTip = $"{sys.RamUsedGb:0.0} / {sys.RamTotalGb:0.0} GB";
                RTemp.Set(sys.GpuTemp, sys.GpuTemp >= 0 ? $"{sys.GpuTemp:0}°" : sys.GpuAsleep ? "休眠" : "—", sys.GpuTemp >= cfg.GpuWarnTemp ? Paint.Red : sys.GpuTemp >= 75 ? Paint.Orange : Paint.Yellow);
                NPing.Text = !sys.HasPing ? "測量中…" : sys.PingMs >= 0 ? $"Ping {sys.PingMs} ms" : "連不上網路"; NLoss.Text = $"掉包 {sys.LossPercent:0}%";
                NBars.Set(sys.PingHistory); NDown.Text = "↓ " + Speed(sys.DownBps); NUp.Text = "↑ " + Speed(sys.UpBps); break;
            case Tab.Music:
                var m = media.Current; MBox.Visibility = m == null ? Visibility.Collapsed : Visibility.Visible; MEmpty.Visibility = m == null ? Visibility.Visible : Visibility.Collapsed; if (m == null) break;
                bool moving = Mouse.Captured == MSeek; Cover(); MTitle.Text = OneLine(m.Title); MTitle.ToolTip = m.Title; MArtist.Text = OneLine(m.Artist); MPlay.Content = m.Playing ? "\uE769" : "\uE768"; MPlay.ToolTip = m.Playing ? "暫停" : "播放";
                bool known = m.Length > TimeSpan.Zero; MTime.Visibility = known ? Visibility.Visible : Visibility.Hidden;
                if (known && !moving) { MPos.Text = Clock(m.Now); MLen.Text = Clock(m.Length); MSeek.Max = Math.Max(1, m.Length.TotalSeconds); MSeek.Value = m.Now.TotalSeconds; MSeek.IsHitTestVisible = m.CanSeek; }
                break;
            case Tab.Download: FillDownloads(); Refit(); break;
            case Tab.Control: if (ticks % 2 == 0) ReadControls(); break;
            case Tab.Mixer: if (ticks % 2 == 0) ReadMixer(); break;
            case Tab.Net: RefreshNet(); break;
            case Tab.Record: RefreshRecord(); break;
            case Tab.Timer: RefreshTimer(); break;
            case Tab.Today: RefreshToday(); if (ticks % 20 == 0) FillTodos(); break;
            case Tab.Procs: if (ticks % 2 == 0) StartProcs(); break;
            case Tab.Game:
                var g = games.Current; GName.Text = g?.Name ?? "現在沒有在玩遊戲";
                int r = g == null ? -1 : fps.Get(GamePid(g));
                GInfo.Text = g == null ? "開 Steam 遊戲、Minecraft 或全螢幕遊戲時會自動計時" : Join("已玩 " + Clock(DateTime.Now - g.Since), r > 0 ? $"{r} FPS" : fps.Running ? "等待畫面…" : "", guard.Now is { } h ? $"{h.HalfHearts / 2.0:0.#} 顆心" : "");
                FillPlayStats(); GFps.Content = fps.Running ? "關閉 FPS" : "開啟 FPS"; GFps.ToolTip = "Windows 只讓系統管理員量 FPS，按下會跳出權限詢問"; break;
        }
    }

    // ───────── 清單 ─────────
    TextBlock Txt(string s, double size = 13, Brush? b = null, bool bold = false) => new() { Text = s, FontSize = size, Foreground = b ?? Paint.Ink, FontWeight = bold ? FontWeights.SemiBold : Paint.Weight, TextTrimming = TextTrimming.CharacterEllipsis };
    Border Card(UIElement child, double top = 0) => new() { Background = (Brush)FindResource("Card"), CornerRadius = Paint.R(12), Padding = new(12, 8, 12, 8), Margin = new(0, top, 6, 6), Child = child };
    static void Empty(Panel p, string s) => p.Children.Add(new TextBlock { Text = s, Foreground = Paint.Dim, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new(20, 40, 20, 0) });

    void FillNotices()
    {
        LNotice.Children.Clear();
        if (notices.Status != "") { Empty(LNotice, notices.Status); return; }
        if (notices.Items.Count == 0) { Empty(LNotice, "沒有新通知"); return; }
        foreach (var n in notices.Items.Take(20))
        {
            var x = new Button { Style = (Style)FindResource("IconBtn"), Content = "\uE711", FontSize = 11, Width = 28, Height = 28, Foreground = Paint.Dim, ToolTip = "清掉這則" }; x.Click += (_, _) => notices.Dismiss(n.Id);
            var p = new DockPanel(); DockPanel.SetDock(x, Dock.Right); p.Children.Add(x);
            if (n.App != "")
            {
                bool off = cfg.MutedApps.Contains(n.App);
                var q = new Button { Style = (Style)FindResource("IconBtn"), Content = off ? "\uE7ED" : "\uEA8F", FontSize = 12, Width = 28, Height = 28, Foreground = off ? Paint.Red : Paint.Dim, ToolTip = off ? $"{n.App} 不會跳出來，按一下恢復" : $"不要再跳出 {n.App} 的通知" };
                q.Click += (_, _) => { if (!cfg.MutedApps.Remove(n.App)) cfg.MutedApps.Add(n.App); cfg.Save(); FillNotices(); SettingsChanged?.Invoke(); };
                DockPanel.SetDock(q, Dock.Right); p.Children.Add(q);
            }
            var s = new StackPanel(); s.Children.Add(Txt(Join(n.App, n.At.LocalDateTime.ToString("HH:mm")), 11.5, Paint.Dim)); s.Children.Add(Txt(OneLine(n.Title), 13, null, true));
            if (n.Body != "") s.Children.Add(new TextBlock { Text = OneLine(n.Body), FontSize = 12, Foreground = Paint.Dim, TextWrapping = TextWrapping.Wrap, MaxHeight = 34, TextTrimming = TextTrimming.CharacterEllipsis });
            p.Children.Add(s); LNotice.Children.Add(Card(p));
        }
    }

    void FillDownloads()
    {
        LDown.Children.Clear();
        foreach (var d in downloads.Items)
        {
            var s = new StackPanel(); s.Children.Add(Txt(d.Name, 13, null, true));
            s.Children.Add(Txt(Join(d.Source, d.Total > 0 ? $"約 {Size(d.Done)} / {Size(d.Total)}" : $"已下載 {Size(d.Done)}", Speed(d.Bps)), 12, Paint.Dim));
            if (d.Percent >= 0) s.Children.Add(new Border { Height = 5, CornerRadius = new(2.5), Background = Paint.Track, Margin = new(0, 6, 0, 2), Child = new Border { CornerRadius = new(2.5), Background = Paint.Green, HorizontalAlignment = HorizontalAlignment.Left, Width = 430 * d.Percent / 100 } });
            LDown.Children.Add(Card(s));
        }
        lock (downloads.Finished) foreach (var (name, src, at) in downloads.Finished)
            {
                var p = new DockPanel(); var i = new TextBlock { Text = "\uE73E", FontFamily = (FontFamily)FindResource("Ico"), Foreground = Paint.Green, Margin = new(0, 2, 10, 0) }; p.Children.Add(i);
                var t = Txt($"{src} {at:HH:mm}", 12, Paint.Dim); DockPanel.SetDock(t, Dock.Right); t.Margin = new(10, 0, 0, 0); p.Children.Add(t); p.Children.Add(Txt(name)); LDown.Children.Add(Card(p));
            }
        if (LDown.Children.Count == 0) Empty(LDown, "沒有正在下載的東西\n瀏覽器和 Steam 開始下載時會自動出現");
    }

    internal void TogglePin(string s) { if (!cfg.Pins.Remove(s)) cfg.Pins.Insert(0, s); if (cfg.Pins.Count > 50) cfg.Pins.RemoveAt(50); cfg.Save(); FillClips(); Refit(); }
    /// 釘選的在最上面，會存檔；其他的只在記憶體裡。
    void FillClips()
    {
        LClip.Children.Clear(); KClear.Visibility = clips.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed; var q = KInput.Text.Trim(); bool Fits(string? s) => q == "" || s != null && s.Contains(q, StringComparison.OrdinalIgnoreCase);
        var all = cfg.Pins.Select(p => (Clip: new Clip(p, null, default), Pin: true)).Concat(clips.Items.Where(c => c.Text == null || !cfg.Pins.Contains(c.Text)).Select(c => (Clip: c, Pin: false))).Where(x => Fits(x.Clip.Text)).ToList();
        if (all.Count == 0) { Empty(LClip, q != "" ? "沒有找到" : cfg.WatchClipboard ? "複製文字或圖片後會出現在這裡" : "剪貼簿記錄已關閉，可以從右下角圖示打開"); return; }
        foreach (var (c, pin) in all)
        {
            var row = new DockPanel(); var color = c.Text != null ? ClipKind.ColorOf(c.Text) : null;
            if (c.Text != null)
            {
                var x = Tiny(pin ? "\uE77A" : "\uE718", pin ? "取消釘選" : "釘選，關掉程式也會留著", () => TogglePin(c.Text)); if (pin) x.Foreground = Paint.Yellow; DockPanel.SetDock(x, Dock.Right); row.Children.Add(x);
                if (ClipAction(c.Text) is { } act) { var a = Chip(act.Name, act.Go); a.Background = (Brush)FindResource("CardHot"); a.VerticalAlignment = VerticalAlignment.Center; a.Margin = new(8, 0, 2, 0); DockPanel.SetDock(a, Dock.Right); row.Children.Add(a); }
            }
            else if (c.Image is { } im) { var x = Tiny("\uE840", "釘在螢幕上", () => { Stick(im); keepUntil = default; TryClose(); }); DockPanel.SetDock(x, Dock.Right); row.Children.Add(x); }
            if (color is { } k) row.Children.Add(new Border { Width = 24, Height = 24, CornerRadius = new(7), Background = new SolidColorBrush(k), BorderBrush = Paint.Track, BorderThickness = new(1), Margin = new(0, 0, 10, 0) });
            row.Children.Add(c.Image != null ? new Image { Source = c.Image, MaxHeight = 64, HorizontalAlignment = HorizontalAlignment.Left }
                : new TextBlock { Text = color is { } v ? $"{c.Text!.Trim()}　{(c.Text.Trim().StartsWith('#') ? ClipKind.Rgb(v) : ClipKind.Hex(v))}" : c.Text!.Length > 300 ? c.Text[..300] : c.Text, FontSize = 12.5, Foreground = Paint.Ink, TextWrapping = TextWrapping.Wrap, MaxHeight = 36, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = (Style)FindResource("Btn"), Background = (Brush)FindResource("Card"), Padding = new(12, 6, 6, 6), Margin = new(0, 0, 6, 6), MinHeight = 40, Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            b.Click += (_, e) => { if (e.OriginalSource == b && clips.CopyBack(c)) b.Background = Paint.Soft(Paint.Green); };
            LClip.Children.Add(b);
        }
    }

    void LoadRecent() => Task.Run(() => Steam.Recent(3)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
    {
        if (t.IsFaulted) { Log.Write("最近遊戲", t.Exception); return; }
        recent = t.Result; LGame.Children.Clear();
        foreach (var g in recent)
        {
            var s = new StackPanel { Width = 136 }; var art = new Border { Height = 64, CornerRadius = new(10), Background = (Brush)FindResource("Card") };
            if (g.Art != null) try { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 280; b.UriSource = new(g.Art); b.EndInit(); b.Freeze(); art.Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill }; } catch { }
            s.Children.Add(art); var n = Txt(g.Name, 12); n.Margin = new(2, 5, 0, 0); s.Children.Add(n);
            var btn = new Button { Style = (Style)FindResource("Btn"), Content = s, ToolTip = "啟動 " + g.Name, Padding = new(3) };
            btn.Click += (_, _) => { try { Process.Start(new ProcessStartInfo($"steam://rungameid/{g.Id}") { UseShellExecute = true }); } catch (Exception e) { Log.Write("啟動遊戲", e); } };
            LGame.Children.Add(btn);
        }
        GRecent.Visibility = LGame.Visibility = recent.Count == 0 ? Visibility.Collapsed : Visibility.Visible; // 沒裝 Steam 就整段不顯示
    }));

    // ───────── AI ─────────
    internal void VoiceIcon() { AVoice.Content = cfg.SpeakAnswers ? "\uE767" : "\uE74F"; AVoice.Foreground = cfg.SpeakAnswers ? Paint.Purple : Paint.Dim; }

    void StartTyping(TextBox box)
    {
        if (demo) return; if (typing) { box.Focus(); return; }
        before = Native.GetForegroundWindow(); typing = true;
        SetEx(Native.WS_EX_NOACTIVATE, false); Activate(); box.Focus(); Keyboard.Focus(box);
    }
    void StopTyping()
    {
        if (!typing) return; typing = false;
        bool mine = Native.GetForegroundWindow() == hwnd; SetEx(Native.WS_EX_NOACTIVATE, true);
        if (mine && before != 0) Native.SetForegroundWindow(before); // 把焦點還給原本的視窗
    }

    TextBlock Bubble(string s, bool me)
    {
        var t = new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20, Foreground = Paint.Ink };
        LAi.Children.Add(new Border { Child = t, Background = me ? Paint.Soft(Paint.Purple) : (Brush)FindResource("Card"), CornerRadius = Paint.R(14), Padding = new(12, 7, 12, 7), MaxWidth = 370, Margin = new(0, 0, 6, 8), HorizontalAlignment = me ? HorizontalAlignment.Right : HorizontalAlignment.Left });
        if (LAi.Children.Count > 40) LAi.Children.RemoveAt(0);
        AScroll.ScrollToEnd(); return t;
    }

    void Ask() { var q = AInput.Text.Trim(); if (q == "" || asking != null) return; AInput.Clear(); Ask(q, q, null); }

    /// 畫面上顯示 q，實際送出 send；role 是翻譯、解釋用的指令。
    async void Ask(string q, string send, string? role)
    {
        if (asking != null) return;
        ai.Hush(); Bubble(q, true); var a = Bubble("想一下…", false); answered = false;
        using var cts = asking = new(); ASend.Content = "\uE71A"; ASend.ToolTip = "停止";
        try
        {
            await foreach (var piece in ai.Ask(send, State(), games.Current != null, cts.Token, role)) { if (!answered) { a.Text = ""; answered = true; } a.Text += piece; AScroll.ScrollToEnd(); }
            a.Text = System.Text.RegularExpressions.Regex.Replace(a.Text, @"\\[()\[\]]", ""); // 有些模型硬要寫 LaTeX 括號
            if (!answered) a.Text = "（沒有回答，再問一次看看）"; else if (cfg.SpeakAnswers) _ = ai.Speak(a.Text);
        }
        catch (OperationCanceledException) { if (!answered) a.Text = "已停止"; }
        catch (InvalidOperationException e) { a.Text = e.Message; }
        catch (Exception e) { a.Text = "問 AI 時出錯了：" + e.Message; Log.Write("AI", e); }
        finally { asking = null; ASend.Content = "\uE724"; ASend.ToolTip = "送出"; }
    }

    string State() => string.Join("；", new[]
    {
        $"現在時間 {DateTime.Now:yyyy-MM-dd HH:mm}", $"CPU {sys.Cpu:0}%", $"記憶體 {sys.RamUsedGb:0.0}/{sys.RamTotalGb:0.0}GB", sys.Gpu >= 0 ? $"GPU {sys.Gpu:0}%" : "", sys.GpuTemp >= 0 ? $"GPU 溫度 {sys.GpuTemp:0} 度" : "",
        weather.Now is { } w ? $"{w.Place} 天氣 {w.Text} {w.Temp:0} 度，降雨機率 {w.Rain}%" : "", cfg.Todos.Any(d => !d.Done) ? "待辦：" + string.Join("、", cfg.Todos.Where(d => !d.Done).Take(8).Select(d => d.Text)) : "",
        sys.PingMs >= 0 ? $"Ping {sys.PingMs}ms、掉包 {sys.LossPercent:0}%" : "", games.Current is { } g ? $"正在玩 {g.Name}，已玩 {Span(DateTime.Now - g.Since)}" : "", media.Current is { Playing: true } m ? $"正在播放 {m.Title}／{m.Artist}" : ""
    }.Where(s => s != ""));

    // ───────── 文字格式 ─────────
    static string Join(params string[] p) => string.Join("  ·  ", p.Where(s => s != ""));
    static string OneLine(string s) => s.Replace('\r', ' ').Replace('\n', ' ').Trim();
    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    static string Span(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} 小時 {t.Minutes} 分" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} 分鐘" : "不到 1 分鐘";
    static string Size(double b) => b >= 1e9 ? $"{b / 1e9:0.00} GB" : b >= 1e6 ? $"{b / 1e6:0.0} MB" : $"{b / 1e3:0} KB";
    static string Speed(double b) => Size(b) + "/s";

    // ───────── 開發用：用假資料把每一頁拍成圖 ─────────
    public async Task TakeShots(string dir)
    {
        if (Environment.GetEnvironmentVariable("DI_SMOOTH") == "1") { await MeasureSmooth(dir); return; }
        void Save(string name)
        {
            UpdateLayout(); var dpi = 2.0; var rt = new RenderTargetBitmap((int)(ActualWidth * dpi), (int)(ActualHeight * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32); rt.Render((Visual)Content);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rt)); using var f = File.Create(Path.Combine(dir, name + ".png")); enc.Save(f);
        }
        Directory.CreateDirectory(dir); if (Environment.GetEnvironmentVariable("DI_PART") == "pin") { await Task.Delay(1500); File.WriteAllText(Path.Combine(dir, "poke.txt"), await PokePin(dir) + "\n"); return; } if (Environment.GetEnvironmentVariable("DI_PART") == "song") { await Task.Delay(1500); await ShotsSongs(Save); string s; try { s = await PokeSongs(); } catch (Exception e) { s = "失敗 " + e; } File.WriteAllText(Path.Combine(dir, "poke.txt"), s + "\n"); return; } if (Environment.GetEnvironmentVariable("DI_PART") == "film") { await Task.Delay(3000); await Film(dir); return; } if (Environment.GetEnvironmentVariable("DI_PART") == "ctl") { await Task.Delay(1500); await ShotsControl(Save, dir); return; } if (Environment.GetEnvironmentVariable("DI_PART") == "style") { await Task.Delay(1500); await ShotsStyle(Save, dir); return; }
        if (Environment.GetEnvironmentVariable("DI_PART") == "set") { cfg.IdleItems = ["Time", "Weather", "Cpu"]; await Task.Delay(500); OpenSettings(); await settings!.Shots(dir); return; }
        await Task.Delay(4000);
        Save("compact");
        media.Current = new("測試歌曲 名稱有點長的那種 Night Drive", "某位歌手", true, null, TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(214), DateTimeOffset.Now);
        Refresh(); await Task.Delay(600); Save("compact-music"); 
        ShowPop(new("\uEB52", "血量危險！", "剩 2.5 顆心，先撤退、吃東西", Paint.Red, 30, true, Tab.Game)); await Task.Delay(700); Save("alert");
        notices.Status = ""; notices.Items = [new(1, "Discord", "小明", "今天晚上要不要一起玩？我這邊大概九點有空，記得帶耳機", DateTimeOffset.Now), new(2, "Steam", "好友上線", "", DateTimeOffset.Now)];
        downloads.Items = [new("a", "Poly Bridge 3", "Steam", 412_000_000, 789_742_704, 9_400_000), new("b", "瀏覽器下載中的檔案", "瀏覽器", 52_000_000, 0, 3_100_000)]; downloads.Finished.Add(("作業08.zip", "瀏覽器", DateTime.Now));
        clips.Items.Add(new("https://example.com/一段複製的網址", null, DateTime.Now)); clips.Items.Add(new("第二段文字，比較長一點，看看換行之後會不會被切掉或跑版，還有英文 mixed with English words 混在一起的時候。再多寫一點點讓它超過兩行，確認最後會變成刪節號。", null, DateTime.Now));
        cfg.Todos = [new() { Text = "交作業 09" }, new() { Text = "買牛奶", Done = true }, new() { Text = "這是一個寫得很長很長的待辦事項，用來確認超過一行時會不會跑版或把按鈕擠出去畫面外面" }]; cfg.City = "x"; weather.Now = new("臺北市", 18.6, 61, 21, 16, 70);
        cfg.Shortcuts = [new() { Name = "記事本", Target = @"C:\Windows\notepad.exe" }, new() { Name = "學校網站", Target = "https://example.com" }]; FillShortcuts();
        cfg.Reminders = [new() { Text = "交影像處理作業", At = DateTime.Now.AddDays(3).AddHours(5), Early = 60 }, new() { Text = "影像處理課", At = DateTime.Now.AddHours(20), Repeat = Repeat.Weekly }, new() { Text = "關火", At = DateTime.Now.AddMinutes(-2), Done = true }];
        cfg.Shelf = [Environment.ProcessPath!, @"C:\Windows\notepad.exe", @"C:\Windows", @"C:\Windows\Web\Wallpaper\Windows\img0.jpg", @"C:\Windows\win.ini"]; blue.Items = [new("", "soundcore V20i", true, 70), new("", "無線滑鼠", false, -1)]; FillBlue();
        Bubble("我的顯卡現在會太熱嗎？", true); Bubble("現在 49 度，很正常。超過 85 度我會主動提醒你。", false); ShowSnip("Image segmentation is the process of partitioning a digital image into multiple regions."); stats.Fake();
        bool pics = Environment.GetEnvironmentVariable("DI_PART") != "test"; if (pics) { await ShotsLink(Save); await ShotsScene(Save, dir); } FakePlus(); if (pics) foreach (var t in tabs) { if (t.Id == Tab.Timer) { Open(t.Id); await Task.Delay(700); Save("tab-Timer-idle"); timer.Start("番茄鐘", TimeSpan.FromMinutes(25)); }
            Open(t.Id); keepUntil = DateTime.Now.AddMinutes(1); await Task.Delay(t.Id == Tab.Procs ? 4500 : 900); Refresh(); await Task.Delay(100); Save("tab-" + t.Id); }
        Settle(); await Task.Delay(600); Save("compact-timer");
        if (pics) await ShotsPlus(Save); timer.Stop(); media.Current = null; downloads.Items = []; cfg.IdleItems = ["Time", "Weather", "Cpu", "Ram", "Net", "Battery"]; cfg.Accent = "#FF6B9E"; cfg.Background = "#1B1030"; ApplySettings(); await Task.Delay(700); Save("compact-custom");
        int[] fake = new int[600 * 400]; for (int i = 0; i < fake.Length; i++) fake[i] = (i % 600 * 255 / 600) << 16 | (i / 600 * 255 / 400) << 8 | 160; var sn = new SnipWindow(fake, 600, 400).Preview(new Rect(300, 200, 500, 240));
        using (var f = File.Create(Path.Combine(dir, "snip.png"))) { var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(sn)); enc.Save(f); }
        OpenSettings(); File.WriteAllText(Path.Combine(dir, "place.txt"), $"島中心 {Left + Width / 2:0} 半寬 240，設定視窗 {settings!.Left:0},{settings.Top:0} 寬 {settings.Width:0}，螢幕 {SystemParameters.WorkArea.Width:0}x{SystemParameters.WorkArea.Height:0}"); await settings!.Shots(dir);
    }
}
