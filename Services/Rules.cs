namespace DynamicIsland.Services;

public enum When { Ram, Cpu, Gpu, GpuTemp, Ping, Battery, Disk, AppEnd, AppStart, Notice, Download }
/// Need：0 要數字、1 要程式名稱、2 要文字、3 文字可以空著。
public sealed record WhenKind(When When, string Name, string Icon, int Need, double Start = 0, double Min = 0, double Max = 0, string Unit = "");

/// 自己訂的提醒：什麼事發生的時候叫我。
public sealed class Rule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8]; public bool On { get; set; } = true; public When When { get; set; } public string Value { get; set; } = "";
    public double Hold { get; set; } = 10;                              // 數字那幾種要連續超過幾秒才算
    public bool Loud { get; set; } = true;                              // 專注或玩遊戲時也要跳
    public string Say { get; set; } = "";                               // 空白＝自動寫
    public string Sound { get; set; } = "ding";

    public static readonly WhenKind[] Kinds =
    [
        new(When.Ram, "記憶體太滿", "\uE950", 0, 90, 10, 99, "%"), new(When.Cpu, "CPU 太忙", "\uE9D9", 0, 90, 10, 99, "%"), new(When.Gpu, "GPU 太忙", "\uE7F4", 0, 95, 10, 99, "%"), new(When.GpuTemp, "顯示卡太燙", "\uE9CA", 0, 80, 40, 105, "°C"), new(When.Ping, "網路變慢", "\uE774", 0, 150, 10, 2000, "ms"),
        new(When.Battery, "電量太低", "\uE851", 0, 30, 5, 95, "%"), new(When.Disk, "硬碟快滿", "\uEDA2", 0, 20, 1, 2000, "GB"), new(When.AppEnd, "程式關掉時", "\uE8BB", 1), new(When.AppStart, "程式打開時", "\uE8A7", 1), new(When.Notice, "通知裡有某個字", "\uEA8F", 2), new(When.Download, "下載完成", "\uE896", 3)
    ];
    public static WhenKind Kind(When w) => Kinds.First(k => k.When == w);
    public WhenKind Me => Kind(When);
    public bool Below => When is When.Battery or When.Disk;
    public double Limit => double.TryParse(Value, out var v) && double.IsFinite(v) ? Math.Clamp(v, Me.Min, Me.Max) : Me.Start;
    /// 使用者可能填 Blender、blender.exe 或整個路徑，都當成同一個。
    public string App { get { var s = Value.Trim().Trim('"'); s = s[(s.LastIndexOfAny(['\\', '/']) + 1)..]; return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s; } }
    public bool Ready => Me.Need is 0 or 3 || Value.Trim() != "";
    public string Tell => When switch
    {
        When.Ram => $"記憶體超過 {Limit:0}%", When.Cpu => $"CPU 超過 {Limit:0}%", When.Gpu => $"GPU 超過 {Limit:0}%", When.GpuTemp => $"顯示卡超過 {Limit:0}°C", When.Ping => $"Ping 超過 {Limit:0} ms", When.Battery => $"電量低於 {Limit:0}%", When.Disk => $"系統碟剩不到 {Limit:0} GB",
        When.AppEnd => Ready ? $"{App} 關掉時" : "程式關掉時", When.AppStart => Ready ? $"{App} 打開時" : "程式打開時", When.Notice => Ready ? $"通知裡有「{Value.Trim()}」" : "通知裡有某個字", _ => Value.Trim() == "" ? "任何下載完成時" : $"「{Value.Trim()}」下載完成時"
    };
    public bool Has(string text) => Value.Trim() == "" || text.Contains(Value.Trim(), StringComparison.CurrentCultureIgnoreCase);
}

/// 判斷什麼時候該跳。同一件事跳過一次之後，要先恢復正常才會再跳，不會一直吵。
public sealed class RuleWatch
{
    sealed class State { public DateTime? Since; public DateTime Last; public bool Told; public bool? Running; }
    readonly Dictionary<string, State> all = new();
    State Of(Rule r) { var k = $"{r.Id}|{r.When}|{r.Value}"; if (all.Count > 200) all.Clear(); return all.TryGetValue(k, out var s) ? s : all[k] = new(); } // 改過條件就重新算

    /// v 是現在的數字，NaN＝現在量不到。
    public bool Level(Rule r, double v, DateTime now)
    {
        var s = Of(r); if (double.IsNaN(v)) { s.Since = null; return false; } double limit = r.Limit, gap = r.When == When.Disk ? 1 : Math.Max(2, limit * .05);
        if (s.Told) { if (r.Below ? v > limit + gap : v < limit - gap) { s.Told = false; s.Since = null; } return false; }
        if (!(r.Below ? v < limit : v > limit)) { s.Since = null; return false; }
        s.Since ??= now; if ((now - s.Since.Value).TotalSeconds < r.Hold || now - s.Last < TimeSpan.FromMinutes(2)) return false; s.Told = true; s.Last = now; return true;
    }
    /// 第一次看到只記下來，之後從開變關、從關變開才算。
    public bool App(Rule r, bool running) { var s = Of(r); var was = s.Running; s.Running = running; return was != null && was != running && running == (r.When == When.AppStart); }
}
