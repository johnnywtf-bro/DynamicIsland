using System.Globalization;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// 搜尋框裡的算數和單位換算。看不懂就回傳 null，不會亂猜。
public static class Calc
{
    public static string Num(double v) => Math.Abs(v) is >= 1e15 or (> 0 and < 1e-6) ? v.ToString("0.######E+0", CultureInfo.InvariantCulture) : Math.Round(v, Math.Abs(v) >= 1 ? 8 : 12).ToString("#,0.############", CultureInfo.InvariantCulture);
    static string Plain(string s) => string.Concat(s.Trim().Select(c => c is >= '！' and <= '～' ? (char)(c - 0xFEE0) : c == '　' ? ' ' : c)).ToLowerInvariant();

    // ── 算數 ──
    /// Note 是要提醒使用者的事（例如角度的單位）。
    public static (double Value, string Note)? Eval(string text)
    {
        var s = Plain(text).Replace('×', '*').Replace('÷', '/').Replace('−', '-').Replace("**", "^").Replace("π", "pi").Replace("根號", "sqrt").TrimEnd('=', ' ', '?');
        s = Regex.Replace(s, @"(?<=\d),(?=\d{3}(?!\d))", "");
        if (!s.Any(char.IsDigit) && !s.Contains("pi") || !Regex.IsMatch(s, @"[-+*/^%(]") || Regex.IsMatch(s, @"^\s*-?[\d.]+\s*$")) return null;
        try { var p = new Parser(s); double v = p.All(); return double.IsFinite(v) ? (v, p.Trig ? "角度用「度」計算" : "") : null; } catch (FormatException) { return null; }
    }

    sealed class Parser(string s)
    {
        int i, deep; bool percent; public bool Trig;
        public double All() { var v = Sum(); Skip(); if (i < s.Length) throw new FormatException(); return v; }
        void Skip() { while (i < s.Length && s[i] == ' ') i++; }
        bool Eat(char c) { Skip(); if (i < s.Length && s[i] == c) { i++; return true; } return false; }
        double Sum()
        {
            if (++deep > 60) throw new FormatException(); var v = Product();
            while (true) { bool add = Eat('+'); if (!add && !Eat('-')) { deep--; return v; } percent = false; var r = Product(); if (percent) r *= v; percent = false; v += add ? r : -r; } // 100+10% 當成加一成
        }
        double Product()
        {
            var v = Unary();
            while (true)
            {
                if (Eat('*')) { v *= Unary(); percent = false; } else if (Eat('/')) { v /= Unary(); percent = false; }
                else if (Eat('%')) { Skip(); if (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '(')) { v %= Unary(); percent = false; } else { v /= 100; percent = true; } }
                else return v;
            }
        }
        double Unary() { if (++deep > 60) throw new FormatException(); var v = Eat('-') ? -Unary() : Eat('+') ? Unary() : Power(); deep--; return v; }
        double Power() { var v = Atom(); return Eat('^') ? Math.Pow(v, Unary()) : v; }
        double Atom()
        {
            if (Eat('(')) { var v = Sum(); if (!Eat(')')) throw new FormatException(); return v; }
            Skip(); int a = i; while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.')) i++;
            if (i > a) return double.Parse(s.AsSpan(a, i - a), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            while (i < s.Length && char.IsAsciiLetter(s[i])) i++; var f = s[a..i]; if (f == "pi") return Math.PI; if (f == "e") return Math.E; if (f == "") throw new FormatException();
            Skip(); if (i >= s.Length || s[i] != '(' && f != "sqrt") throw new FormatException(); var x = Atom(); const double d = Math.PI / 180; if (f is "sin" or "cos" or "tan") Trig = true;
            return f switch { "sqrt" => Math.Sqrt(x), "abs" => Math.Abs(x), "ln" => Math.Log(x), "log" => Math.Log10(x), "round" => Math.Round(x, MidpointRounding.AwayFromZero), "sin" => Math.Round(Math.Sin(x * d), 14), "cos" => Math.Round(Math.Cos(x * d), 14), "tan" => Math.Abs(Math.Cos(x * d)) < 1e-14 ? double.NaN : Math.Round(Math.Tan(x * d), 14), _ => throw new FormatException() };
        }
    }

    // ── 單位 ──
    /// Factor 是換成同類基本單位的倍數；溫度另外算。
    sealed record Unit(string Kind, string Name, double Factor, string Alias);
    static readonly Unit[] Units =
    [
        new("長度", "公里", 1000, "公里 km"), new("長度", "公尺", 1, "公尺 米 m"), new("長度", "公分", .01, "公分 厘米 cm"), new("長度", "公釐", .001, "公釐 毫米 mm"), new("長度", "英里", 1609.344, "英里 英哩 哩 mile miles mi"), new("長度", "英尺", .3048, "英尺 英呎 呎 ft feet foot"), new("長度", "英吋", .0254, "英吋 英寸 吋 inch inches in \""), new("長度", "碼", .9144, "碼 yd yard yards"), new("長度", "台尺", 10.0 / 33, "台尺 臺尺"),
        new("重量", "公斤", 1, "公斤 千克 kg"), new("重量", "公克", .001, "公克 克 g"), new("重量", "毫克", 1e-6, "毫克 mg"), new("重量", "公噸", 1000, "公噸 噸 ton tons"), new("重量", "磅", .45359237, "磅 lb lbs pound pounds"), new("重量", "盎司", .028349523125, "盎司 oz"), new("重量", "台斤", .6, "台斤 臺斤 斤"), new("重量", "台兩", .0375, "台兩 臺兩 兩"),
        new("面積", "平方公尺", 1, "平方公尺 平方米 m2 m²"), new("面積", "坪", 400.0 / 121, "坪"), new("面積", "公頃", 10000, "公頃 ha"), new("面積", "平方公里", 1e6, "平方公里 km2 km²"), new("面積", "平方英尺", .09290304, "平方英尺 平方呎 ft2 sqft"), new("面積", "英畝", 4046.8564224, "英畝 acre acres"), new("面積", "甲", 9699.173553719, "甲"),
        new("容量", "公升", 1, "公升 升 l"), new("容量", "毫升", .001, "毫升 ml cc"), new("容量", "加侖（美制）", 3.785411784, "加侖 gal gallon gallons"), new("容量", "杯（240 毫升）", .24, "杯 cup cups"),
        new("速度", "公里／小時", 1 / 3.6, "公里/小時 時速 km/h kmh kph"), new("速度", "公尺／秒", 1, "公尺/秒 m/s"), new("速度", "英里／小時", .44704, "英里/小時 mph"), new("速度", "節", 1852 / 3600.0, "節 knot knots"),
        new("容量（檔案）", "KB", 1024, "kb"), new("容量（檔案）", "MB", 1048576, "mb"), new("容量（檔案）", "GB", 1073741824, "gb"), new("容量（檔案）", "TB", 1099511627776, "tb"), new("容量（檔案）", "位元組", 1, "byte bytes 位元組"),
        new("時間", "秒", 1, "秒 秒鐘 s sec"), new("時間", "分鐘", 60, "分鐘 分 min mins"), new("時間", "小時", 3600, "小時 鐘頭 h hr hrs"), new("時間", "天", 86400, "天 日 day days"), new("時間", "週", 604800, "週 星期 week weeks"),
        new("溫度", "°C", 0, "攝氏 °c c 度c 攝氏度"), new("溫度", "°F", 0, "華氏 °f f 度f 華氏度"), new("溫度", "K", 0, "k kelvin 絕對溫度")
    ];
    static readonly Dictionary<string, Unit> Names = Units.SelectMany(u => u.Alias.Split(' ').Select(a => (a, u))).ToDictionary(x => x.a, x => x.u);
    static readonly Dictionary<string, string[]> Usual = new() { ["公里"] = ["英里"], ["公尺"] = ["英尺", "台尺"], ["公分"] = ["英吋", "英尺"], ["公釐"] = ["公分", "英吋"], ["公斤"] = ["磅", "台斤"], ["公克"] = ["盎司", "公斤"], ["坪"] = ["平方公尺"], ["公升"] = ["毫升", "加侖（美制）"], ["毫升"] = ["公升", "杯（240 毫升）"], ["公里／小時"] = ["公尺／秒", "英里／小時"], ["平方公尺"] = ["坪"], ["分鐘"] = ["小時", "秒"], ["秒"] = ["分鐘", "小時"], ["小時"] = ["分鐘", "天"], ["天"] = ["小時", "週"], ["MB"] = ["GB", "KB"], ["GB"] = ["MB", "TB"], ["°C"] = ["°F"], ["K"] = ["°C"] };

    public static List<(string Value, string Info)> Convert(string text)
    {
        var o = new List<(string, string)>(); var m = Regex.Match(Plain(text).TrimEnd('?', ' '), @"^(-?[\d.,]+)\s*(.+)$");
        if (!m.Success || !double.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return o;
        var rest = m.Groups[2].Value.Trim();
        if (Names.TryGetValue(rest, out var only))
        {
            foreach (var to in Usual.GetValueOrDefault(only.Name) ?? [Units.First(u => u.Kind == only.Kind && u != only).Name]) Add(only, Units.First(u => u.Name == to)); return o;
        }
        foreach (var a in Names.Keys.Where(k => rest.StartsWith(k)).OrderByDescending(k => k.Length))
        {
            var tail = rest[a.Length..]; if (char.IsAsciiLetterOrDigit(a[^1]) && tail != "" && char.IsAsciiLetterOrDigit(tail[0])) continue; // 「5 min」不能看成「5 m」
            var t = Regex.Replace(tail, @"^\s*(等於|換算成|換算|換成|轉換成|轉換|轉成|換|轉|是|to\b|=|->|→|in\s+(?=\S))?\s*(幾|多少)?\s*", "").Trim();
            if (Names.TryGetValue(t, out var to) && to.Kind == Names[a].Kind && to != Names[a]) { Add(Names[a], to); return o; }
        }
        return o;
        void Add(Unit a, Unit b)
        {
            double v = a.Kind == "溫度" ? FromK(b.Name, a.Name switch { "°C" => n + 273.15, "°F" => (n + 459.67) * 5 / 9, _ => n }) : n * a.Factor / b.Factor;
            static double FromK(string u, double k) => u switch { "°C" => k - 273.15, "°F" => k * 9 / 5 - 459.67, _ => k };
            v = v == 0 ? 0 : Math.Round(v, Math.Clamp(5 - (int)Math.Floor(Math.Log10(Math.Abs(v))), 0, 12)); o.Add(($"{Num(v)} {b.Name}", $"{Num(n)} {a.Name}{(a.Kind == "容量（檔案）" ? "（1024 進位）" : "")}"));
        }
    }
}
