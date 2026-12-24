using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DynamicIsland.Services;

public sealed record SteamGame(int Id, string Name, string Dir, long LastPlayed, string? Art);

public static class Steam
{
    static string Reg(string k) => Settings.Bare ? "" : Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", k, null)?.ToString() ?? "";
    public static string Root => Reg("SteamPath").Replace('/', '\\');
    public static int RunningAppId => int.TryParse(Reg("RunningAppID"), out var i) ? i : 0;

    public static IEnumerable<string> Libraries()
    {
        var root = Root; if (root == "") yield break;
        var vdf = Path.Combine(root, @"steamapps\libraryfolders.vdf"); string text = "";
        try { text = File.ReadAllText(vdf); } catch { }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Regex.Matches(text, "\"path\"\\s+\"(.*?)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\")).Append(root))
        {
            var d = Path.Combine(p, "steamapps"); if (seen.Add(d) && Directory.Exists(d)) yield return d;
        }
    }

    static string Val(string t, string k) => Regex.Match(t, $"\"{k}\"\\s+\"(.*?)\"").Groups[1].Value;

    public static SteamGame? Find(int id)
    {
        foreach (var lib in Libraries()) { var f = Path.Combine(lib, $"appmanifest_{id}.acf"); if (File.Exists(f) && Read(f) is { } g) return g; }
        return null;
    }

    static SteamGame? Read(string file)
    {
        try
        {
            var t = File.ReadAllText(file); if (!int.TryParse(Val(t, "appid"), out var id)) return null;
            long.TryParse(Val(t, "LastPlayed"), out var last);
            return new SteamGame(id, Val(t, "name"), Path.Combine(Path.GetDirectoryName(file)!, "common", Val(t, "installdir")), last, null);
        }
        catch { return null; }
    }

    public static List<SteamGame> Recent(int n) => Libraries()
        .SelectMany(l => { try { return Directory.GetFiles(l, "appmanifest_*.acf"); } catch { return []; } })
        .Select(Read).OfType<SteamGame>().Where(g => g.LastPlayed > 0 && g.Id != 228980)
        .OrderByDescending(g => g.LastPlayed).Take(n).Select(g => g with { Art = Art(g.Id) }).ToList();

    /// Steam 自己存在硬碟裡的遊戲封面，不用上網抓。
    static string? Art(int id)
    {
        try
        {
            var dir = Path.Combine(Root, "appcache", "librarycache", id.ToString()); if (!Directory.Exists(dir)) return null;
            foreach (var name in new[] { "library_header.jpg", "header.jpg", "library_600x900.jpg" })
                if (Directory.EnumerateFiles(dir, name, SearchOption.AllDirectories).FirstOrDefault() is { } f) return f;
        }
        catch { }
        return null;
    }
}
