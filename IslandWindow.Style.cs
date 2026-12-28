using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 風格：顏色、底圖、形狀、字型和動畫。
public partial class IslandWindow
{
    SolidColorBrush? accent;
    Brush Tint(Brush own) => accent ?? Paint.Now(own);
    double Px => VisualTreeHelper.GetDpi(this).DpiScaleX * cfg.Scale / 100;
    /// 動畫時間，照設定的速度。
    TimeSpan Pace(double ms) => TimeSpan.FromMilliseconds(ms * 100 / Math.Clamp(cfg.Speed, 50, 200));

    void Theme()
    {
        var s = Shade.Make(cfg, Px); var map = Paint.Use(s, cfg); var was = accent; if (accent?.Color != s.Accent) { accent = null; if (s.Accent is { } c) { accent = new(c); accent.Freeze(); } if (was != null && accent != null) map[was] = accent; }
        Island.Background = s.Back; if (pop?.Alert != true) Island.BorderBrush = Paint.Edge; Island.BorderThickness = new(cfg.EdgeWidth); Glow.Dress(cfg, s.Glow); Shape(); rush = Math.Clamp(cfg.Speed, 50, 200) / 100; still.Interval = Pace(360) + TimeSpan.FromMilliseconds(120);
        FontWeight = Paint.Weight; if (map.Count > 0) { Paint.Repaint(this, map); idleWidth = 0; } settings?.Dress(map);
        MSeek.Color = Tint(Paint.Pink); MSeek.InvalidateVisual(); VBar.Color = Tint(Paint.Green); LBar.Color = Tint(Paint.Yellow); VBar.InvalidateVisual(); XBar.Color = VBar.Color; XBar.InvalidateVisual(); mix.Clear(); LBar.InvalidateVisual();
    }
    protected override void OnDpiChanged(DpiScale was, DpiScale now) { base.OnDpiChanged(was, now); Theme(); }

    /// 換成另一種風格。套用後存檔，設定視窗也一起更新。
    internal void UseStyle(IslandStyle s) { var to = s.Copy(); to.Clean(); to.CopyTo(cfg); ApplySettings(); cfg.Save(); SettingsChanged?.Invoke(); }
    /// 自己存的排前面，同名時用自己的。
    internal IslandStyle? StyleNamed(string name) => cfg.Styles.Concat(IslandStyle.Ready).FirstOrDefault(s => s.StyleName == name);
    /// 還有誰在用的底圖要留著。
    internal void TidyPictures() { var used = cfg.Styles.Append(cfg).Select(s => s.Picture).Where(p => p != "").ToList(); _ = Task.Run(() => { try { Pictures.Tidy(used); } catch (Exception e) { Log.Write("整理底圖", e); } }); }

    /// 跳通知時的小動作。
    void PopEffect(Brush color)
    {
        if (cfg.PopMove == PopMove.Flash && color is SolidColorBrush c)
        {
            var b = new SolidColorBrush(c.Color); Island.BorderBrush = b; var edge = Island.BorderBrush; var a = new ColorAnimation(((SolidColorBrush)Paint.Edge).Color, Pace(240)) { AutoReverse = true, RepeatBehavior = new(3) };
            a.Completed += (_, _) => { if (ReferenceEquals(Island.BorderBrush, edge)) Island.BorderBrush = pop?.Alert == true ? pop.Color : Paint.Edge; }; b.BeginAnimation(SolidColorBrush.ColorProperty, a);
        }
        else if (cfg.PopMove == PopMove.Shake)
        {
            if (Root.RenderTransform is not TranslateTransform { IsFrozen: false } t) Root.RenderTransform = t = new TranslateTransform(); var k = new DoubleAnimationUsingKeyFrames { BeginTime = Pace(200), FillBehavior = FillBehavior.Stop }; double at = 0;
            foreach (var x in new[] { -9.0, 8, -6, 5, -3, 0 }) k.KeyFrames.Add(new EasingDoubleKeyFrame(x, KeyTime.FromTimeSpan(Pace(at += 62)), new SineEase { EasingMode = EasingMode.EaseInOut })); t.BeginAnimation(TranslateTransform.XProperty, k);
        }
    }
}

/// 開發用：每種風格各拍幾頁。
public partial class IslandWindow
{
    async Task ShotsStyle(Action<string> save, string dir)
    {
        Directory.CreateDirectory(dir); FakePlus(); cfg.Todos = [new() { Text = "交作業 09" }, new() { Text = "買牛奶", Done = true }]; cfg.Macros = [new() { Name = "開始讀書", Icon = "\uE7BE", Steps = [new() { Do = Act.Open, Value = "C:\\" }, new() { Do = Act.Volume, Value = "20" }, new() { Do = Act.Timer, Value = "25" }] }]; OpenSettings(); int n = 0;
        var pic = new IslandStyle { StyleName = "底圖", Picture = Pictures.Add(@"C:\Windows\Web\Wallpaper\Windows\img0.jpg"), PictureDim = 35 }; string only = Environment.GetEnvironmentVariable("DI_STYLE") ?? "";
        foreach (var s in IslandStyle.Ready.Append(pic))
        {
            n++; if (only != "" && !only.Contains(s.StyleName)) continue; UseStyle(s); settings!.Go("風格"); Settle(); await Task.Delay(500); save($"s{n}-pill"); foreach (var t in new[] { Tab.System, Tab.Control, Tab.Today }) { Open(t); keepUntil = DateTime.Now.AddMinutes(1); await Task.Delay(650); Refresh(); save($"s{n}-{t}"); }
            keepUntil = default; ShowPop(new("\uEA8F", "明天要交作業", "影像處理 09", Paint.Yellow, 20, false, Tab.Today)); await Task.Delay(600); save($"s{n}-pop"); popTimer.Stop(); pop = null; settings!.Snap(Path.Combine(dir, $"s{n}-set.png"));
        }
    }
    internal async Task<string> PokeStyle(string dir)
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info); var keep = ((IslandStyle)cfg).Copy(); popTimer.Stop(); pop = null; urgent.Clear(); pops.Clear();
        // 每種風格的字都要看得清楚；換來換去最後要和一開始一模一樣
        UseStyle(IslandStyle.Ready[0]); Open(Tab.Control); await Task.Delay(400); string Look0() => $"{Paint.Ink}{Paint.Card}{Paint.Cyan}{Island.Background}{VText.Foreground}{((TextBlock)((StackPanel)quick["Rec"].Content).Children[1]).Foreground}{Island.CornerRadius}{FontFamily}{FontWeight}"; var first = Look0(); double low = 99; string who = "";
        foreach (var s in IslandStyle.Ready) { UseStyle(s); var d = Shade.Make(s); foreach (var bg in new[] { s.Background, s.Background2 == "" ? s.Background : s.Background2 }) { double c = Shade.Contrast(d.Ink, Shade.Of(bg, Colors.Red)); if (c < low) (low, who) = (c, s.StyleName); } if (((SolidColorBrush)((TextBlock)((StackPanel)quick["Rec"].Content).Children[1]).Foreground).Color != d.Dim) Check("已經在畫面上的字也換色 " + s.StyleName, false); }
        Check("每種風格的字都清楚", low >= 4.5, $"最低 {low:0.0} {who}"); UseStyle(IslandStyle.Ready[2]); Check("淺色底用深色字", Shade.Lum(((SolidColorBrush)Paint.Ink).Color) < .1 && Paint.Now(Groups[0].Color) == Paint.Cyan); UseStyle(IslandStyle.Ready[0]); Check("換回來和原本一樣", Look0() == first);
        var odd = IslandStyle.Ready[0].Copy(); odd.TextColor = "#111113"; UseStyle(odd); Check("字色太接近底色就用自動的", ((SolidColorBrush)Paint.Ink).Color == Shade.White); odd.Accent = "#0B0B0D"; UseStyle(odd); Check("重點色太接近也看得到", Shade.Contrast(accent!.Color, Colors.Black) > 2);
        // 收起來和展開都套用形狀
        var box = IslandStyle.Ready.First(s => s.StyleName == "像素風"); UseStyle(box); keepUntil = default; Settle(); await Task.Delay(500); Check("方的膠囊", Island.CornerRadius.TopLeft == 2 && Island.BorderThickness.Left == 2 && FontFamily.Source.StartsWith("Consolas")); UseStyle(IslandStyle.Ready.First(s => s.StyleName == "霓虹")); Check("發光有畫出來", Glow.IsVisible && Height > (440 + cfg.TopGap) * cfg.Scale / 100);
        ShowPop(new("\uEA8F", "a", "b", Paint.Yellow, 9, false, Tab.Today)); await Task.Delay(60); Check("閃邊框", Island.BorderBrush != Paint.Edge); await Task.Delay(1700); Check("閃完回到原本的邊框", Island.BorderBrush == Paint.Edge); popTimer.Stop(); pop = null; Settle();
        // 底圖
        var png = Path.Combine(dir, "bg.png"); { var px = new int[900 * 700]; for (int i = 0; i < px.Length; i++) px[i] = i / 900 < 350 ? 0xFFFFFF : 0x101010; var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(900, 700, 96, 96, PixelFormats.Bgr32, null, px, 3600))); using var f = File.Create(png); e.Save(f); }
        var p = IslandStyle.Ready[0].Copy(); p.Picture = Pictures.Add(png); p.PictureDim = 0; p.PictureSpot = 0; UseStyle(p); Check("亮的底圖用深色字", Island.Background is ImageBrush && Shade.Lum(((SolidColorBrush)Paint.Ink).Color) < .1); p.PictureDim = 80; UseStyle(p); Check("調暗之後用淺色字", ((SolidColorBrush)Paint.Ink).Color == Shade.White);
        // 匯出、匯入
        p.StyleName = "我的底圖"; var file = Path.Combine(dir, "a" + IslandStyle.Ext); IslandStyle.Export(p, file); File.Delete(Pictures.At(p.Picture)); var back = IslandStyle.Import(file); Check("匯出再匯入一樣，底圖也在", back.Same(p) && back.StyleName == p.StyleName && File.Exists(Pictures.At(back.Picture)));
        string Bad(string text) { File.WriteAllText(file, text); try { var s = IslandStyle.Import(file); return $"{s.Font}|{s.Picture}|{s.Round}|{s.Background}|{s.Shine}"; } catch (FileToolException) { return "訊息"; } }
        Check("亂檔案有說明", Bad("hello") == "訊息" && Bad("{}") == "訊息" && Bad("[1,2]") == "訊息" && Bad("{\"What\":\"DynamicIsland style\",\"Style\":{},\"Image\":\"!!\"}") == "訊息" && Bad("{\"What\":\"DynamicIsland style\",\"Style\":{},\"Image\":\"aGVsbG8=\"}") == "訊息");
        var evil = Bad("{\"What\":\"DynamicIsland style\",\"Style\":{\"Font\":\"\\\\\\\\server\\\\x#y\",\"Picture\":\"..\\\\..\\\\secret.jpg\",\"Round\":9999,\"Background\":\"red; x\",\"Shine\":77}}"); Check("不安全的內容會被拿掉", evil == "||40|#0A0A0C|None", evil);
        File.WriteAllText(file, "x"); foreach (var name in new[] { "0123456789abcdef.jpg", "mine.jpg" }) File.WriteAllText(Pictures.At(name), "x"); Pictures.Tidy([back.Picture]); Check("只清掉自己存的、沒在用的底圖", !File.Exists(Pictures.At("0123456789abcdef.jpg")) && File.Exists(Pictures.At("mine.jpg")) && File.Exists(Pictures.At(back.Picture))); File.Delete(Pictures.At("mine.jpg")); UseStyle(IslandStyle.Ready[0]);

        // 膠囊文字
        cfg.PillCustom = true; var parts = PillParts("{時間}｜ cpu {cpu} |{不存在}|加油"); Check("膠囊文字", parts.Count == 4 && parts[0] == DateTime.Now.ToString("HH:mm") && Regex_Percent(parts[1]) && parts[2] == "{不存在}" && parts[3] == "加油", string.Join("/", parts)); var none = blue.Items; blue.Items = []; Check("量不到的整段藏起來", PillParts("a|耳機 {耳機}|b").SequenceEqual(["a", "b"])); blue.Items = none;
        cfg.PillText = "加油 {秒}|{星期}"; media.Current = null; downloads.Items = []; timer.Stop(); RefreshCompact(); Check("膠囊真的用上", CText.Text.StartsWith("加油 ") && CRight.Text == DateTime.Now.ToString("ddd"), CText.Text); double wide = compactWidth; cfg.PillIcon = "none"; RefreshCompact(); Check("不要圖示", CLeft.Visibility == Visibility.Collapsed); cfg.PillIcon = "\uE735"; RefreshCompact(); Check("換圖示", CIcon.Text == "\uE735" && CLeft.IsVisible); cfg.PillText = "  "; RefreshCompact(); Check("空白時顯示時間", CText.Text == DateTime.Now.ToString("HH:mm")); (cfg.PillCustom, cfg.PillIcon) = (false, "");

        // 自訂按鈕
        macroLog.Clear(); fakeLevels = new(50, false, false, 70); cfg.Scenes = Scenes.Defaults(); cfg.SceneOn = null; var m = new Macro { Name = "讀書", Steps = [new() { Do = Act.Open, Value = "notepad.exe" }, new() { Do = Act.Volume, Value = "20" }, new() { Do = Act.Timer, Value = "25" }, new() { Do = Act.Scene, Value = "class" }, new() { Do = Act.Style, Value = "海洋" }, new() { Do = Act.Page, Value = "Note" }] }; cfg.Macros = [m]; FillMacros(); Check("控制頁有按鈕", LMacro.Children.Count == 2);
        RunMacro(m); for (int i = 0; i < 60 && macroOn != ""; i++) await Task.Delay(50); Check("照順序做完", string.Join(",", macroLog) == "Open notepad.exe,Volume 20" && timer.Active && timer.Label == Pomodoro && SceneNow?.Id == "class" && cfg.Accent == "#7CF3E0" && tab == Tab.Note, string.Join(",", macroLog)); timer.Stop(); popTimer.Stop(); pop = null; await UseScene(null); popTimer.Stop(); pop = null;
        m.Steps = [new() { Do = Act.Open, Value = "bad" }, new() { Do = Act.Scene, Value = "沒有" }, new() { Do = Act.Copy, Value = "hi" }]; macroLog.Clear(); keepUntil = default; Settle(); await Task.Delay(200); RunMacro(m); await Task.Delay(300); Check("失敗會說是哪幾件，後面照做", pop?.Title.Contains("2 件") == true && macroLog.Contains("Copy hi"), pop?.Text ?? ""); popTimer.Stop(); pop = null; urgent.Clear(); Settle();
        m.Steps = [new() { Do = Act.Wait, Value = "30" }, new() { Do = Act.Copy, Value = "不該做" }]; macroLog.Clear(); RunMacro(m); await Task.Delay(120); bool busy = macroOn == m.Id; RunMacro(m); await Task.Delay(200); Check("再按一次就停", busy && macroOn == "" && macroLog.Count == 0); m.Steps = [new() { Do = Act.Volume, Value = "abc" }]; Check("數字打錯用預設值", Macro.Number(m.Steps[0]) == 30); cfg.Macros = []; FillMacros(); Check("沒有按鈕就不佔位子", LMacro.Visibility == Visibility.Collapsed);
        UseStyle(keep); keepUntil = default; Settle(); await Task.Delay(300); return string.Join("\n", o);
    }
    static bool Regex_Percent(string s) => System.Text.RegularExpressions.Regex.IsMatch(s, @"^cpu \d+%$");
}
