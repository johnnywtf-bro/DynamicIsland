using System.Text.Json;

namespace DynamicIsland.Services;

public sealed class Day { public double Focus { get; set; } public Dictionary<string, double> Games { get; set; } = new(); }

/// 每天玩了什麼、專注多久（單位：分鐘）。只存在這台電腦的 stats.json，保留 120 天。
public sealed class StatsService
{
    public SortedDictionary<string, Day> Days { get; set; } = new();
    bool dirty; DateTime last = DateTime.UtcNow, saved = DateTime.UtcNow;
    static string File0 => Path.Combine(Settings.Dir, "stats.json");
    static string Key(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static StatsService Load()
    {
        try { if (!Settings.ReadOnly && File.Exists(File0)) return new() { Days = JsonSerializer.Deserialize<SortedDictionary<string, Day>>(File.ReadAllText(File0)) ?? new() }; }
        catch (Exception e) { Log.Write("stats.json 讀不懂，重新開始記", e); try { File.Copy(File0, File0 + ".bad", true); } catch { } }
        return new();
    }

    /// 每秒呼叫一次。間隔太久代表電腦睡著了，那段不算。
    public void Tick(string? game, bool focus) { var now = DateTime.UtcNow; var dt = (now - last).TotalMinutes; last = now; if (dt is > 0 and < .25) Add(DateTime.Today, game, focus, dt); if (dirty && now - saved > TimeSpan.FromMinutes(2)) Save(); }

    public void Add(DateTime day, string? game, bool focus, double minutes)
    {
        if (game == null && !focus) return; var k = Key(day); if (!Days.TryGetValue(k, out var d)) Days[k] = d = new();
        if (game != null) d.Games[game] = d.Games.GetValueOrDefault(game) + minutes; if (focus) d.Focus += minutes; dirty = true;
    }

    public void Save()
    {
        saved = DateTime.UtcNow; if (!dirty || Settings.ReadOnly) return; dirty = false;
        var old = Key(DateTime.Today.AddDays(-120)); foreach (var k in Days.Keys.Where(k => string.CompareOrdinal(k, old) < 0).ToArray()) Days.Remove(k);
        try { File.WriteAllText(File0 + ".tmp", JsonSerializer.Serialize(Days, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })); File.Move(File0 + ".tmp", File0, true); }
        catch (Exception e) { Log.Write("統計存不進去", e); }
    }

    /// 換成備份裡的。
    public void Take(SortedDictionary<string, Day> days) { Days = days; dirty = true; Save(); }

    IEnumerable<Day> Last(int n) => Enumerable.Range(0, n).Select(i => Days.GetValueOrDefault(Key(DateTime.Today.AddDays(i - n + 1))) ?? new Day());
    public double Focus(int n) => Last(n).Sum(d => d.Focus);
    public double Play(int n) => Last(n).Sum(d => d.Games.Values.Sum());
    public double[] FocusDays() => Last(7).Select(d => Math.Round(d.Focus)).ToArray();
    public double[] PlayDays() => Last(7).Select(d => Math.Round(d.Games.Values.Sum())).ToArray();
    public List<(string Name, double Minutes)> Top(int days) => Last(days).SelectMany(d => d.Games).GroupBy(g => g.Key).Select(g => (g.Key, g.Sum(x => x.Value))).OrderByDescending(g => g.Item2).ToList();
    internal void Fake() { for (int i = 0; i < 7; i++) { Add(DateTime.Today.AddDays(-i), "Dinkum", false, i * 37 % 120); Add(DateTime.Today.AddDays(-i), i % 3 == 0 ? "Poly Bridge 3" : null, true, 25 * (i % 4)); } }
}
