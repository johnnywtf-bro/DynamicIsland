using System.Text.RegularExpressions;
using System.Windows.Media;

namespace DynamicIsland.Services;

public enum ClipSort { Plain, Url, Color, Path, Foreign }

/// 看複製的內容是什麼，好決定要給哪個按鈕。
public static class ClipKind
{
    public static ClipSort Of(string? text)
    {
        var s = text?.Trim() ?? ""; if (s == "" || s.Length > 5000) return ClipSort.Plain;
        if (Link(s) != null) return ClipSort.Url;
        if (ColorOf(s) != null) return ClipSort.Color;
        if (Regex.IsMatch(s, @"^""?[A-Za-z]:\\[^\r\n]*$") && (File.Exists(s.Trim('"')) || Directory.Exists(s.Trim('"')))) return ClipSort.Path;
        int latin = s.Count(char.IsAsciiLetter), kana = s.Count(c => c is >= '\u3040' and <= '\u30FF'), hangul = s.Count(c => c is >= '\uAC00' and <= '\uD7AF'), han = s.Count(c => c is >= '\u4E00' and <= '\u9FFF');
        if (kana >= 3 || hangul >= 3) return ClipSort.Foreign;
        // 至少四個英文字、幾乎沒有中文，而且不像程式碼
        return han * 10 < latin && Regex.Matches(s, @"\b[A-Za-z]{2,}\b").Count >= 4 && latin > s.Length * .65 && !Regex.IsMatch(s, @"[{};<>\\|=_$]|\w\(|//|\s--?\w") ? ClipSort.Foreign : ClipSort.Plain;
    }

    /// 只認 http 和 https，其他協定不會幫忙打開。
    public static string? Link(string s)
    {
        s = s.Trim(); if (s.Any(char.IsWhiteSpace) || s.Length > 4000) return null; if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = "https://" + s;
        return Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Contains('.') ? u.AbsoluteUri : null;
    }

    public static Color? ColorOf(string s)
    {
        s = s.Trim(); var h = Regex.Match(s, "^#([0-9a-fA-F]{6}|[0-9a-fA-F]{3})$");
        if (h.Success) { var x = h.Groups[1].Value; if (x.Length == 3) { if (x.All(char.IsAsciiDigit)) return null; x = string.Concat(x.Select(c => $"{c}{c}")); } return Color.FromRgb(Convert.ToByte(x[..2], 16), Convert.ToByte(x[2..4], 16), Convert.ToByte(x[4..], 16)); } // 「#123」多半是編號，不當成顏色
        var r = Regex.Match(s, @"^rgba?\(\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*([,/][^)]*)?\)$", RegexOptions.IgnoreCase); if (!r.Success) return null;
        var v = Enumerable.Range(1, 3).Select(i => int.Parse(r.Groups[i].Value)).ToArray(); return v.Any(x => x > 255) ? null : Color.FromRgb((byte)v[0], (byte)v[1], (byte)v[2]);
    }
    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    public static string Rgb(Color c) => $"rgb({c.R}, {c.G}, {c.B})";
}
