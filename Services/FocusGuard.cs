namespace DynamicIsland.Services;

/// 專注時看最前面的視窗是不是在玩或看影片。只看視窗標題，不記錄、不上傳。
public static class FocusGuard
{
    public static readonly string[] Browsers = ["chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "zen"];
    public static readonly (string Key, string Name)[] Sites = [("YouTube", "YouTube"), ("Netflix", "Netflix"), ("Twitch", "Twitch"), ("動畫瘋", "動畫瘋"), ("哔哩哔哩", "bilibili"), ("Disney+", "Disney+"), ("Facebook", "Facebook"), ("Instagram", "Instagram"), ("TikTok", "TikTok"), ("Threads", "Threads"), ("Dcard", "Dcard"), ("Reddit", "Reddit")];

    /// 回傳讓人分心的東西叫什麼；沒有就是 null。
    public static string? Find(Settings cfg, string exe, string title, string? game)
    {
        if (cfg.FocusGames && game != null) return game;
        if (cfg.FocusApps.Contains(exe, StringComparer.OrdinalIgnoreCase)) return exe;
        if (!Browsers.Contains(exe, StringComparer.OrdinalIgnoreCase)) return null;
        var hit = cfg.FocusSites.FirstOrDefault(s => title.Contains(s, StringComparison.OrdinalIgnoreCase)); return hit == null ? null : Sites.FirstOrDefault(s => s.Key == hit).Name ?? hit;
    }
}
