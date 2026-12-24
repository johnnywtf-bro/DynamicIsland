using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

public enum Shine { None, Shadow, Glow }
public enum PopMove { Plain, Flash, Shake }

/// 動態島長什麼樣子。設定直接繼承它，所以現成的、自己存的、別人給的風格都是同一種東西，套用就是把每一項抄過去。
public class IslandStyle
{
    public string StyleName { get; set; } = "";
    // 顏色
    public string Accent { get; set; } = "";                            // 空白＝每頁自己的顏色
    public string Background { get; set; } = "#0A0A0C";
    public string Background2 { get; set; } = "";                       // 有填就是漸層
    public double Angle { get; set; } = 90;                             // 漸層方向：0 往右、90 往下
    public string TextColor { get; set; } = "";                         // 空白＝看底色自動挑
    public double Opacity { get; set; } = 100;
    // 底圖
    public string Picture { get; set; } = "";                           // backgrounds 資料夾裡的檔名
    public double PictureDim { get; set; } = 45;
    public double PictureSpot { get; set; } = 50;                       // 取圖片的上面還是下面
    // 形狀
    public double Round { get; set; } = 28;
    public string EdgeColor { get; set; } = "";
    public double EdgeWidth { get; set; } = 1;
    public Shine Shine { get; set; }
    public string ShineColor { get; set; } = "";                        // 空白＝跟著重點色
    public double ShineSize { get; set; } = 50;
    // 字
    public string Font { get; set; } = "";
    public int Bold { get; set; }                                       // -1 細、0 標準、1 粗
    // 動畫
    public double Speed { get; set; } = 100;
    public double Bounce { get; set; } = 50;
    public PopMove PopMove { get; set; }

    static readonly PropertyInfo[] All = typeof(IslandStyle).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
    public void CopyTo(IslandStyle to) { foreach (var p in All) p.SetValue(to, p.GetValue(this)); }
    public IslandStyle Copy() { var s = new IslandStyle(); CopyTo(s); return s; }
    /// 名字不算，其他每一項都一樣。
    public bool Same(IslandStyle o) => All.Where(p => p.Name != nameof(StyleName)).All(p => Equals(p.GetValue(this), p.GetValue(o)));

    /// 檔案可能是別人給的或手改的：超出範圍的拉回來，看不懂的當成沒填。
    public void Clean()
    {
        string C(string? s, string bad = "") => s is { Length: > 0 and < 10 } && Regex.IsMatch(s, "^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$") ? s : bad; double N(double v, double a, double b, double bad) => double.IsFinite(v) ? Math.Clamp(v, a, b) : bad;
        StyleName = (StyleName ?? "").Trim(); if (StyleName.Length > 16) StyleName = StyleName[..16]; (Accent, Background, Background2, TextColor, EdgeColor, ShineColor) = (C(Accent), C(Background, "#0A0A0C"), C(Background2), C(TextColor), C(EdgeColor), C(ShineColor));
        (Angle, Opacity, PictureDim, PictureSpot) = (N(Angle, 0, 360, 90), N(Opacity, 20, 100, 100), N(PictureDim, 0, 90, 45), N(PictureSpot, 0, 100, 50)); (Round, EdgeWidth, ShineSize, Speed, Bounce) = (N(Round, 0, 40, 28), N(EdgeWidth, 0, 4, 1), N(ShineSize, 10, 100, 50), N(Speed, 50, 200, 100), N(Bounce, 0, 100, 50)); Bold = Math.Clamp(Bold, -1, 1);
        if (!Enum.IsDefined(Shine)) Shine = Shine.None; if (!Enum.IsDefined(PopMove)) PopMove = PopMove.Plain;
        Font ??= ""; if (Font.Length > 80 || Font.IndexOfAny(['\\', '/', '#', ':', ',']) >= 0) Font = ""; // 字型名稱可以寫成網路路徑，別人給的檔案不能這樣連出去
        if (!Pictures.IsOurs(Picture)) Picture = "";
    }

    public static readonly IslandStyle[] Ready =
    [
        new() { StyleName = "極簡黑" },
        new() { StyleName = "半透明", Background = "#2A3346", Background2 = "#141A28", Angle = 90, Opacity = 85, EdgeColor = "#5CFFFFFF" },
        new() { StyleName = "淺色", Background = "#F7F7FA", EdgeColor = "#24000000", Shine = Shine.Shadow, ShineSize = 40 },
        new() { StyleName = "霓虹", Background = "#0B0614", Background2 = "#24103F", Angle = 45, Accent = "#FF4FD8", EdgeColor = "#00E5FF", EdgeWidth = 1.5, Shine = Shine.Glow, ShineColor = "#00E5FF", ShineSize = 70, PopMove = PopMove.Flash },
        new() { StyleName = "粉彩", Background = "#FFE3EC", Background2 = "#DFE6FF", Angle = 45, Accent = "#C2447E", EdgeColor = "#66FFFFFF", Round = 34, Shine = Shine.Shadow, ShineSize = 40, Bounce = 80 },
        new() { StyleName = "像素風", Background = "#101418", Accent = "#39FF7A", TextColor = "#D2FFE0", Round = 2, EdgeColor = "#39FF7A", EdgeWidth = 2, Font = "Consolas", Bounce = 0, Speed = 150, PopMove = PopMove.Flash },
        new() { StyleName = "夕陽", Background = "#3B1145", Background2 = "#A63D2F", Angle = 90, Accent = "#FFC857" },
        new() { StyleName = "海洋", Background = "#04263A", Background2 = "#0B5C6E", Angle = 90, Accent = "#7CF3E0", EdgeColor = "#407CF3E0" },
        new() { StyleName = "咖啡", Background = "#2B1D14", Accent = "#E8B27A", TextColor = "#FFF3E4", Round = 20, EdgeColor = "#40E8B27A" }
    ];

    // ───────── 分享 ─────────
    sealed class Pack { public string What { get; set; } = ""; public int Version { get; set; } = 1; public IslandStyle? Style { get; set; } public string Image { get; set; } = ""; }
    public const string Ext = ".islandstyle"; const string Mark = "DynamicIsland style"; const int MaxFile = 12_000_000;
    /// 只有樣子，不含任何設定、捷徑或按鈕。底圖一起包進去。
    public static void Export(IslandStyle s, string file)
    {
        var img = ""; if (s.Picture != "" && File.Exists(Pictures.At(s.Picture))) img = System.Convert.ToBase64String(File.ReadAllBytes(Pictures.At(s.Picture)));
        var tmp = file + ".tmp"; File.WriteAllText(tmp, JsonSerializer.Serialize(new Pack { What = Mark, Style = s.Copy(), Image = img }, Settings.Json)); File.Move(tmp, file, true);
    }
    /// 讀不懂就丟 FileToolException，訊息可以直接給人看。
    public static IslandStyle Import(string file)
    {
        if (new FileInfo(file) is { Exists: true, Length: > MaxFile }) throw new FileToolException("這個檔案太大，不像是風格檔"); Pack? p;
        try { p = JsonSerializer.Deserialize<Pack>(File.ReadAllText(file), Settings.Json); } catch (Exception e) when (e is JsonException or NotSupportedException) { throw new FileToolException("看不懂這個檔案，它不是動態島的風格檔"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new FileToolException("這個檔案打不開"); }
        if (p?.What != Mark || p.Style is not { } s) throw new FileToolException("這不是動態島的風格檔"); s.Picture = "";
        if (p.Image is { Length: > 0 }) try { using var m = new MemoryStream(System.Convert.FromBase64String(p.Image)); s.Picture = Pictures.Add(m); } catch (Exception e) when (e is FormatException or FileToolException) { throw new FileToolException("風格檔裡的底圖壞掉了"); }
        s.Clean(); if (s.StyleName == "") s.StyleName = "別人給的"; return s;
    }
}

/// 底圖。重新存成自己的一份，原本的檔案搬走或刪掉都沒關係。
public static class Pictures
{
    static string Dir => Settings.ReadOnly ? Path.Combine(Path.GetTempPath(), "DynamicIsland", "test-backgrounds") : Path.Combine(Settings.Dir, "backgrounds");
    public static string At(string name) => Path.Combine(Dir, name);
    public static bool IsOurs(string? name) => name is { Length: > 0 } && Regex.IsMatch(name, "^[0-9a-f]{16}\\.jpg$");
    public static string Add(string file) { try { using var f = File.OpenRead(file); return Add(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new FileToolException("這張圖片打不開"); } }
    public static string Add(Stream s)
    {
        try
        {
            BitmapSource b = BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0]; // 先只看大小，太大的不要解開
             if ((long)b.PixelWidth * b.PixelHeight > 120_000_000) throw new FileToolException("這張圖片太大了");
            int turn = 0; try { if (b.Metadata is BitmapMetadata m && m.GetQuery("/app1/ifd/{ushort=274}") is ushort o) turn = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 }; } catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException or IOException) { } // 手機照片的方向
            double k = Math.Min(1, 1600.0 / Math.Min(b.PixelWidth, b.PixelHeight * 1.0)); if (Math.Max(b.PixelWidth, b.PixelHeight) * k > 4000) k = 4000.0 / Math.Max(b.PixelWidth, b.PixelHeight); var t = new TransformGroup(); t.Children.Add(new ScaleTransform(k, k)); if (turn != 0) t.Children.Add(new RotateTransform(turn)); b = new FormatConvertedBitmap(new TransformedBitmap(b, t), PixelFormats.Bgr24, null, 0);
            var j = new JpegBitmapEncoder { QualityLevel = 90 }; j.Frames.Add(BitmapFrame.Create(b)); using var o2 = new MemoryStream(); j.Save(o2); var raw = o2.ToArray(); var name = System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(raw))[..16].ToLowerInvariant() + ".jpg";
            Directory.CreateDirectory(Dir); if (!File.Exists(At(name))) File.WriteAllBytes(At(name), raw); return name;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException or InvalidOperationException or NullReferenceException) { throw new FileToolException("這張圖片讀不懂"); } // 內容太短或亂掉時，Windows 的解碼器會丟空值錯誤
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new FileToolException("底圖存不進去"); }
    }
    /// 沒有任何風格在用的就刪掉。只認自己取的檔名，不會碰到別的檔案。
    public static void Tidy(IEnumerable<string> used)
    {
        if (!Directory.Exists(Dir)) return; var keep = used.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(Dir, "*.jpg")) if (IsOurs(Path.GetFileName(f)) && !keep.Contains(Path.GetFileName(f))) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// 從風格算出實際要用的顏色。文字一定看得清楚：自己挑的字色和底色太接近時，改用自動的。
public sealed record Shade(Color Base, Color Ink, Color Dim, Color Track, Color Card, Color CardHot, Color Edge, Color? Accent, Color Glow, bool Light, Brush Back)
{
    public static Color Of(string s, Color bad) { try { return s == "" ? bad : (Color)ColorConverter.ConvertFromString(s); } catch (FormatException) { return bad; } }
    public static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
    static Color With(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
    public static double Lum(Color c) { double F(byte b) { double v = b / 255.0; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); } return .2126 * F(c.R) + .7152 * F(c.G) + .0722 * F(c.B); }
    public static double Contrast(Color a, Color b) { double x = Lum(a), y = Lum(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05); }
    public static readonly Color White = Color.FromRgb(0xF5, 0xF5, 0xF7), Black = Color.FromRgb(0x17, 0x17, 0x1B);
    /// 放在這個顏色上面，用深字還是淺字。
    public static Color Over(Color c) => Contrast(c, Black) >= Contrast(c, White) ? Color.FromRgb(0x0A, 0x0A, 0x0C) : White;

    /// k＝一個單位是幾個像素，底圖先縮到剛好的大小，動畫時就不用每一格都縮放。
    public static Shade Make(IslandStyle s, double k = 1, bool small = false)
    {
        Color a = With(Of(s.Background, Color.FromRgb(10, 10, 12)), 255), b = s.Background2 == "" ? a : With(Of(s.Background2, a), 255), avg = Mix(a, b, .5); byte alpha = (byte)Math.Clamp(s.Opacity * 2.55, 40, 255); Brush back; bool pic = false;
        if (s.Picture != "" && Baked(s, k, small) is { } bake) { (back, avg, pic) = (new ImageBrush(bake.Image) { Stretch = small ? Stretch.UniformToFill : Stretch.None, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Top, Opacity = alpha / 255.0 }, bake.Average, true); a = b = avg; }
        else if (a != b) { double r = s.Angle * Math.PI / 180, x = Math.Cos(r) / 2, y = Math.Sin(r) / 2; back = new LinearGradientBrush(With(a, alpha), With(b, alpha), new Point(.5 - x, .5 - y), new Point(.5 + x, .5 + y)); } else back = new SolidColorBrush(With(a, alpha));
        back.Freeze(); double Worst(Color c) => Math.Min(Contrast(c, a), Math.Min(Contrast(c, b), Contrast(c, avg)));
        var ink = Worst(White) >= Worst(Black) ? White : Black; if (s.TextColor != "" && With(Of(s.TextColor, ink), 255) is var mine && Worst(mine) >= 2.6) ink = mine; bool light = Lum(ink) < Lum(avg);
        var dim = Mix(ink, avg, .36); for (int i = 0; i < 6 && Worst(dim) < 3.2; i++) dim = Mix(dim, ink, .25);
        Color? accent = s.Accent == "" ? null : With(Of(s.Accent, ink), 255); if (accent is { } c2 && Contrast(c2, avg) < 1.7) accent = Mix(c2, ink, .5);
        Color cover = light ? Colors.White : Colors.Black;
        return new(avg, ink, dim, With(ink, light ? (byte)0x33 : (byte)0x3A), pic ? With(cover, 0x59) : With(ink, light ? (byte)0x12 : (byte)0x1C), pic ? With(cover, 0x8C) : With(ink, light ? (byte)0x24 : (byte)0x2E), s.EdgeColor == "" ? With(ink, 0x26) : Of(s.EdgeColor, White), accent, s.Shine == Shine.Shadow ? Colors.Black : s.ShineColor != "" ? With(Of(s.ShineColor, ink), 255) : accent ?? Color.FromRgb(0x5A, 0xC8, 0xFA), light, back);
    }

    static (string Key, BitmapSource? Image) raw;
    /// 只解到用得到的大小，拉「調暗」的時候才不會每一下都重新解一張大圖。
    static BitmapSource Decoded(string name, double w, double h)
    {
        string key = $"{name}|{w}|{h}"; if (raw.Key == key && raw.Image is { } hit) return hit; int pw, ph; using (var f = File.OpenRead(Pictures.At(name))) { var d = BitmapDecoder.Create(f, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0]; (pw, ph) = (d.PixelWidth, d.PixelHeight); }
        var img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; img.DecodePixelWidth = Math.Clamp((int)Math.Ceiling(pw * Math.Max(w / pw, h / ph)), 1, pw); img.UriSource = new Uri(Pictures.At(name)); img.EndInit(); img.Freeze(); raw = (key, img); return img;
    }
    static (string Key, (BitmapSource Image, Color Average)? Got) last, lastSmall;
    static (BitmapSource Image, Color Average)? Baked(IslandStyle s, double k, bool small)
    {
        string key = $"{s.Picture}|{s.PictureDim}|{s.PictureSpot}|{k}"; var hit = small ? lastSmall : last; if (hit.Key == key) return hit.Got; (BitmapSource, Color)? made = null;
        try
        {
            double W = small ? 150 : 500, H = small ? 60 : 440; var img = Decoded(s.Picture, W * k, H * k);
            double f = Math.Max(W / img.PixelWidth, H / img.PixelHeight), w = img.PixelWidth * f, h = img.PixelHeight * f; var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
            using (var dc = v.RenderOpen()) { dc.DrawImage(img, new((W - w) / 2, (H - h) * s.PictureSpot / 100, w, h)); dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(s.PictureDim * 2.55), 0, 0, 0)), null, new(0, 0, W, H)); }
            var t = new RenderTargetBitmap((int)Math.Ceiling(W * k), (int)Math.Ceiling(H * k), 96 * k, 96 * k, PixelFormats.Pbgra32); t.Render(v); var px = new int[t.PixelWidth * t.PixelHeight]; t.CopyPixels(px, t.PixelWidth * 4, 0); var flat = BitmapSource.Create(t.PixelWidth, t.PixelHeight, 96 * k, 96 * k, PixelFormats.Bgr32, null, px, t.PixelWidth * 4); flat.Freeze();
            long R = 0, G = 0, B = 0; int n = 0; for (int i = 0; i < px.Length; i += 37, n++) { R += px[i] >> 16 & 255; G += px[i] >> 8 & 255; B += px[i] & 255; } made = (flat, Color.FromRgb((byte)(R / n), (byte)(G / n), (byte)(B / n)));
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException) { Log.Write("底圖", e); }
        if (small) lastSmall = (key, made); else last = (key, made); return made;
    }
}
