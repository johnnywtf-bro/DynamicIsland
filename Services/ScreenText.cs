using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace DynamicIsland.Services;

/// 用 Windows 內建的文字辨識，免費、不上網。看得懂哪些語言，取決於電腦裝了哪些語言套件。
public static class ScreenText
{
    public static List<(string Tag, string Name)> Languages() { try { return OcrEngine.AvailableRecognizerLanguages.Select(l => (l.LanguageTag, l.NativeName)).ToList(); } catch { return []; } }

    /// px 是 0x00RRGGBB。沒有可用的語言時丟 InvalidOperationException。
    public static async Task<string> Read(int[] px, int w, int h, string tag)
    {
        var engine = (tag != "" ? OcrEngine.TryCreateFromLanguage(new Language(tag)) : null) ?? OcrEngine.TryCreateFromUserProfileLanguages()
            ?? (OcrEngine.AvailableRecognizerLanguages.FirstOrDefault() is { } any ? OcrEngine.TryCreateFromLanguage(any) : null)
            ?? throw new InvalidOperationException("這台電腦還沒有文字辨識。到「Windows 設定 › 時間與語言 › 語言」，在你的語言裡安裝「光學字元辨識」就能用。");
        // 小字放大後認得比較準
        int k = Math.Clamp((int)Math.Min(OcrEngine.MaxImageDimension / (double)Math.Max(w, h), 1200.0 / Math.Max(1, h)), 1, 3);
        int W = w * k, H = h * k; var big = new byte[W * H * 4];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                // 雙線性內插，邊緣不會變成鋸齒
                double fx = Math.Clamp((x + .5) / k - .5, 0, w - 1), fy = Math.Clamp((y + .5) / k - .5, 0, h - 1); int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1); double ax = fx - x0, ay = fy - y0;
                int a = px[y0 * w + x0], b = px[y0 * w + x1], c = px[y1 * w + x0], d = px[y1 * w + x1], o = (y * W + x) * 4;
                for (int s = 0; s < 3; s++) { int sh = s * 8; big[o + s] = (byte)(((a >> sh & 255) * (1 - ax) + (b >> sh & 255) * ax) * (1 - ay) + ((c >> sh & 255) * (1 - ax) + (d >> sh & 255) * ax) * ay); }
                big[o + 3] = 255;
            }
        using var bmp = SoftwareBitmap.CreateCopyFromBuffer(big.AsBuffer(), BitmapPixelFormat.Bgra8, W, H, BitmapAlphaMode.Ignore);
        var r = await engine.RecognizeAsync(bmp); return string.Join("\n", r.Lines.Select(l => Tidy(l.Text)));
    }

    /// 辨識結果的中文字之間會夾空白，拿掉；英文單字之間的要留。
    public static string Tidy(string s) => Regex.Replace(s, @"(?<=[\u2E80-\u9FFF\uF900-\uFAFF\uFF00-\uFFEF]) (?=[\u2E80-\u9FFF\uF900-\uFAFF\uFF00-\uFFEF])", "").Trim();
}
