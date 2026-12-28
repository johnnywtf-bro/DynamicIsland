using System.Text.Encodings.Web;
using System.Text.Json;

namespace DynamicIsland;

public enum FullscreenMode { Mini, Hide, Keep }

/// 設定存成 exe 旁邊的 settings.json，可以直接用記事本改。
public sealed class Todo { public string Text { get; set; } = ""; public bool Done { get; set; } }
public sealed class Shortcut { public string Name { get; set; } = ""; public string Target { get; set; } = ""; }

public sealed class Settings : Services.IslandStyle
{
    // 外觀
    public List<Services.IslandStyle> Styles { get; set; } = [];        // 自己存的風格；正在用的樣子在 IslandStyle 那幾項
    public double Scale { get; set; } = 100;
    public double TopGap { get; set; } = 8;
    // 膠囊與頁面
    public List<string> IdleItems { get; set; } = ["Time", "Cpu", "Temp"];
    public bool PillCustom { get; set; }                                // true＝用自己排的文字
    public string PillText { get; set; } = "{時間}｜CPU {CPU}｜{GPU溫度}";
    public string PillIcon { get; set; } = "";                          // 空白＝預設，none＝不要
    public List<Services.Macro> Macros { get; set; } = [];              // 自訂按鈕
    public List<Tab> TabOrder { get; set; } = [];
    public List<Tab> HiddenTabs { get; set; } = [];
    public List<string> ControlOrder { get; set; } = [];                // 控制頁的區塊，名稱見 IslandWindow.Control.cs
    public List<string> ControlHidden { get; set; } = [];
    public bool OpenOnHover { get; set; } = true;
    public double HoverDelay { get; set; } = 130;
    public bool LockPosition { get; set; }
    public bool SettingsOnTop { get; set; }                             // 設定視窗置頂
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
    public Dictionary<string, string> Sounds { get; set; } = new() { ["Timer"] = "win", ["Remind"] = "win" }; // 每種提醒的聲音，名稱見 Services/Sounds.cs
    public double SoundVolume { get; set; } = 70;
    public List<Services.Rule> Rules { get; set; } = [];                // 自訂提醒
    public string City { get; set; } = "";
    public List<Todo> Todos { get; set; } = [];
    public List<Shortcut> Shortcuts { get; set; } = [];
    public List<Services.Reminder> Reminders { get; set; } = [];
    public List<string> Shelf { get; set; } = [];                       // 暫存區只記路徑，不會複製或搬動檔案
    public bool ShelfAutoRemove { get; set; } = true;
    public bool PopBluetooth { get; set; } = true;
    public double PlayLimit { get; set; }                               // 連續玩幾分鐘提醒，0＝不提醒
    public string Hotkey { get; set; } = "";                            // 空白＝自動挑

    public string HotkeySnip { get; set; } = "";
    public string HotkeySearch { get; set; } = "";
    public string HotkeyRecord { get; set; } = "";
    public string HotkeyNote { get; set; } = "";
    public string HotkeyMark { get; set; } = "";
    public MarkTool MarkTool { get; set; } = MarkTool.Arrow;            // 截圖標註上次用的
    public string MarkColor { get; set; } = "#FF3B30";
    public int MarkSize { get; set; } = 1;
    public List<Services.Scene> Scenes { get; set; } = Services.Scenes.Defaults();
    public Services.SceneOn? SceneOn { get; set; }
    public bool PhoneShare { get; set; } = true;                        // 手機可以下載暫存區的檔案
    // 網路、搜尋、剪貼簿
    public bool PopNetwork { get; set; } = true;
    public string SearchEngine { get; set; } = "https://www.google.com/search?q=";
    public Dictionary<string, int> SearchUses { get; set; } = new();    // 常開的程式排前面
    public List<string> Pins { get; set; } = [];                        // 釘選的文字，會存檔
    public bool PopClip { get; set; } = true;
    // 音樂
    public List<string> SongFolders { get; set; } = [];                 // 空的＝「音樂」和「下載」
    public List<Services.WebSong> WebSongs { get; set; } = [];
    public bool SongShuffle { get; set; }
    public bool SongWeb { get; set; }                                   // 選歌頁上次看的是網頁
    public bool CalmBattery { get; set; } = true;                       // 用電池時檢查慢一點
    // 專注
    public bool FocusMode { get; set; } = true;
    public bool FocusGames { get; set; } = true;
    public List<string> FocusSites { get; set; } = ["YouTube", "Netflix", "Twitch", "動畫瘋", "哔哩哔哩", "Disney+", "Facebook", "Instagram", "TikTok"];
    public List<string> FocusApps { get; set; } = [];
    // 錄影
    public bool RecordGif { get; set; }
    public bool RecordRegion { get; set; }
    public bool RecordSound { get; set; } = true;
    public bool RecordMic { get; set; }
    public double RecordFps { get; set; } = 30;
    public bool RecordHideIsland { get; set; } = true;
    public string RecordFolder { get; set; } = "";                      // 空白＝影片\動態島錄影
    public bool Welcomed { get; set; }

    public FullscreenMode InGame { get; set; } = FullscreenMode.Mini;   // 遊戲全螢幕
    public FullscreenMode InVideo { get; set; } = FullscreenMode.Hide;  // 影片等其他全螢幕
    public double OffsetX { get; set; }                                 // 離螢幕正中央多遠
    public double GpuWarnTemp { get; set; } = 85;
    public string PingHost { get; set; } = "1.1.1.1";
    public bool ShowNotifications { get; set; } = true;
    public bool WatchClipboard { get; set; } = true;
    public bool MinecraftGuard { get; set; }
    public int MinecraftWarnHearts { get; set; } = 3;
    public string OllamaUrl { get; set; } = "http://127.0.0.1:11434";
    public bool OnlineAi { get; set; }                                  // false＝本機 Ollama，true＝線上服務
    public string OnlineUrl { get; set; } = "https://api.deepseek.com/v1";
    public string OnlineModel { get; set; } = "";
    public string OnlineKey { get; set; } = "";                         // 用 Windows 帳號加密過，別台電腦解不開
    public string OcrLanguage { get; set; } = "";                       // 空白＝跟著 Windows
    public string OllamaModel { get; set; } = "";                       // 空白＝自動挑
    public bool SpeakAnswers { get; set; }
    public List<string> ExtraGameProcesses { get; set; } = new();       // 不是 Steam 的遊戲，填執行檔名（不用 .exe）

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public static string FilePath { get; private set; } = "";
    public static string Dir => Path.GetDirectoryName(FilePath)!;

    /// 平常存在 exe 旁邊，整個資料夾帶走就能搬家；放在 Program Files、唯讀光碟等不能寫的地方時，改存到使用者資料夾。
    public static string PickDir(string beside)
    {
        try { var probe = Path.Combine(beside, $".write-{Environment.ProcessId}"); using (new FileStream(probe, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { } return beside; }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            var own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland"); Directory.CreateDirectory(own); return own;
        }
    }

    public static Settings Load()
    {
        var dir = PickDir(Path.GetDirectoryName(Environment.ProcessPath)!);
        FilePath = Path.Combine(dir, "settings.json");
        if (Read(FilePath, true) is { } s) { if (!ReadOnly) try { File.Copy(FilePath, FilePath + ".good", true); } catch (Exception e) { Log.Write("留一份好的設定", e); } return s; }
        // 這次讀不懂：用上次打開時還好好的那一份
        if (File.Exists(FilePath) && Read(FilePath + ".good", false) is { } old) { Recovered = true; return old; }
        return new();
    }
    /// 這次的設定檔壞了，用的是上次好的那一份。
    public static bool Recovered;
    static Settings? Read(string file, bool keep)
    {
        try { return File.Exists(file) ? Parse(File.ReadAllText(file)) : null; }
        catch (Exception e)
        {
            // 檔案改壞了：留一份備份，不要直接蓋掉使用者寫的東西
            Log.Write(Path.GetFileName(file) + " 讀不懂", e); if (keep) try { File.Copy(file, file + ".bad", true); } catch { }
            return null;
        }
    }
    /// 舊版的設定也讀得進來，缺的補上預設值。
    public static Settings Parse(string raw)
    {
        var s = JsonSerializer.Deserialize<Settings>(raw, Json) ?? new(); if (!raw.Contains("\"Welcomed\"")) s.Welcomed = true; if (!raw.Contains("\"Bounce\"") && System.Text.RegularExpressions.Regex.IsMatch(raw, "\"Bouncy\"\\s*:\\s*false")) s.Bounce = 0; s.Clean(); s.Styles ??= []; s.ControlOrder ??= []; s.ControlHidden ??= []; if (s.Sounds == null || !raw.Contains("\"Sounds\"") && System.Text.RegularExpressions.Regex.IsMatch(raw, "\"TimerSound\"\\s*:\\s*false")) s.Sounds = new(); s.Rules ??= []; s.Rules.RemoveAll(r => r == null || !Enum.IsDefined(r.When)); foreach (var r in s.Rules) { r.Value ??= ""; r.Say ??= ""; r.Sound ??= ""; } s.PillText ??= ""; s.PillIcon ??= ""; s.Macros ??= []; foreach (var m in s.Macros) { m.Steps ??= []; m.Name ??= ""; foreach (var x in m.Steps) x.Value ??= ""; } foreach (var x in s.Styles) x.Clean();
        s.WebSongs ??= []; s.WebSongs.RemoveAll(w => w == null || ClipKindLink(w.Url) == null); foreach (var w in s.WebSongs) w.Name ??= w.Url; s.SongFolders ??= []; s.SongFolders.RemoveAll(string.IsNullOrWhiteSpace);
        if (!raw.Contains("\"SongFolders\"") && s.HiddenTabs.Contains(Tab.Music) && !s.HiddenTabs.Contains(Tab.Songs)) s.HiddenTabs.Add(Tab.Songs); // 本來就把音樂藏起來的，新的選歌頁也不要冒出來
        return s; // 舊版就在用的人不用再看教學
    }
    static string? ClipKindLink(string? u) => u == null ? null : Services.ClipKind.Link(u);
    /// 換成另一份設定。線上 AI 的金鑰只在原本的電腦能用，留著現在的。
    public void Take(Settings from)
    {
        var key = OnlineKey; foreach (var p in typeof(Settings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)) if (p.CanWrite) p.SetValue(this, p.GetValue(from)); OnlineKey = key; Welcomed = true;
    }

    /// 拍圖測試時用假資料，不可以寫進使用者的設定檔。
    public static bool ReadOnly;
    /// 測試用：假裝這台電腦沒有 NVIDIA、Steam、Ollama。
    public static readonly bool Bare = Environment.GetEnvironmentVariable("DYNAMICISLAND_BARE") == "1";

    /// 恢復預設，但待辦、提醒、捷徑和暫存區是使用者自己打的內容，要留著。
    public void Reset()
    {
        var fresh = new Settings();
        foreach (var p in typeof(Settings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            if (p.Name is not (nameof(Todos) or nameof(Shortcuts) or nameof(Reminders) or nameof(Shelf) or nameof(Pins) or nameof(Welcomed) or nameof(Scenes) or nameof(SceneOn) or nameof(Styles) or nameof(Macros) or nameof(Rules) or nameof(WebSongs) or nameof(SongFolders) or nameof(RecordFolder) or nameof(OnlineKey) or nameof(OnlineUrl) or nameof(OnlineModel))) p.SetValue(this, p.GetValue(fresh));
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
