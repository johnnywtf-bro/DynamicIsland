using System.IO.Compression;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

/// 圖片和 PDF 小工具。全部在自己的電腦上做；結果一律存成新檔案，不會動到原檔。
public static class FileTools
{
    static readonly HashSet<string> Pics = new([".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif"], StringComparer.OrdinalIgnoreCase);
    public static bool IsImage(string f) => Pics.Contains(Path.GetExtension(f)) && File.Exists(f);
    public static bool IsPdf(string f) => Path.GetExtension(f).Equals(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(f);

    /// 放在原檔旁邊；那裡不能寫就放到「下載」。同名時加編號，永遠不覆蓋。
    public static string Fresh(string source, string suffix, string ext)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(source))!; try { using (new FileStream(Path.Combine(dir, $".di-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { dir = DownloadService.Folder(); Directory.CreateDirectory(dir); }
        var name = Path.GetFileNameWithoutExtension(source); if (name.Length > 100) name = name[..100];
        for (int i = 1; ; i++) { var p = Path.Combine(dir, $"{name}{suffix}{(i > 1 ? $" {i}" : "")}{ext}"); if (!File.Exists(p) && !Directory.Exists(p)) return p; }
    }
    /// 做到一半失敗或取消時，不留下壞掉的檔案。
    static string Save(string path, Action<Stream> write) { try { using (var s = new FileStream(path, FileMode.CreateNew)) write(s); return path; } catch { try { File.Delete(path); } catch { } throw; } }

    // ───────── 圖片 ─────────
    /// 轉正（手機照片的方向寫在檔案資訊裡）並換成一般螢幕的顏色。
    public static BitmapSource Load(string file)
    {
        BitmapFrame f;
        try { using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); f = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0]; }
        catch (Exception e) when (e is not (IOException or UnauthorizedAccessException) || e is FileFormatException) // 壞掉的圖片，Windows 會丟出各式各樣的錯誤
        {
            var x = Path.GetExtension(file).ToLowerInvariant(); throw new FileToolException(x switch { ".heic" or ".heif" => "這台電腦還開不了 HEIC 照片，要先到 Microsoft Store 安裝「HEIF 影像延伸模組」", ".webp" => "這台電腦還開不了 WebP，要先到 Microsoft Store 安裝「WebP 影像延伸模組」", ".avif" => "這台電腦還開不了 AVIF，要先到 Microsoft Store 安裝「AV1 Video Extension」", _ => $"「{Path.GetFileName(file)}」打不開，可能壞了" });
        }
        BitmapSource b = f;
        try { if (f.ColorContexts is { Count: > 0 } c && f.Format != PixelFormats.Cmyk32) b = new ColorConvertedBitmap(f, c[0], new ColorContext(PixelFormats.Bgra32), PixelFormats.Bgra32); if (b is ColorConvertedBitmap) b = new CachedBitmap(b, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); } catch { b = f; }
        int turn = Orientation(f); if (turn is > 1 and <= 8)
        {
            var t = new TransformGroup(); if (turn is 2 or 4 or 5 or 7) t.Children.Add(new ScaleTransform(-1, 1)); double a = turn switch { 3 or 4 => 180, 5 or 8 => 270, 6 or 7 => 90, _ => 0 }; if (a != 0) t.Children.Add(new RotateTransform(a)); b = new TransformedBitmap(b, new MatrixTransform(t.Value));
        }
        b.Freeze(); return b;
    }
    static int Orientation(BitmapFrame f) { try { return f.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is ushort o ? o : 1; } catch { return 1; } }

    static BitmapSource Fit(BitmapSource b, int max)
    {
        double k = (double)max / Math.Max(b.PixelWidth, b.PixelHeight); if (k >= 1) return b; var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); int w = Math.Max(1, (int)Math.Round(b.PixelWidth * k)), h = Math.Max(1, (int)Math.Round(b.PixelHeight * k));
        using (var d = v.RenderOpen()) d.DrawImage(b, new(0, 0, w, h)); var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); r.Render(v); r.Freeze(); return r;
    }
    /// JPG 沒有透明，透明的地方變成白色。
    static BitmapSource Solid(BitmapSource b)
    {
        var a = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0); int w = a.PixelWidth, h = a.PixelHeight; var px = new byte[checked(w * h * 4)]; a.CopyPixels(px, w * 4, 0);
        for (int i = 0; i < px.Length; i += 4) { int k = px[i + 3]; if (k == 255) continue; for (int c = 0; c < 3; c++) px[i + c] = (byte)((px[i + c] * k + 255 * (255 - k)) / 255); px[i + 3] = 255; }
        var o = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4); o.Freeze(); return o;
    }
    static byte[] Jpeg(BitmapSource b, int quality) { var e = new JpegBitmapEncoder { QualityLevel = quality }; e.Frames.Add(BitmapFrame.Create(Solid(b))); var m = new MemoryStream(); e.Save(m); return m.ToArray(); }
    static byte[] Png(BitmapSource b) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); var m = new MemoryStream(); e.Save(m); return m.ToArray(); } // 不帶原本的檔案資訊，照片裡的拍攝地點也會拿掉

    public static readonly (string Name, int Quality, int Max)[] Levels = [("清楚", 85, 4096), ("一般", 75, 2560), ("最小", 60, 1600)];
    /// 壓縮後沒有比較小就回傳 null。
    public static string? Compress(string file, int quality, int max) { var d = Jpeg(Fit(Load(file), max), quality); if (d.Length >= new FileInfo(file).Length * .97) return null; return Save(Fresh(file, "（壓縮）", ".jpg"), s => s.Write(d)); }
    public static string Convert(string file, bool png) { var b = Load(file); var d = png ? Png(b) : Jpeg(b, 92); return Save(Fresh(file, "", png ? ".png" : ".jpg"), s => s.Write(d)); }

    // ───────── PDF ─────────
    /// 圖片和 PDF 混著放也可以，照順序接起來。
    public static string ToPdf(IReadOnlyList<string> files, Action<int>? step = null, CancellationToken ct = default) => Save(Fresh(files[0], files.Count > 1 ? "（合併）" : "", ".pdf"), s =>
    {
        using var w = new PdfWriter(s); int n = 0;
        foreach (var f in files) { ct.ThrowIfCancellationRequested(); step?.Invoke(n++); if (IsPdf(f)) { var p = new PdfFile(f); w.Add(p, Enumerable.Range(0, p.Pages.Count).ToArray(), ct); } else Picture(w, f); }
    });
    static void Picture(PdfWriter w, string file)
    {
        // 一般的 JPG 直接放進去，不重新壓縮，畫質完全不變
        if (Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jfif") { var raw = File.ReadAllBytes(file); if (JpegSize(raw) is { } z && Upright(file)) { w.AddImage(raw, z.W, z.H, z.Parts == 1, true); return; } }
        var b = Fit(Load(file), 3508); var j = Jpeg(b, 92); var solid = Solid(b); int bw = b.PixelWidth, bh = b.PixelHeight; var px = new byte[bw * bh * 4]; solid.CopyPixels(px, bw * 4, 0);
        bool gray = true; for (int i = 0; i < px.Length && gray; i += 4) gray = px[i] == px[i + 1] && px[i] == px[i + 2]; var flat = Flate(px, bw, bh, gray);
        if (flat.Length <= j.Length * 1.5) w.AddImage(flat, bw, bh, gray, false); else w.AddImage(j, bw, bh, false, true); // 截圖、文字用無損的，照片用 JPG
    }
    static bool Upright(string file) { try { using var s = File.OpenRead(file); var f = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0]; return Orientation(f) <= 1 && f.Format != PixelFormats.Cmyk32; } catch { return false; } }

    static (int W, int H, int Parts)? JpegSize(byte[] b)
    {
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return null;
        for (int i = 2; i + 9 < b.Length;)
        {
            if (b[i] != 0xFF) return null; int m = b[i + 1]; if (m == 0xFF) { i++; continue; } if (m is >= 0xD0 and <= 0xD9 or 1) { i += 2; continue; }
            if (m is 0xC0 or 0xC1 or 0xC2) return b[i + 4] == 8 && b[i + 9] is 1 or 3 ? (b[i + 7] << 8 | b[i + 8], b[i + 5] << 8 | b[i + 6], b[i + 9]) : null; i += 2 + (b[i + 2] << 8 | b[i + 3]);
        }
        return null;
    }
    static byte[] Flate(byte[] px, int w, int h, bool gray)
    {
        int c = gray ? 1 : 3, row = w * c; var last = new byte[row]; var now = new byte[row]; var sub = new byte[row]; var up = new byte[row]; var o = new MemoryStream();
        using (var z = new ZLibStream(o, CompressionLevel.Optimal, true)) for (int y = 0; y < h; y++)
            {
                for (int x = 0, i = y * w * 4; x < w; x++, i += 4) if (gray) now[x] = px[i]; else { now[x * 3] = px[i + 2]; now[x * 3 + 1] = px[i + 1]; now[x * 3 + 2] = px[i]; }
                long a = 0, b = 0; for (int x = 0; x < row; x++) { sub[x] = (byte)(now[x] - (x >= c ? now[x - c] : 0)); up[x] = (byte)(now[x] - last[x]); a += Math.Abs((int)(sbyte)sub[x]); b += Math.Abs((int)(sbyte)up[x]); }
                z.WriteByte((byte)(a < b ? 1 : 2)); z.Write(a < b ? sub : up); (last, now) = (now, last);
            }
        return o.ToArray();
    }

    public static int PageCount(string file) => new PdfFile(file).Pages.Count;
    /// 看懂「1-3, 5, 8-」這種寫法。寫錯時 Why 說明原因。
    public static (int[] Pages, string Why) ParsePages(string text, int count)
    {
        var o = new List<int>(); var t = Regex.Replace(string.Concat(text.Select(c => c is >= '０' and <= '９' ? (char)(c - 0xFEE0) : c)), "[頁第 ]", ""); t = Regex.Replace(t, "[到至~～－–—]", "-");
        foreach (var part in Regex.Split(t, "[,，、;；和]+").Where(p => p != ""))
        {
            var m = Regex.Match(part, @"^(\d{1,6})?(-)?(\d{1,6})?$"); if (!m.Success || !m.Groups[1].Success && !m.Groups[3].Success) return ([], $"看不懂「{part}」，要像 1-3, 5 這樣寫");
            int a = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 1, b = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : m.Groups[2].Success ? count : a;
            if (a < 1 || b < 1 || a > count || b > count) return ([], $"這個檔案只有 {count} 頁"); for (int i = a; a <= b ? i <= b : i >= b; i += a <= b ? 1 : -1) o.Add(i - 1); if (o.Count > 20000) return ([], "頁數太多了");
        }
        return o.Count == 0 ? ([], "要寫頁數，例如 1-3, 5") : ([.. o], "");
    }
    public static string Extract(string file, int[] pages, string label) => Save(Fresh(file, $"（第 {Regex.Replace(label.Trim(), "[\\\\/:*?\"<>|\\s]+", " ")} 頁）", ".pdf"), s => { using var w = new PdfWriter(s); var p = new PdfFile(file); if (pages.Any(i => i < 0 || i >= p.Pages.Count)) throw new FileToolException($"這個檔案只有 {p.Pages.Count} 頁"); w.Add(p, pages); });

    /// 用 Windows 內建的 PDF 功能畫成圖。只有一頁就是一張圖，好幾頁就放進一個資料夾。
    public static async Task<string> ToImages(string file, Action<int, int>? step, CancellationToken ct)
    {
        Windows.Data.Pdf.PdfDocument d; var raw = await File.ReadAllBytesAsync(file, ct); using var src = new MemoryStream(raw); using var ras = src.AsRandomAccessStream();
        try { d = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(ras); } catch (Exception) { throw new FileToolException(raw.AsSpan().IndexOf("/Encrypt"u8) >= 0 ? $"「{Path.GetFileName(file)}」要密碼才打得開" : $"「{Path.GetFileName(file)}」打不開，可能壞了"); }
        async Task One(uint i, string to)
        {
            using var p = d.GetPage(i); double k = 200 / 96.0, big = Math.Max(p.Size.Width, p.Size.Height) * k; if (big > 6000) k *= 6000 / big; var o = new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1, p.Size.Width * k), DestinationHeight = (uint)Math.Max(1, p.Size.Height * k) }; // 200 dpi，列印也夠清楚
            using var m = new Windows.Storage.Streams.InMemoryRandomAccessStream(); await p.RenderToStreamAsync(m, o); using var f = new FileStream(to, FileMode.CreateNew); m.Seek(0); await m.AsStreamForRead().CopyToAsync(f, ct);
        }
        if (d.PageCount == 1) { var one = Fresh(file, "", ".png"); await One(0, one); return one; }
        var dir = Fresh(file, "（圖片）", ""); Directory.CreateDirectory(dir); int wide = d.PageCount.ToString().Length;
        try { for (uint i = 0; i < d.PageCount; i++) { ct.ThrowIfCancellationRequested(); step?.Invoke((int)i, (int)d.PageCount); await One(i, Path.Combine(dir, $"第 {(i + 1).ToString().PadLeft(wide, '0')} 頁.png")); } }
        catch { try { Directory.Delete(dir, true); } catch { } throw; } // 剛剛自己建的資料夾，裡面只有做到一半的圖
        return dir;
    }
}
