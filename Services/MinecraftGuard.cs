using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

public readonly record struct Hearts(int HalfHearts, bool Poisoned);

/// 影像辨識：只看畫面下方那排愛心，不碰遊戲記憶體、不用裝模組。
public sealed class MinecraftGuard
{
    public Hearts? Now { get; private set; }
    public event Action<string, string>? Danger;
    readonly Settings cfg; readonly GameService games;
    public MinecraftGuard(Settings s, GameService g) { cfg = s; games = g; }

    public void Start(CancellationToken ct) => _ = Task.Run(async () =>
    {
        int prev = -1; DateTime quiet = default; int guiScale = 0; DateTime optionsAt = default;
        while (!ct.IsCancellationRequested)
        {
            var w = games.MinecraftWindow;
            try
            {
                if (cfg.MinecraftGuard && w != 0 && !Native.IsIconic(w))
                {
                    if (DateTime.Now - optionsAt > TimeSpan.FromSeconds(30)) { guiScale = ReadScale(); optionsAt = DateTime.Now; }
                    Now = Look(w, guiScale);
                    if (Now is { } h)
                    {
                        int hp = h.HalfHearts;
                        if (hp > 0 && DateTime.Now > quiet)
                        {
                            string left = $"剩 {hp / 2.0:0.#} 顆心";
                            if (hp <= cfg.MinecraftWarnHearts * 2 && (prev < 0 || hp < prev || prev > cfg.MinecraftWarnHearts * 2)) Warn("血量危險！", left + "，先撤退、吃東西");
                            else if (prev - hp >= 6) Warn("剛剛被重擊", left + "，注意周圍");
                            else if (h.Poisoned) Warn("中毒了", left + "，喝牛奶可以解");
                        }
                        prev = hp;
                    }
                }
                else { Now = null; prev = -1; }
            }
            catch (Exception e) { Log.Write("Minecraft 血量", e); }
            try { await Task.Delay(w != 0 ? 700 : 2000, ct); } catch { return; }

            void Warn(string a, string b) { quiet = DateTime.Now.AddSeconds(12); Danger?.Invoke(a, b); }
        }
    });

    static int ReadScale()
    {
        try
        {
            var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft", "options.txt");
            return int.TryParse(Regex.Match(File.ReadAllText(f), @"guiScale:(\d+)").Groups[1].Value, out var s) ? s : 0;
        }
        catch { return 0; }
    }

    static Hearts? Look(IntPtr w, int wanted)
    {
        if (!Native.GetClientRect(w, out var r)) return null;
        var o = new Native.POINT(); Native.ClientToScreen(w, ref o);
        int max = Math.Max(1, Math.Min(r.W / 320, r.H / 240));
        // 先試設定檔寫的介面大小，不對再試其他（模組包可能放在別的資料夾）
        foreach (var s in new[] { wanted == 0 ? max : Math.Min(wanted, max) }.Concat(Enumerable.Range(1, max).Reverse()).Distinct())
        {
            int gw = (r.W + s - 1) / s, gh = (r.H + s - 1) / s, x = (gw / 2 - 91) * s, y = (gh - 39) * s;
            var px = Native.Capture(o.X + x, o.Y + y, 81 * s, 10 * s);
            if (px != null && Analyze(px, 81 * s, s) is { } h) return h;
        }
        return null;
    }

    /// px 是「第一顆心左上角」開始、81×10 個介面像素大小的畫面。看不到血條時回傳 null。
    public static Hearts? Analyze(int[] px, int width, int s)
    {
        int At(int gx, int gy) => px[(gy * s + s / 2) * width + gx * s + s / 2];
        static (int R, int G, int B) Rgb(int c) => (c >> 16 & 255, c >> 8 & 255, c & 255);
        // 每顆心間隔 8，外框共用；11 條外框都要是純黑（受傷閃爍時是純白）才算看到血條
        for (int i = 0; i <= 10; i++)
        {
            var (r, g, b) = Rgb(At(i * 8, 3));
            bool black = r < 14 && g < 14 && b < 14, white = r > 240 && g > 240 && b > 240;
            if (!black && !white) return null;
        }
        int half = 0, poison = 0;
        for (int i = 0; i < 10; i++)
            foreach (int dx in new[] { 3, 6 })
            {
                var (r, g, b) = Rgb(At(i * 8 + dx, 3));
                if (r > 180 && g < 90 && b < 90) half++;
                else if (r is > 110 and < 180 && g is > 90 and < 160 && b < 70) { half++; poison++; }
                else if (Math.Max(r, Math.Max(g, b)) is < 24 or > 90) return null; // 空心的底是深灰 #282828；全黑或太亮都不是血條
            }
        return new Hearts(half, poison > 0);
    }
}
