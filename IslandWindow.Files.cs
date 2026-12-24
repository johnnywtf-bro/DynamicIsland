using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 暫存區裡的圖片和 PDF 小工具。
public partial class IslandWindow
{
    readonly List<string> chosenFiles = new(); string toolStep = "", toolSay = ""; CancellationTokenSource? toolBusy; TextBox? pagesBox; string pagesOf = "";
    double ToolsHeight() { FTools.Measure(new Size(458, double.PositiveInfinity)); return FTools.DesiredSize.Height; }
    /// 有選就用選的（照點的順序），沒選就用全部（照畫面的順序）。
    List<string> ToolFiles() => (chosenFiles.Count > 0 ? chosenFiles : cfg.Shelf).ToList();

    void DrawTools()
    {
        FTools.Children.Clear(); pagesBox = null; var all = ToolFiles(); var pics = all.Where(FileTools.IsImage).ToList(); var pdfs = all.Where(FileTools.IsPdf).ToList();
        void Say(string s, Brush? c = null) => FTools.Children.Add(new TextBlock { Text = s, FontSize = 12, Foreground = c ?? Paint.Dim, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new(0, 3, 8, 5) });
        void Do(string name, string tip, Action go) { var b = Chip(name, go); b.Margin = new(0, 0, 6, 6); b.ToolTip = tip == "" ? null : tip; FTools.Children.Add(b); }
        void Step(string s) { toolStep = s; toolSay = ""; DrawTools(); Refit(); }
        if (toolBusy != null) { Say(toolSay); Do("停止", "", () => toolBusy?.Cancel()); return; }
        if (toolSay != "") Say(toolSay, toolBad ? Paint.Orange : Paint.Green);
        if (pics.Count + pdfs.Count == 0) return;
        if (toolStep == "compress" && pics.Count > 0)
        {
            Say($"壓縮 {pics.Count} 張圖片"); foreach (var (name, q, max) in FileTools.Levels) Do(name, $"長邊最多 {max} 點，存成 JPG", () => Each(pics, "壓縮", f => FileTools.Compress(f, q, max))); Do("返回", "", () => Step("")); return;
        }
        if (toolStep == "pages" && pdfs.Count == 1)
        {
            Say("要留哪幾頁"); var box = pagesBox = new TextBox { Width = 130, FontSize = 13, Background = (Brush)FindResource("CardHot"), Foreground = Paint.Ink, CaretBrush = Paint.Ink, BorderThickness = new(0), Padding = new(8, 4, 8, 4), Margin = new(0, 0, 6, 6), MaxLength = 200, ToolTip = "例如 1-3, 5；倒著寫 3-1 會反過來排" };
            box.PreviewMouseLeftButtonDown += (_, _) => StartTyping(box); box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; TakePages(pdfs[0], box.Text); } }; FTools.Children.Add(box);
            Do("存成新檔", "", () => TakePages(pdfs[0], box.Text)); Do("返回", "", () => { if (typing) StopTyping(); Step(""); }); Say(pagesOf); return;
        }
        if (pics.Count > 0)
        {
            Do("壓縮圖片", "變小一點，方便上傳或寄信", () => Step("compress")); if (pics.Any(f => !IsJpg(f))) Do("轉 JPG", "", () => Each(pics.Where(f => !IsJpg(f)).ToList(), "轉 JPG", f => FileTools.Convert(f, false)));
            if (pics.Any(f => !Path.GetExtension(f).Equals(".png", StringComparison.OrdinalIgnoreCase))) Do("轉 PNG", "", () => Each(pics.Where(f => !Path.GetExtension(f).Equals(".png", StringComparison.OrdinalIgnoreCase)).ToList(), "轉 PNG", f => FileTools.Convert(f, true)));
        }
        if (pics.Count > 0) Do("釘在螢幕上", "浮在最上層，邊看邊做事", () => StickFiles(pics));
        var both = all.Where(f => FileTools.IsImage(f) || FileTools.IsPdf(f)).ToList();
        if (pics.Count > 0 || pdfs.Count > 1) Do(both.Count > 1 ? $"合成一份 PDF（{both.Count}）" : "轉成 PDF", both.Count > 1 ? chosenFiles.Count > 0 ? "照你點選的順序，圖片一張一頁" : "照畫面上的順序。想自己排，就先照順序點選檔案" : "放在一張 A4 裡", () => Work("合成 PDF", (say, ct) => Task.FromResult<string[]>([FileTools.ToPdf(both, i => say($"合成 PDF {i + 1} / {both.Count}…"), ct)])));
        if (pdfs.Count == 1) Do("PDF 取幾頁", "把其中幾頁存成新檔", () => { pagesOf = ""; Step("pages"); CountPages(pdfs[0]); });
        if (pdfs.Count > 0) Do("PDF 轉圖片", "每一頁存成一張 PNG", () => Work("轉成圖片", async (say, ct) => { var o = new List<string>(); foreach (var f in pdfs) o.Add(await FileTools.ToImages(f, (i, n) => say($"轉成圖片 {i + 1} / {n}…"), ct)); return [.. o]; }));
    }
    static bool IsJpg(string f) => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jfif";
    async void CountPages(string f) { string s; try { s = $"共 {await Task.Run(() => FileTools.PageCount(f))} 頁"; } catch (FileToolException e) { s = e.Message; } catch (Exception e) { Log.Write("數頁數", e); s = "這個檔案讀不出來"; } if (toolStep != "pages") return; pagesOf = s; if (FTools.Children[^1] is TextBlock t) t.Text = s; Refit(); }

    void TakePages(string f, string text)
    {
        if (typing) StopTyping();
        Work("取頁", (_, _) => { var (pages, why) = FileTools.ParsePages(text, FileTools.PageCount(f)); return why != "" ? throw new FileToolException(why) : Task.FromResult<string[]>([FileTools.Extract(f, pages, text)]); }, keepStep: true);
    }

    /// 一個一個做；某個失敗不影響其他的，最後一起說。
    void Each(List<string> files, string what, Func<string, string?> one) => Work(what, (say, ct) =>
    {
        var o = new List<string>(); int same = 0, bad = 0; string why = ""; long before = 0, after = 0;
        for (int i = 0; i < files.Count && !ct.IsCancellationRequested; i++)
        {
            say($"{what} {i + 1} / {files.Count}…"); try { long size = new FileInfo(files[i]).Length; if (one(files[i]) is { } r) { o.Add(r); before += size; after += new FileInfo(r).Length; } else same++; }
            catch (Exception e) when (e is FileToolException or IOException or UnauthorizedAccessException) { bad++; why = Plain(e); }
        }
        if (o.Count == 0 && bad > 0) throw new FileToolException(why); if (o.Count == 0) throw new FileToolException(same > 0 ? "這些圖片已經很小了，再壓也不會變小" : "已停止");
        toolNote = Join(what == "壓縮" ? $"{Size(before)} → {Size(after)}" : "", same > 0 ? $"{same} 張已經很小，沒有動" : "", bad > 0 ? $"{bad} 個沒成功：{why}" : ""); return Task.FromResult(o.ToArray());
    });

    static string Plain(Exception e) => e switch { FileToolException => e.Message, FileNotFoundException or DirectoryNotFoundException => "找不到原本的檔案，可能被搬走了", UnauthorizedAccessException => "沒有權限讀這個檔案", IOException => "檔案正被別的程式使用，或硬碟空間不夠", _ => "沒有成功，換個檔案試試" };
    bool toolBad; string toolNote = "";

    /// 在背景做，做好的檔案放進暫存區最前面並選起來，可以直接拖走。
    async void Work(string what, Func<Action<string>, CancellationToken, Task<string[]>> go, bool keepStep = false)
    {
        if (toolBusy != null) return; using var stop1 = toolBusy = new(); toolSay = what + "中…"; toolBad = false; toolNote = ""; DrawTools(); Refit(); string[]? made = null; DateTime told = default;
        void Say(string s) { if (DateTime.UtcNow - told < TimeSpan.FromMilliseconds(120)) return; told = DateTime.UtcNow; Dispatcher.BeginInvoke(() => { if (toolBusy != stop1) return; toolSay = s; if (FTools.Children.Count > 0 && FTools.Children[0] is TextBlock t) t.Text = s; }); }
        try { made = await Task.Run(() => go(Say, stop1.Token)); toolSay = Join("做好了", toolNote); }
        catch (OperationCanceledException) { toolSay = "已停止"; toolBad = true; }
        catch (Exception e) { if (e is not FileToolException) Log.Write("檔案小工具", e); toolSay = Plain(e); toolBad = true; }
        finally { toolBusy = null; }
        if (made != null) { toolStep = ""; AddToShelf(made); chosenFiles.Clear(); chosenFiles.AddRange(made.Where(cfg.Shelf.Contains)); } else if (!keepStep) toolStep = "";
        FillShelf(); Refit();
        if (look != Look.Full || tab != Tab.Shelf) Push(made != null ? new("\uE73E", what + "好了", Path.GetFileName(made[0]) + (made.Length > 1 ? $" 等 {made.Length} 個" : ""), Paint.Green, 8, true, Tab.Shelf, "看檔案", () => ShowInFolder(made[0])) : new("\uE7BA", what + "沒有成功", toolSay, Paint.Orange, 7, true, Tab.Shelf));
        else keepUntil = DateTime.Now.AddSeconds(3);
    }

    // ───────── 開發用 ─────────
    internal async Task<string> PokeFiles()
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info);
        Button? Find(string s) => FTools.Children.OfType<Button>().FirstOrDefault(b => ((TextBlock)b.Content).Text.StartsWith(s)); void Press(string s) => (Find(s) ?? throw new InvalidOperationException("沒有按鈕 " + s)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        async Task Wait() { for (int i = 0; i < 200 && toolBusy != null; i++) await Task.Delay(50); await Task.Delay(50); }
        var dir = Directory.CreateTempSubdirectory("island").FullName; void Pic(string n, int w, int h) { var px = new byte[w * h * 4]; new Random(3).NextBytes(px); var b = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4); var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using var f = File.Create(Path.Combine(dir, n)); e.Save(f); }
        try
        {
            Pic("a.png", 300, 200); Pic("b.png", 200, 300); File.WriteAllText(Path.Combine(dir, "note.txt"), "x"); string a = Path.Combine(dir, "a.png"), b = Path.Combine(dir, "b.png");
            pop = null; urgent.Clear(); cfg.Shelf.Clear(); chosenFiles.Clear(); AddToShelf([Path.Combine(dir, "note.txt")]); Open(Tab.Shelf); Check("不是圖片或 PDF 就沒有工具", FTools.Children.Count == 0); cfg.Shelf.Clear(); AddToShelf([a, b]); keepUntil = DateTime.Now.AddMinutes(1);
            Check("放進去的順序不變", cfg.Shelf[0] == a && cfg.Shelf[1] == b); chosenFiles.AddRange([b, a]); FillShelf(); Press("合成一份"); await Wait(); var pdf = Path.Combine(dir, "b（合併）.pdf"); Check("照點選順序合成", File.Exists(pdf) && new PdfFile(pdf).Pages.Count == 2 && cfg.Shelf[0] == pdf && chosenFiles.SequenceEqual([pdf]), toolSay);
            Press("PDF 取幾頁"); await Task.Delay(400); Check("顯示共幾頁", pagesOf == "共 2 頁", pagesOf); pagesBox!.Text = "5"; Press("存成新檔"); await Wait(); Check("頁數寫錯會說明", toolSay.Contains("只有 2 頁") && toolStep == "pages", toolSay); pagesBox!.Text = "2"; Press("存成新檔"); await Wait(); Check("取出一頁", cfg.Shelf[0].EndsWith("（第 2 頁）.pdf") && new PdfFile(cfg.Shelf[0]).Pages.Count == 1, toolSay);
            Press("PDF 轉圖片"); await Wait(); Check("PDF 轉圖片", cfg.Shelf[0].EndsWith(".png") && File.Exists(cfg.Shelf[0]), toolSay);
            chosenFiles.Clear(); chosenFiles.Add(a); FillShelf(); Press("壓縮圖片"); Check("壓縮有三種程度", Find("清楚") != null && Find("最小") != null); Press("最小"); await Wait(); Check("壓縮後變小", cfg.Shelf[0].EndsWith("a（壓縮）.jpg") && toolSay.Contains("→"), toolSay);
            chosenFiles.Clear(); chosenFiles.Add(a); FillShelf(); File.Delete(a); keepUntil = default; Work("轉 PNG", (_, _) => Task.FromResult<string[]>([FileTools.Convert(a, true)])); Settle(); await Wait(); Check("檔案不見了會說明，收起來也會通知", toolSay.Contains("找不到") && look == Look.Banner, toolSay); popTimer.Stop(); pop = null;
        }
        finally { cfg.Shelf.Clear(); chosenFiles.Clear(); try { Directory.Delete(dir, true); } catch { } }
        return string.Join("\n", o);
    }
}
