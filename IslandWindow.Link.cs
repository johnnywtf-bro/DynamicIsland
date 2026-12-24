using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 手機傳檔、快速筆記、結束程式。
public partial class IslandWindow
{
    readonly PhoneLink phone = new(); readonly HashSet<string> fromPhone = new(StringComparer.OrdinalIgnoreCase); int phoneIp, phoneNew; string phoneSay = ""; bool phoneHelp; DateTime phoneHold; readonly System.Windows.Threading.DispatcherTimer phoneTell = new() { Interval = TimeSpan.FromSeconds(1.5) };
    Notes notes = new(); Note? noteGone; string noteSay = "";

    void BuildLinkPages()
    {
        void Ui(Action a) => Dispatcher.BeginInvoke(a); string lastFile = "";
        phone.Folder = Path.Combine(DownloadService.Folder(), "手機傳來"); phone.Changed += () => Ui(() => { if (tab == Tab.Phone) { FillPhone(); Refit(); } Refresh(); });
        phone.Received += f => Ui(() => { fromPhone.Add(f); AddToShelf([f]); lastFile = f; phoneNew++; phoneTell.Stop(); phoneTell.Start(); });
        phoneTell.Tick += (_, _) => // 一次傳很多張時，等都到了再說一次
        {
            if (phone.Busy > 0) return; phoneTell.Stop(); int n = phoneNew; phoneNew = 0; phoneSay = $"收到 {n} 個檔案"; var f = lastFile; if (tab == Tab.Phone) { FillPhone(); Refit(); }
            if (look != Look.Full) Push(new("\uE8EA", phoneSay, Path.GetFileName(f), Paint.Green, 8, true, Tab.Shelf, "看檔案", () => ShowInFolder(f)));
        };
        phone.Texted += t => Ui(() =>
        {
            bool ok = clips.CopyBack(new(t, null, DateTime.Now)); phoneSay = ok ? "收到文字，按 Ctrl+V 就能貼上" : "收到文字，但放不進剪貼簿"; if (tab == Tab.Phone) { FillPhone(); Refit(); }
            if (look != Look.Full) { var url = ClipKind.Link(t); Push(new("\uE8EA", phoneSay, Cut(OneLine(t), 80), Paint.Green, 8, true, Tab.Clip, url != null ? "打開" : "", url != null ? () => Run(url) : null)); }
        });

        QInput.PreviewMouseLeftButtonDown += (_, _) => StartTyping(QInput); QInput.TextChanged += (_, _) => Show(QHint, QInput.Text == ""); QAdd.Click += (_, _) => AddNote();
        QInput.PreviewKeyDown += (_, e) => { if (e.Key != Key.Enter) return; e.Handled = true; if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { int at = QInput.SelectionStart; QInput.SelectedText = "\n"; QInput.Select(at + 1, 0); } else AddNote(); };
    }

    // ───────── 手機傳檔 ─────────
    void SharePhone() => phone.Shared = cfg.PhoneShare ? cfg.Shelf.Where(f => !fromPhone.Contains(f) && File.Exists(f)).ToArray() : [];
    void StartPhone(System.Net.IPAddress? to = null)
    {
        var ip = to ?? PhoneLink.Addresses().Select(a => a.Ip).ElementAtOrDefault(phoneIp); phoneSay = ""; if (ip == null) { phoneSay = "電腦現在沒有連上 Wi-Fi 或網路線"; FillPhone(); Refit(); return; }
        SharePhone(); try { phone.Start(ip); phoneHold = DateTime.Now.AddMinutes(2); } catch (Exception e) { Log.Write("開始傳檔", e); phoneSay = "開不起來，換一個網路試試"; } FillPhone(); Refit();
    }
    void FillPhone()
    {
        PPhone.Children.Clear(); TextBlock Dim(string s, double top = 4) => new() { Text = s, FontSize = 12, Foreground = Paint.Dim, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new(0, top, 0, 0) };
        if (!phone.Running)
        {
            var p = new DockPanel(); var go = new Button { Style = (Style)FindResource("Btn"), Background = (Brush)FindResource("CardHot"), Padding = new(18, 10, 18, 10), Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Content = new TextBlock { Text = "開始", FontWeight = FontWeights.SemiBold, FontSize = 14 } }; go.Click += (_, _) => StartPhone(); DockPanel.SetDock(go, Dock.Right); p.Children.Add(go);
            var s = new StackPanel(); s.Children.Add(Txt("和手機互傳檔案", 15, null, true)); s.Children.Add(Dim("手機掃一下 QR Code 就能傳，不用裝 App，也不用登入")); p.Children.Add(s); PPhone.Children.Add(new Border { Background = (Brush)FindResource("Card"), CornerRadius = Paint.R(14), Padding = new(14, 12, 12, 12), Child = p });
            if (phoneSay != "") PPhone.Children.Add(new TextBlock { Text = phoneSay, FontSize = 12.5, Foreground = Paint.Orange, Margin = new(4, 8, 0, 0) }); PPhone.Children.Add(Dim("手機連家裡的 Wi-Fi 就可以，電腦接網路線也行，只要是同一台分享器。第一次用時 Windows 會問要不要讓它連線，要按「允許」。", 10)); return;
        }
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new()); g.Children.Add(new Border { Width = 164, Height = 164, CornerRadius = new(14), Background = Brushes.White, Child = QrPicture(phone.Url, 164), VerticalAlignment = VerticalAlignment.Top });
        var r = new StackPanel { Margin = new(16, 0, 0, 0) }; Grid.SetColumn(r, 1); g.Children.Add(r); bool now = phone.Busy > 0;
        r.Children.Add(Txt(now ? "傳檔中…" : phoneSay != "" ? phoneSay : phone.Seen ? "手機連上了" : "用手機相機掃這個", 15, now || phone.Seen ? Paint.Green : null, true)); r.Children.Add(Dim(now ? phone.Now : phone.Seen ? "在手機上選檔案，或下載電腦給你的" : "掃完點跳出來的網址"));
        int n = phone.Shared.Length; r.Children.Add(Dim(!cfg.PhoneShare ? "手機看不到暫存區的檔案" : n > 0 ? $"手機可以下載暫存區的 {n} 個檔案" : "把檔案放進暫存區，手機就能下載")); r.Children.Add(Dim("傳來的放在「下載 › 手機傳來」"));
        var row = new WrapPanel { Margin = new(0, 10, 0, 0) }; r.Children.Add(row); void Add(string s, Action a, bool on = false, string tip = "") { var b = Chip(s, a, on); b.Margin = new(0, 0, 6, 6); b.ToolTip = tip == "" ? null : tip; row.Children.Add(b); }
        Add("關閉傳檔", () => { phoneSay = ""; phoneHelp = false; phone.Stop(); }); Add(cfg.PhoneShare ? "不給手機下載" : "讓手機下載", () => { cfg.PhoneShare = !cfg.PhoneShare; cfg.Save(); SharePhone(); FillPhone(); Refit(); }); Button copy = null!; Add("複製網址", () => ((TextBlock)copy.Content).Text = clips.CopyBack(new(phone.Url, null, DateTime.Now)) ? "已複製" : "再按一次"); copy = (Button)row.Children[^1];
        var ips = demo ? [] : PhoneLink.Addresses(); if (ips.Count > 1) Add("換一個網路", () => { phoneIp = (phoneIp + 1) % ips.Count; StartPhone(); }, false, "目前是 " + (ips.FirstOrDefault(i => phone.Url.Contains($"//{i.Ip}:")).Name ?? "") + "。手機打不開網頁時可以換");
        if (!phone.Seen) Add("連不上？", () => { phoneHelp = !phoneHelp; phoneHold = DateTime.Now.AddMinutes(3); FillPhone(); Refit(); }, phoneHelp); PPhone.Children.Add(g);
        if (!phoneHelp || phone.Seen) { PPhone.Children.Add(Dim($"有這個 QR Code 的人都能連，所以不要傳給別人。沒人用 {PhoneLink.IdleMinutes} 分鐘會自動關閉。", 8)); return; }
        PPhone.Children.Add(Dim("1. 手機要連 Wi-Fi，不是行動網路，而且和電腦是同一台分享器。\n2. 學校和店家的 Wi-Fi 常會擋，改用手機開熱點給電腦連就可以。\n3. 第一次如果按到「取消」，Windows 會一直擋。打開防火牆設定，把 DynamicIsland 後面的格子都勾起來。", 8));
        var fire = Chip("打開防火牆設定", () => { try { System.Diagnostics.Process.Start("control.exe", "/name Microsoft.WindowsFirewall /page pageConfigureApps").Dispose(); } catch (Exception e) { Log.Write("防火牆設定", e); } }); fire.HorizontalAlignment = HorizontalAlignment.Left; fire.Margin = new(0, 8, 0, 0); PPhone.Children.Add(fire);
    }
    static FrameworkElement QrPicture(string text, double size)
    {
        var m = Qr.Make(text); int n = m.GetLength(0); double k = Math.Floor(size * 2 / (n + 8)) / 2, off = (size - k * n) / 2; var g = new StreamGeometry { FillRule = FillRule.Nonzero }; // 四周留四格白邊，手機才掃得到
        using (var c = g.Open()) for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) if (m[y, x]) { int e = x; while (e < n && m[y, e]) e++; double l = off + x * k, t = off + y * k, r = off + e * k; c.BeginFigure(new(l, t), true, true); c.PolyLineTo([new(r, t), new(r, t + k), new(l, t + k)], false, false); x = e; }
        g.Freeze(); var p = new System.Windows.Shapes.Path { Data = g, Fill = Brushes.Black, Width = size, Height = size, Stretch = Stretch.None, SnapsToDevicePixels = true }; RenderOptions.SetEdgeMode(p, EdgeMode.Aliased); return p;
    }

    // ───────── 快速筆記 ─────────
    void OpenNote() { if (look == Look.Full && tab == Tab.Note && typing) { StopTyping(); keepUntil = default; Settle(); return; } Open(Tab.Note); StartTyping(QInput); }
    void AddNote()
    {
        if (QInput.Text.Trim() == "") { StartTyping(QInput); return; }
        try { notes.Add(QInput.Text, DateTime.Now); QInput.Clear(); noteSay = "存好了"; } catch (FileToolException e) { noteSay = e.Message; } // 存不進去時字還留在框裡
        noteGone = null; FillNotes(); Refit();
    }
    void FillNotes()
    {
        LNote.Children.Clear(); QInfo.Children.Clear(); List<Note> all; try { all = notes.Load(); } catch (FileToolException e) { all = []; noteSay = e.Message; }
        var t = Txt(noteSay != "" ? noteSay : all.Count > 0 ? $"{all.Count} 則，存在「文件」的動態島筆記.txt" : "", 12, noteSay is "" or "存好了" or "刪掉了" ? Paint.Dim : Paint.Orange); t.VerticalAlignment = VerticalAlignment.Center;
        if (File.Exists(notes.FilePath)) { var open = Chip("用記事本打開", () => Run(notes.FilePath)); open.Margin = new(0); DockPanel.SetDock(open, Dock.Right); QInfo.Children.Add(open); }
        if (noteGone is { } gone) { var back = Chip("復原", () => { try { notes.Restore(gone); noteSay = ""; noteGone = null; } catch (FileToolException e) { noteSay = e.Message; } FillNotes(); Refit(); }); DockPanel.SetDock(back, Dock.Right); QInfo.Children.Add(back); } QInfo.Children.Add(t);
        if (all.Count == 0) { LNote.Children.Add(new TextBlock { Text = "想到什麼先記一行，之後再整理", Foreground = Paint.Dim, TextAlignment = TextAlignment.Center, Margin = new(0, 12, 0, 6) }); return; }
        foreach (var n in all.Take(50))
        {
            var p = new DockPanel(); var x = Tiny("\uE74D", "刪除", () => { try { if (notes.Remove(n)) { noteGone = n; noteSay = "刪掉了"; } else noteSay = "筆記檔剛被改過，已經重新讀取"; } catch (FileToolException e) { noteSay = e.Message; } FillNotes(); Refit(); }); DockPanel.SetDock(x, Dock.Right); p.Children.Add(x);
            var s = new StackPanel(); s.Children.Add(new TextBlock { Text = Cut(n.Text, 600), TextWrapping = TextWrapping.Wrap, MaxHeight = 76, TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 19 }); s.Children.Add(Txt(n.At.ToString(n.At.Year == DateTime.Now.Year ? "M/d ddd HH:mm" : "yyyy/M/d HH:mm"), 11.5, Paint.Dim)); p.Children.Add(s);
            var b = new Button { Style = (Style)FindResource("Btn"), Background = (Brush)FindResource("Card"), Padding = new(12, 7, 6, 7), Margin = new(0, 0, 6, 6), Content = p, HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = "點一下複製" }; b.Click += (_, e) => { if (e.OriginalSource == b && clips.CopyBack(new(n.Text, null, DateTime.Now))) b.Background = Paint.Soft(Paint.Green); }; LNote.Children.Add(b);
        }
    }

    // ───────── 結束程式 ─────────
    ProcUse? endAsk; string endSay = ""; bool endForce, ending;
    void ForgetEnd() { if (ending) return; endAsk = null; endSay = ""; endForce = false; }
    void AskEnd(ProcUse u) { ForgetEnd(); endAsk = u; var t = u.Ids.Select(i => ProcessService.WindowTitle(i.Pid)).Where(x => x != "").Distinct().Take(2).ToList(); endSay = (u.Count > 1 ? $"{u.Count} 個會一起關掉。" : "") + (t.Count > 0 ? "視窗：" + string.Join("、", t.Select(x => Cut(x, 24))) : "沒存檔的內容會不見"); FillProcs(); }
    async void DoEnd()
    {
        if (ending || endAsk is not { } u) return; ending = true; endSay = "結束中…"; FillProcs(); (int Left, string Why) r; bool force = endForce; try { r = await Task.Run(() => ProcessService.End(u, force)); } catch (Exception e) { Log.Write("結束程式", e); r = (1, "沒有成功"); } ending = false;
        if (r.Left == 0) { endAsk = null; endSay = ""; endForce = false; uses.RemoveAll(x => x.Exe == u.Exe); if (tab == Tab.Procs) { FillProcs(); StartProcs(); } return; }
        endForce = r.Why == ""; endSay = r.Why != "" ? r.Why : "還沒關掉，可能在問要不要存檔，或縮到右下角了"; if (tab == Tab.Procs) FillProcs();
    }
    UIElement EndRow(ProcUse u)
    {
        var p = new DockPanel { Height = 40, Margin = new(4, 0, 0, 0) }; var w = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(w, Dock.Right); p.Children.Add(w); bool stuck = endSay != "" && !endForce && endSay.Contains("工作管理員");
        if (!ending) { if (stuck) w.Children.Add(Chip("工作管理員", () => { Run("taskmgr.exe"); ForgetEnd(); FillProcs(); })); else { var y = Chip(endForce ? "強制結束" : "結束", DoEnd); y.Background = Paint.Red; w.Children.Add(y); } w.Children.Add(Chip("取消", () => { ForgetEnd(); FillProcs(); })); }
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Txt(ending ? u.Name : endForce ? $"{u.Name} 還開著" : $"要結束 {u.Name}？", 13, null, true)); s.Children.Add(Txt(endSay, 11.5, Paint.Dim)); p.Children.Add(s); return p;
    }

    // ───────── 開發用 ─────────
    async Task ShotsLink(Action<string> save)
    {
        Open(Tab.Phone); await Task.Delay(500); save("phone-off"); phone.Start(System.Net.IPAddress.Loopback, 0); phone.Shared = [@"C:\Windows\win.ini", @"C:\Windows\notepad.exe"]; FillPhone(); Refit(); await Task.Delay(600); save("phone-on"); phoneHelp = true; FillPhone(); Refit(); await Task.Delay(500); save("phone-help"); phoneHelp = false; phone.Stop();
        var f = Path.Combine(Path.GetTempPath(), $"island-notes-{Environment.ProcessId}.txt"); notes = new(f); notes.Add("影像處理期末：邊緣偵測、形態學、分割都會考", DateTime.Now.AddDays(-1)); notes.Add("買東西：\n牛奶\n麵包", DateTime.Now.AddHours(-3)); notes.Add("動態島想加手機傳檔", DateTime.Now); Open(Tab.Note); await Task.Delay(600); save("note");
        Open(Tab.Procs); for (int i = 0; i < 12 && uses.Count == 0; i++) await Task.Delay(500); FillProcs(); if (ProcessService.Order(uses, sort).Take(6).FirstOrDefault(ProcessService.CanEnd) is { } u) AskEnd(u); await Task.Delay(500); save("end-ask"); ForgetEnd();
    }
    internal async Task<string> PokeLink()
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info); pop = null; urgent.Clear(); popTimer.Stop();
        try
        {
            File.Delete(notes.FilePath); Open(Tab.Note); QInput.Text = "第一則\n有兩行"; AddNote(); QInput.Text = "第二則"; AddNote(); Check("筆記存進檔案", QInput.Text == "" && notes.Load() is { Count: 2 } l && l[0].Text == "第二則" && l[1].Text == "第一則\n有兩行" && LNote.Children.Count == 2);
            using (var hold = new FileStream(notes.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { QInput.Text = "別弄丟"; AddNote(); Check("存不進去時字還在", QInput.Text == "別弄丟" && noteSay.Contains("程式"), noteSay); } QInput.Clear();
            var before = File.ReadAllText(notes.FilePath); var n = notes.Load()[1]; notes.Remove(n); Check("刪一則", notes.Load() is [{ Text: "第二則" }]); notes.Restore(n); Check("復原後一模一樣", File.ReadAllText(notes.FilePath) == before);
        }
        finally { File.Delete(notes.FilePath); }
        // 結束程式：開一個自己的小程式來關
        var dir = Directory.CreateTempSubdirectory("island").FullName; var dummy = $"island-dummy-{Environment.ProcessId}.exe"; var exe = Path.Combine(dir, dummy); File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe); var kid = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            Open(Tab.Procs); await Task.Delay(700); ForgetEnd(); uses = await Task.Run(procs.Sample); var u = uses.FirstOrDefault(x => x.Exe == dummy); Check("找到要結束的程式", u != null && u.Ids.Count == 1 && ProcessService.CanEnd(u)); var wrong = u! with { Ids = [(u.Ids[0].Pid, u.Ids[0].Born + 1)] }; ProcessService.End(wrong, true); Check("編號被別的程式用走時不會關錯", !kid.HasExited);
            AskEnd(u); Check("要先問過", !kid.HasExited && endAsk == u); DoEnd(); for (int i = 0; i < 60 && ending; i++) await Task.Delay(100); Check("結束程式", kid.HasExited && endAsk == null, endSay);
            Check("系統程式不給關", uses.Where(x => x.Exe.ToLowerInvariant() is "explorer.exe" or "csrss.exe" or "svchost.exe" or "dwm.exe" or "lsass.exe" or "dynamicisland.exe").All(x => !ProcessService.CanEnd(x)));
        }
        finally { if (!kid.HasExited) kid.Kill(); kid.Dispose(); await Task.Delay(200); try { Directory.Delete(dir, true); } catch { } }
        return string.Join("\n", o);
    }
}
