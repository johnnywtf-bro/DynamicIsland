namespace DynamicIsland.Services;

/// 長截圖的拼接：使用者邊捲、我們邊拍同一塊地方，算出每次捲了多少，把新露出來的部分接上去。
/// 只看「有變動的邊緣」（文字、線條），所以不會動的標題列、側邊欄和大片空白都不會騙到它。
public sealed class Stitcher(int w, int h)
{
    public enum Step { Same, Moved, Lost }
    public const int MaxHeight = 30000; public const long MaxPixels = 36_000_000;
    readonly List<int[]> rows = new(); readonly int[] last = new int[w * h]; int y; bool any;
    public int Width => w; public int Height => rows.Count; public bool Full => rows.Count >= MaxHeight || (long)rows.Count * w >= MaxPixels;
    public int[] Row(int i) => rows[i];

    static int Diff(int a, int b) => Math.Abs((a >> 16 & 255) - (b >> 16 & 255)) + Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) + Math.Abs((a & 255) - (b & 255));

    public Step Add(int[] f)
    {
        if (!any) { any = true; Array.Copy(f, last, f.Length); for (int r = 0; r < h; r++) rows.Add(f.AsSpan(r * w, w).ToArray()); return Step.Moved; }
        // 找邊緣（文字、線條），按小格分開。只留有變動的格子
        const int CellW = 48, CellH = 20; int across = (w + CellW - 1) / CellW, step = Math.Max(1, w * h / 400_000); var cells = new Dictionary<int, (List<int> At, int[] New)>();
        for (int i = w + 1; i < f.Length; i += step) { if (Diff(f[i], f[i - 1]) < 48 && Diff(f[i], f[i - w]) < 48) continue; int c = i / w / CellH * across + i % w / CellW; if (!cells.TryGetValue(c, out var l)) cells[c] = l = (new(), new int[1]); l.At.Add(i); if (Diff(f[i], last[i]) > 30) l.New[0]++; }
        var live = cells.Values.Where(l => l.New[0] >= 3 && l.At.Count >= 6).Select(l => l.At).ToList();
        if (live.Count == 0 || live.Count < cells.Count * .06 || live.Count <= 8 && live.Count < cells.Count * .5) return Step.Same; // 只有一小塊在動：游標、廣告、影片
        int d = Shift(f, live); if (d == 0) return live.Count < cells.Count * .25 ? Step.Same : Step.Lost;
        y += d;
        if (y + h > rows.Count && !Full)
        {
            // 不只接最下面那條，連重疊的下半部也換成新的：黏在底部的按鈕列會被蓋掉。最上面不動，黏在頂端的標題列才不會跑進來
            int still = 0; while (still < h && Calm(f, still)) still++; int from = Math.Min(Math.Max((int)Math.Min(h * .4, (h - d) / 2.0), still), h - d);
            for (int r = Math.Max(from, -y); r < h; r++) { var line = f.AsSpan(r * w, w); int at = y + r; if (at < rows.Count) line.CopyTo(rows[at]); else rows.Add(line.ToArray()); }
        }
        Array.Copy(f, last, f.Length); return Step.Moved;
    }
    bool Calm(int[] f, int r) { for (int c = r * w, e = c + w; c < e; c += 3) if (Diff(f[c], last[c]) > 30) return false; return true; }
    static List<T> Thin<T>(List<T> p, int n) { if (p.Count <= n) return p; var o = new List<T>(n); for (int i = 0; i < n; i++) o.Add(p[(int)((long)i * p.Count / n)]); return o; }

    /// 往下捲了幾個像素（往上是負的）；對不起來就是 0。每個小格投一票，所以閃個不停的廣告只佔幾票，蓋不過正文。
    int Shift(int[] f, List<List<int>> live)
    {
        int far = (int)(h * .85); var few = Thin(live, 300).Select(l => Thin(l, 12).ToArray()).ToArray(); var rough = new List<(int V, double Score, int D)>(); for (int d = -far; d <= far; d++) if (d != 0) { int v = Votes(f, few, d, .8, out int all); if (v > 0) rough.Add((v, Score((v, all, d)), d)); }
        var fine = Thin(live, 900).Select(l => Thin(l, 60).ToArray()).ToArray(); var top = rough.OrderByDescending(r => r.V).ThenBy(r => Math.Abs(r.D)).Take(16).Union(rough.OrderByDescending(r => r.Score).ThenBy(r => Math.Abs(r.D)).Take(16)).Select(r => (V: Votes(f, fine, r.D, .92, out int of), Of: Math.Max(1, of), r.D)).OrderByDescending(r => r.Of >= 12 && r.V >= r.Of * .95).ThenByDescending(Score).ThenBy(r => Math.Abs(r.D)).ToList(); if (top.Count == 0) return 0;
        var best = top[0]; double next = top.Where(r => Math.Abs(r.D - best.D) > 2).Select(Score).DefaultIfEmpty(0).Max();
        return best.V >= Math.Min(3, best.Of) && best.V >= best.Of * .2 && best.V > 0 && (Score(best) >= next * 1.5 || best.V >= best.Of * .75) ? best.D : 0; // 要明顯贏過第二名，寧可說接不上也不要接錯
    }
    /// 票數再乘上命中比例的三次方：清單的版面會重複，捲得少的錯答案重疊多、票也多，但只中一半；對的答案票少卻幾乎全中。幾乎全中的（至少 12 格）永遠優先。
    static double Score((int V, int Of, int D) r) => r.V * Math.Pow((double)r.V / r.Of, 3);
    int Votes(int[] f, int[][] cells, int d, double need, out int of)
    {
        int yes = 0, move = d * w; of = 0; foreach (var c in cells) { int hit = 0, all = 0; foreach (var p in c) { int q = p + move; if (q < 0 || q >= last.Length) continue; all++; if (Diff(f[p], last[q]) <= 30) hit++; } if (all < 5 || all < c.Length * .6) continue; of++; if (hit >= all * need) yes++; }
        return yes;
    }
}

/// 重複拍螢幕上同一塊，緩衝區共用，不用每次都要一大塊新的記憶體。
sealed class ScreenGrab(int x, int y, int w, int h) : IDisposable
{
    IntPtr mem, bmp; Native.BITMAPINFOHEADER bi = new() { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
    public bool Into(int[] px)
    {
        var screen = Native.GetDC(0); try
        {
            if (mem == 0) { mem = Native.CreateCompatibleDC(screen); bmp = Native.CreateCompatibleBitmap(screen, w, h); }
            var old = Native.SelectObject(mem, bmp); bool ok = Native.BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020); Native.SelectObject(mem, old); if (!ok || Native.GetDIBits(mem, bmp, 0, (uint)h, px, ref bi, 0) != h) return false;
            for (int i = 0; i < px.Length; i++) px[i] &= 0xFFFFFF; return true;
        }
        finally { Native.ReleaseDC(0, screen); }
    }
    /// 等畫面停下來再開始，不然電腦忙的時候第一張會拍到還沒收掉的視窗。畫面一直在動就最多等一秒半。
    public async Task Settle()
    {
        var (a, b) = (new int[w * h], new int[w * h]); Into(a); for (int i = 0, calm = 0; i < 15 && calm < 2; i++) { await Task.Delay(100); int off = await Task.Run(() => { Into(b); int n = 0; for (int k = 0; k < a.Length; k += 7) if (a[k] != b[k]) n++; return n; }); calm = off < a.Length / 7 / 200 ? calm + 1 : 0; (a, b) = (b, a); }
    }
    public void Dispose() { if (bmp != 0) Native.DeleteObject(bmp); if (mem != 0) Native.DeleteDC(mem); bmp = mem = 0; }
}
