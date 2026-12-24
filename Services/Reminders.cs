using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

public enum Repeat { None, Daily, Weekdays, Weekly }

public sealed class Reminder
{
    public string Text { get; set; } = ""; public DateTime At { get; set; } public Repeat Repeat { get; set; }
    public int Early { get; set; }          // 提早幾分鐘先提醒一次
    public bool EarlyDone { get; set; } public bool Done { get; set; }

    /// 到時間了就回傳要顯示的文字。重複的會自動排到下一次。
    public string? Check(DateTime now)
    {
        if (Done) return null;
        if (now >= At)
        {
            var late = now - At; var when = At; EarlyDone = false;
            if (Repeat == Repeat.None) Done = true; else do At = Next(At); while (At <= now);
            if (late > TimeSpan.FromMinutes(10)) return Repeat == Repeat.None ? $"錯過了 {when:M/d HH:mm} 的提醒" : null; // 電腦沒開時錯過的課表就不補了
            return "時間到了";
        }
        if (Early > 0 && !EarlyDone && now >= At.AddMinutes(-Early)) { EarlyDone = true; return "還有 " + Left(At - now); }
        return null;
    }
    DateTime Next(DateTime t)
    {
        if (Repeat == Repeat.Weekly) return t.AddDays(7);
        do t = t.AddDays(1); while (Repeat == Repeat.Weekdays && (t.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday));
        return t;
    }
    public static string Left(TimeSpan t) => t.TotalDays >= 1 ? $"{(int)t.TotalDays} 天 {t.Hours} 小時" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} 小時 {t.Minutes} 分" : $"{Math.Max(1, (int)Math.Ceiling(t.TotalMinutes))} 分鐘";
}

/// 從一句話裡找出時間：「明天下午三點 交作業」「每週三 9:10 影像處理」「20分鐘後 關火」
public static class WhenParser
{
    const string Num = "[0-9０-９]{1,2}|[二三四五]?十[一二三四五六七八九]?|[一二兩三四五六七八九]";
    static int N(string s)
    {
        s = s.Normalize(System.Text.NormalizationForm.FormKC); if (int.TryParse(s, out var i)) return i;
        int D(char c) => c == '兩' ? 2 : "零一二三四五六七八九".IndexOf(c); int at = s.IndexOf('十');
        return at < 0 ? D(s[0]) : (at == 0 ? 1 : D(s[0])) * 10 + (at + 1 < s.Length ? D(s[at + 1]) : 0);
    }

    public static (string Text, DateTime At, Repeat Repeat, bool Found) Parse(string s, DateTime now)
    {
        var rest = s; bool found = false, timed = false; var day = now.Date; var rep = Repeat.None; bool dayGiven = false; int? week = null;
        Match? Take(string p) { var m = Regex.Match(rest, p); if (!m.Success) return null; rest = rest.Remove(m.Index, m.Length).Insert(m.Index, " "); found = true; return m; }

        if (Take($@"({Num}|[0-9]{{3}}|半)\s*(?:個)?\s*(分鐘|分|小時|鐘頭|天)\s*[後后]") is { } rel)
        {
            var u = rel.Groups[2].Value; double n = rel.Groups[1].Value == "半" ? .5 : rel.Groups[1].Value.Length == 3 && int.TryParse(rel.Groups[1].Value, out var big) ? big : N(rel.Groups[1].Value);
            var t = u[0] == '分' ? now.AddMinutes(n) : u == "天" ? now.AddDays(n) : now.AddHours(n); return (Clean(rest), Trim(t), Repeat.None, true);
        }
        if (Take("每(?:個)?(?:週|周|星期|禮拜)([一二三四五六日天])") is { } ew) { rep = Repeat.Weekly; week = Day(ew.Groups[1].Value); }
        else if (Take("每(?:個)?(?:平日|上班日|上課日)|平日") != null) rep = Repeat.Weekdays;
        else if (Take("每天|每日") != null) rep = Repeat.Daily;
        else if (Take("大後天") != null) { day = day.AddDays(3); dayGiven = true; }
        else if (Take("後天") != null) { day = day.AddDays(2); dayGiven = true; }
        else if (Take("明天|明日|明(?=早|晚)") != null) { day = day.AddDays(1); dayGiven = true; }
        else if (Take("今天|今日|今(?=早|晚)") != null) dayGiven = true;
        else if (Take("下(?:個)?(?:週|周|星期|禮拜)([一二三四五六日天])") is { } nw) { int back = ((int)day.DayOfWeek + 6) % 7; day = day.AddDays(7 - back + (Day(nw.Groups[1].Value) + 6) % 7); dayGiven = true; }
        else if (Take("(?:這|本)?(?:週|周|星期|禮拜)([一二三四五六日天])") is { } w) week = Day(w.Groups[1].Value);
        else if (Take($@"({Num})\s*(?:月|/)\s*({Num})\s*[日號号]?") is { } md && N(md.Groups[1].Value) is >= 1 and <= 12 and var mo && N(md.Groups[2].Value) is >= 1 and var dd && dd <= DateTime.DaysInMonth(now.Year, mo))
        { day = new DateTime(now.Year, mo, dd); if (day < now.Date) day = day.AddYears(1); dayGiven = true; }

        int hour = 9, min = 0;
        if (Take($@"(凌晨|早上|早|上午|中午|下午|傍晚|晚上|晚)?\s*({Num})\s*(?:[:：]\s*([0-9]{{2}})|[點点]\s*(?:(半)|({Num})\s*分?)?)") is { } tm)
        {
            timed = true; hour = N(tm.Groups[2].Value); min = tm.Groups[3].Success ? N(tm.Groups[3].Value) : tm.Groups[4].Success ? 30 : tm.Groups[5].Success ? N(tm.Groups[5].Value) : 0;
            var p = tm.Groups[1].Value; if ((p is "下午" or "傍晚" or "晚上" or "晚") && hour < 12) hour += 12; else if (p == "中午" && hour < 11) hour += 12; else if (p is "凌晨" && hour == 12) hour = 0;
            if (hour == 24) { hour = 0; day = day.AddDays(1); } if (hour > 23 || min > 59) (hour, min, timed) = (9, 0, false);
        }
        else if (Take("中午") != null) (hour, timed) = (12, true); else if (Take("晚上") != null) (hour, timed) = (20, true); else if (Take("下午") != null) (hour, timed) = (15, true); else if (Take("早上|上午") != null) (hour, timed) = (9, true);

        if (!found) return (s.Trim(), Trim(now.AddHours(1)), Repeat.None, false);
        if (week is { } wd) day = day.AddDays((wd - (int)day.DayOfWeek + 7) % 7);
        var at = day.AddHours(hour).AddMinutes(min);
        if (rep == Repeat.Weekdays) while (at <= now || at.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) at = at.AddDays(1);
        else if (at <= now) at = week != null ? at.AddDays(7) : !dayGiven || rep == Repeat.Daily ? at.AddDays(1) : timed ? at : Trim(now.AddHours(1));
        return (Clean(rest), at, rep, true);
    }
    static int Day(string s) => s is "日" or "天" ? 0 : "一二三四五六".IndexOf(s[0]) + 1;
    static DateTime Trim(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
    static string Clean(string s) => Regex.Replace(Regex.Replace(s, @"\s+", " ").Trim(), @"^(?:的時候|的|要|記得|提醒我|，|,|：|:|\s)+", "").Trim();
}
