using System.Text.Encodings.Web;
using System.Text.Json;

namespace DynamicIsland;

public enum FullscreenMode { Mini, Hide, Keep }

/// 設定存成 exe 旁邊的 settings.json，可以直接用記事本改。
public sealed class Todo { public string Text { get; set; } = ""; public bool Done { get; set; } }
public sealed class Shortcut { public string Name { get; set; } = ""; public string Target { get; set; } = ""; }

public sealed class Settings
{
    // 外觀
    public string Accent { get; set; } = "";                            // 空白＝每頁自己的顏色
    public string Background { get; set; } = "#0A0A0C";
    public double Opacity { get; set; } = 100;
    public double Scale { get; set; } = 100;
    public double TopGap { get; set; } = 8;
    public bool Bouncy { get; set; } = true;
    // 膠囊與頁面
    public List<string> IdleItems { get; set; } = ["Time", "Cpu", "Temp"];
    public List<Tab> TabOrder { get; set; } = [];
    public List<Tab> HiddenTabs { get; set; } = [];
    public bool OpenOnHover { get; set; } = true;
    public double HoverDelay { get; set; } = 130;
    public bool LockPosition { get; set; }
    // 提醒
    public bool PopMusic { get; set; } = true;
    public bool PopDownload { get; set; } = true;
    public bool PopGame { get; set; } = true;
    public bool PopBattery { get; set; } = true;
    public double PopSeconds { get; set; } = 4;
    public double BatteryWarn { get; set; } = 20;
    public List<string> MutedApps { get; set; } = [];
    // 計時器、天氣、待辦、捷徑
    public double FocusMinutes { get; set; } = 25;
    public double BreakMinutes { get; set; } = 5;
    public bool TimerSound { get; set; } = true;
    public string City { get; set; } = "";
    public List<Todo> Todos { get; set; } = [];
    public List<Shortcut> Shortcuts { get; set; } = [];
    public List<Services.Reminder> Reminders { get; set; } = [];
    public List<string> Shelf { get; set; } = [];                       // 暫存區只記路徑，不會複製或搬動檔案
    public bool ShelfAutoRemove { get; set; } = true;
    public bool PopBluetooth { get; set; } = true;
    public double PlayLimit { get; set; }                               // 連續玩幾分鐘提醒，0＝不提醒
    public string Hotkey { get; set; } = "";                            // 空白＝自動挑

    public FullscreenMode InGame { get; set; } = FullscreenMode.Mini;   // 遊戲全螢幕
    public FullscreenMode InVideo { get; set; } = FullscreenMode.Hide;  // 影片等其他全螢幕
    public double OffsetX { get; set; }                                 // 離螢幕正中央多遠
    public double GpuWarnTemp { get; set; } = 85;
    public string PingHost { get; set; } = "1.1.1.1";
    public bool ShowNotifications { get; set; } = true;
    public bool WatchClipboard { get; set; } = true;
    public bool MinecraftGuard { get; set; } = true;
    public int MinecraftWarnHearts { get; set; } = 3;
    public string OllamaUrl { get; set; } = "http://127.0.0.1:11434";
    public string OllamaModel { get; set; } = "";                       // 空白＝自動挑
    public bool SpeakAnswers { get; set; }
    public List<string> ExtraGameProcesses { get; set; } = new();       // 不是 Steam 的遊戲，填執行檔名（不用 .exe）

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public static string FilePath { get; private set; } = "";

    public static Settings Load()
    {
        var dir = Path.GetDirectoryName(Environment.ProcessPath)!;
        FilePath = Path.Combine(dir, "settings.json");
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new(); }
        catch (Exception e)
        {
            // 檔案改壞了：留一份備份再用預設值，不要直接蓋掉使用者寫的東西
            Log.Write("settings.json 讀不懂，改用預設值", e);
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
        }
        return new();
    }

    /// 拍圖測試時用假資料，不可以寫進使用者的設定檔。
    public static bool ReadOnly;

    /// 恢復預設，但待辦、提醒、捷徑和暫存區是使用者自己打的內容，要留著。
    public void Reset()
    {
        var fresh = new Settings();
        foreach (var p in typeof(Settings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            if (p.Name is not (nameof(Todos) or nameof(Shortcuts) or nameof(Reminders) or nameof(Shelf))) p.SetValue(this, p.GetValue(fresh));
    }

    public void Save()
    {
        if (ReadOnly) return;
        try
        {
            // 先寫到旁邊再換過去，寫到一半當掉也不會把設定和待辦弄丟
            var tmp = FilePath + ".tmp"; File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json)); File.Move(tmp, FilePath, true);
        }
        catch (Exception e) { Log.Write("設定存不進去", e); }
    }
}

public static class Log
{
    static readonly string Dir = Path.Combine(Path.GetTempPath(), "DynamicIsland");
    public static string FilePath => Path.Combine(Dir, "log.txt");
    static readonly object Gate = new();
    static readonly HashSet<string> Seen = new();

    /// 同一種錯誤只記一次，避免每秒輪詢把檔案灌爆。
    public static void Write(string what, Exception? e = null)
    {
        lock (Gate)
        {
            if (Seen.Count > 500 || !Seen.Add(what + e?.GetType().Name)) return;
            try
            {
                Directory.CreateDirectory(Dir);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:MM-dd HH:mm:ss} {what} {e}\n");
            }
            catch { }
        }
    }
}
