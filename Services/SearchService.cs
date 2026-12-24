using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

public enum HitKind { Answer, App, Folder, File, Web, Ask }
/// Target：程式的 AppsFolder 名稱、檔案路徑，或要複製的答案。
public sealed record Hit(HitKind Kind, string Title, string Info, string Target, double Score);

/// 找程式、檔案，順便算數學和換單位。檔案先問 Windows 搜尋的索引；索引沒開就自己找常用資料夾。全部在本機。
public sealed class SearchService(Settings cfg)
{
    sealed record AppItem(string Name, string Id);
    List<AppItem> apps = []; DateTime appsAt; Task? loading; readonly object gate = new();
    List<(string Path, bool Dir, DateTime At)>? walked; DateTime walkedAt; DateTime indexRest; internal bool IndexWorks => !Settings.Bare && DateTime.UtcNow >= indexRest;

    // ── 程式 ──
    /// 開始功能表裡的所有程式，包含 Microsoft Store 裝的。
    public Task Warm()
    {
        lock (gate)
        {
            if (loading is { IsCompleted: false } || apps.Count > 0 && DateTime.UtcNow - appsAt < TimeSpan.FromMinutes(5)) return loading ?? Task.CompletedTask;
            var done = new TaskCompletionSource(); loading = done.Task;
            var t = new Thread(() =>
            {
                try
                {
                    var got = new List<AppItem>(); dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!; dynamic items = shell.NameSpace("shell:AppsFolder").Items();
                    int n = items.Count; for (int i = 0; i < n; i++) { dynamic it = items.Item(i); string name = it.Name, id = it.Path; if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(id)) got.Add(new(name, id)); }
                    apps = got; appsAt = DateTime.UtcNow;
                }
                catch (Exception e) { Log.Write("列出程式", e); }
                finally { done.SetResult(); }
            }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start(); return loading;
        }
    }
    internal int AppCount => apps.Count;

    /// 每個字都要符合才算；越前面、越完整分數越高。0＝不符合。
    public static double Score(string query, string name)
    {
        double least = 100; var n = name.ToLowerInvariant();
        foreach (var w in query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            double s; int at = n.IndexOf(w, StringComparison.Ordinal);
            if (n == w) s = 100; else if (at == 0) s = 90; else if (at > 0 && !char.IsLetterOrDigit(n[at - 1])) s = 75; else if (at > 0) s = 60;
            else { var first = string.Concat(System.Text.RegularExpressions.Regex.Matches(name, @"[A-Z](?=[a-z])|(?<![A-Za-z])[A-Za-z]").Select(m => m.Value)).ToLowerInvariant(); s = w.Length >= 2 && first.StartsWith(w) ? 55 : 0; }
            if (s == 0) return 0; least = Math.Min(least, s);
        }
        return least;
    }

    /// 還沒打字時顯示最常開的程式。
    public List<Hit> Favorites() => cfg.SearchUses.OrderByDescending(u => u.Value).Select(u => apps.FirstOrDefault(a => a.Id == u.Key)).OfType<AppItem>().Take(5).Select(a => new Hit(HitKind.App, a.Name, "程式", a.Id, 0)).ToList();

    /// 馬上就有答案的部分：算數、單位、程式。
    public List<Hit> Quick(string q)
    {
        var o = new List<Hit>(); q = q.Trim(); if (q == "") return o;
        if (Calc.Eval(q) is { } v) o.Add(new(HitKind.Answer, "= " + Calc.Num(v.Value), v.Note == "" ? "按 Enter 複製" : v.Note, Calc.Num(v.Value).Replace(",", ""), 200));
        foreach (var (val, info) in Calc.Convert(q)) o.Add(new(HitKind.Answer, val, info, val, 200));
        o.AddRange(apps.Select(a =>
        {
            double s = Score(q, a.Name); if (s == 0 && q.Length >= 3 && a.Id.Contains(q, StringComparison.OrdinalIgnoreCase)) s = 35; // 中文名稱的程式也能打英文，例如 notepad
            if (s > 0) { s += Math.Min(12, 3 * cfg.SearchUses.GetValueOrDefault(a.Id)); if (a.Name.Contains("ninstall") || a.Name.Contains("解除安裝") || a.Id.StartsWith("http")) s -= 40; }
            return new Hit(HitKind.App, a.Name, "程式", a.Id, s);
        }).Where(h => h.Score > 0).OrderByDescending(h => h.Score).ThenBy(h => h.Title.Length).Take(5)); return o;
    }

    // ── 檔案 ──
    public List<Hit> Files(string q, CancellationToken ct = default)
    {
        q = q.Trim(); if (q.Length < 2 && !q.Any(c => c > 0x2E7F)) return [];
        List<(string Path, bool Dir, DateTime At)> all = [];
        if (IndexWorks) try { all = Index(q); } catch (Exception e) { Log.Write("Windows 搜尋索引不能用，先自己找，五分鐘後再試", e); indexRest = DateTime.UtcNow.AddMinutes(5); }
        if (all.Count == 0 && !ct.IsCancellationRequested) all = Walk().Where(f => Score(q, Path.GetFileName(f.Path)) > 0).ToList();
        return all.Where(f => !f.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)).Select(f =>
        {
            var name = Path.GetFileName(f.Path); double age = (DateTime.Now - f.At).TotalDays; double s = Score(q, name) * .8 + (age < 7 ? 12 : age < 60 ? 6 : 0) - f.Path.Count(c => c == '\\') * .8;
            return new Hit(f.Dir ? HitKind.Folder : HitKind.File, name == "" ? f.Path : name, Short(Path.GetDirectoryName(f.Path) ?? ""), f.Path, s);
        }).Where(h => h.Score > 0).OrderByDescending(h => h.Score).DistinctBy(h => h.Target).Take(6).ToList();
    }
    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static string Short(string p) => p.StartsWith(Home, StringComparison.OrdinalIgnoreCase) ? "使用者" + p[Home.Length..] : p;

    /// fast＝用索引裡的單字查，快五倍，但只比對每個詞的開頭；不夠多時再用慢的比對中間的字。
    internal static string Sql(string q, bool fast = false)
    {
        static string Like(string w) => w.Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
        var where = string.Join(" AND ", q.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6).Select(w => fast ? $"CONTAINS(System.FileName, '\"{w.Replace("\"", "").Replace("'", "''")}*\"')" : $"System.FileName LIKE '%{Like(w)}%'"));
        return $"SELECT TOP 80 System.ItemPathDisplay, System.ItemType, System.DateModified FROM SystemIndex WHERE SCOPE='file:' AND {where} ORDER BY System.DateModified DESC";
    }
    static List<(string, bool, DateTime)> Index(string q)
    {
        dynamic db = Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Connection") ?? throw new NotSupportedException())!;
        try
        {
            db.ConnectionTimeout = 3; db.CommandTimeout = 4; db.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';"); var o = new List<(string, bool, DateTime)>();
            if (q.Any(char.IsLetterOrDigit)) try { Read(Sql(q, true)); } catch (COMException) { } if (o.Count < 4) try { Read(Sql(q)); } catch (COMException) when (o.Count > 0) { } return o; // 電腦很忙時慢的那個會逾時，先給找到的
            void Read(string sql) { dynamic rs = db.Execute(sql); if (!(bool)rs.EOF) { object[,] r = rs.GetRows(); for (int i = 0; i <= r.GetUpperBound(1); i++) if (r[0, i] is string p) o.Add((p, r[1, i] as string == "Directory", r[2, i] is DateTime d ? d.ToLocalTime() : default)); } }
        }
        finally { try { db.Close(); } catch { } Marshal.FinalReleaseComObject(db); }
    }

    /// 索引沒開時的備用方法：桌面、文件、下載等資料夾，最多六萬個檔案，五分鐘內重複使用。
    List<(string Path, bool Dir, DateTime At)> Walk()
    {
        lock (gate)
        {
            if (walked != null && DateTime.UtcNow - walkedAt < TimeSpan.FromMinutes(5)) return walked;
            var o = new List<(string, bool, DateTime)>(); var t = System.Diagnostics.Stopwatch.StartNew(); var opt = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 7 };
            var roots = new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic }.Select(Environment.GetFolderPath).Append(DownloadService.Folder()).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
                try
                {
                    var e = new FileSystemEnumerable<(string, bool, DateTime)>(root, (ref FileSystemEntry f) => (f.ToFullPath(), f.IsDirectory, f.LastWriteTimeUtc.LocalDateTime), opt) { ShouldRecursePredicate = (ref FileSystemEntry f) => f.FileName is not ("node_modules" or "bin" or "obj" or "__pycache__") && f.FileName[0] != '.' };
                    foreach (var f in e) { o.Add(f); if (o.Count > 60000 || t.ElapsedMilliseconds > 6000) break; }
                }
                catch (Exception x) { Log.Write("找檔案", x); }
            walkedAt = DateTime.UtcNow; return walked = o;
        }
    }

    // ── 圖示 ──
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageFactory { [PreserveSig] int GetImage(long size, int flags, out IntPtr bmp); }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string name, IntPtr ctx, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? item);
    [DllImport("gdi32")] static extern int GetObject(IntPtr h, int size, out BITMAP b);
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, W, H, Stride; public short Planes, Bits; public IntPtr Data; }

    /// 任何執行緒都能叫。讀不到就回傳 null，畫面會改用通用圖示。
    public static BitmapSource? Icon(Hit h)
    {
        if (h.Kind is not (HitKind.App or HitKind.File or HitKind.Folder)) return null; object? item = null; IntPtr bmp = 0;
        try
        {
            if (SHCreateItemFromParsingName(h.Kind == HitKind.App ? @"shell:AppsFolder\" + h.Target : h.Target, 0, typeof(IImageFactory).GUID, out item) != 0 || item == null) return null;
            const int px = 48; if (((IImageFactory)item).GetImage((long)px << 32 | px, h.Kind == HitKind.App ? 0 : 4, out bmp) != 0) return null; // 4＝只要圖示，不要縮圖，避免把雲端檔案抓下來
            GetObject(bmp, Marshal.SizeOf<BITMAP>(), out var b); if (b.W <= 0 || b.H <= 0 || b.W > 512) return null;
            var bits = new int[b.W * b.H]; var bi = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = b.W, biHeight = -b.H, biPlanes = 1, biBitCount = 32 }; var dc = Native.GetDC(0);
            try { if (Native.GetDIBits(dc, bmp, 0, (uint)b.H, bits, ref bi, 0) == 0) return null; } finally { Native.ReleaseDC(0, dc); }
            var img = BitmapSource.Create(b.W, b.H, 96, 96, bits.All(c => c >>> 24 == 0) ? PixelFormats.Bgr32 : PixelFormats.Pbgra32, null, bits, b.W * 4); img.Freeze(); return img;
        }
        catch (Exception e) { Log.Write("搜尋圖示", e); return null; }
        finally { if (bmp != 0) Native.DeleteObject(bmp); if (item != null) Marshal.ReleaseComObject(item); }
    }
}
