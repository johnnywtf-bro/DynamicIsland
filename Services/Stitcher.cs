namespace DynamicIsland.Services;

/// 長截圖的拼接：使用者邊捲、我們邊拍同一塊地方，算出每次捲了多少，把新露出來的部分接上去。
/// 只看「有變動的邊緣」（文字、線條）的形狀，不看顏色，滑鼠底下變亮的那一列也認得出來；所以不會動的標題列、側邊欄和大片空白都不會騙到它。
public sealed class Stitcher(int w, int h)
{
    public enum Step { Same, Moved, Lost }
    public const int MaxHeight = 30000; public const long MaxPixels = 36_000_000;
    readonly List<int[]> rows = new(); readonly int[] last = new int[w * h]; int[] light = new int[w * h], lastLight = new int[w * h]; int y, mouseWas = -1; bool any;
    public int Width => w; public int Height => rows.Count; public bool Full => rows.Count >= MaxHeight || (long)rows.Count * w >= MaxPixels;
    public int[] Row(int i) => rows[i];

    static int Diff(int a, int b) => Math.Abs((a >> 16 & 255) - (b >> 16 & 255)) + Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) + Math.Abs((a & 255) - (b & 255));

    static int Sum(int a) => (a >> 16 & 255) + (a >> 8 & 255) + (a & 255);
    /// 兩個點是不是同一筆劃：1＝是，-1＝不是，0＝說不準（方向一樣、深淺差很多，例如變色的外框）。比的是和旁邊差多少，不是顏色本身：滑鼠底下那一列會變色，字的形狀不會。
    /// flip＝整格的深淺反過來看：有的清單滑鼠底下是深底白字，平常是白底黑字。
    int Alike(int p, int q, int flip) => Math.Min(Near(light[p] - light[p - 1], flip * (lastLight[q] - lastLight[q - 1])), Near(light[p] - light[p - w], flip * (lastLight[q] - lastLight[q - w])));
    static int Near(int a, int b) { if (Math.Abs(a - b) <= 30) return 1; if (a > 0 != b > 0 || Math.Abs(a) < 12 || Math.Abs(b) < 12) return -1; a = Math.Abs(a); b = Math.Abs(b); return Math.Min(a, b) * 5 >= Math.Max(a, b) * 2 ? 1 : 0; }
    /// 整格幾乎只有一條橫線：卡片的外框、分隔線。到處都長一樣，看不出捲到哪。
    bool Line(List<int> at) { int most = 0, n = 0, row = -1; foreach (var p in at) { if (p / w != row) { row = p / w; n = 0; } most = Math.Max(most, ++n); } return most >= at.Count * .6; }

    /// mouse＝滑鼠在這塊畫面的第幾行，不在裡面就是 -1。
    public Step Add(int[] f, int mouse = -1)
    {
        for (int i = 0; i < f.Length; i++) light[i] = Sum(f[i]);
        if (!any) { any = true; mouseWas = mouse; (light, lastLight) = (lastLight, light); Array.Copy(f, last, f.Length); for (int r = 0; r < h; r++) rows.Add(f.AsSpan(r * w, w).ToArray()); return Step.Moved; }
        // 找邊緣（文字、線條），按小格分開。只留有變動的格子
        const int CellW = 48, CellH = 20; int across = (w + CellW - 1) / CellW, step = Math.Max(1, w * h / 400_000); var cells = new Dictionary<int, (List<int> At, int[] New)>();
        for (int i = w + 1; i < f.Length; i += step) { if (Diff(f[i], f[i - 1]) < 48 && Diff(f[i], f[i - w]) < 48) continue; int c = i / w / CellH * across + i % w / CellW; if (!cells.TryGetValue(c, out var l)) cells[c] = l = (new(), new int[1]); l.At.Add(i); if (Diff(f[i], last[i]) > 30) l.New[0]++; }
        var live = cells.Values.Where(l => l.New[0] >= 3 && l.At.Count >= 6).Select(l => l.At).ToList();
        if (live.Count == 0 || live.Count < cells.Count * .06 || live.Count <= 8 && live.Count < cells.Count * .5) return Step.Same; // 只有一小塊在動：游標、廣告、影片
        var words = live.Where(l => !Line(l)).ToList(); int d = Shift(words.Count >= 12 ? words : live); if (d == 0) return live.Count < cells.Count * .25 ? Step.Same : Step.Lost;
        y += d; int still = 0; while (still < h && Calm(f, still)) still++;
        // 滑鼠底下變亮的那列：現在在滑鼠底下的，留之前沒變亮的樣子；剛才在滑鼠底下的，換成現在恢復原狀的
        var (a, b) = Band(f, mouse); if (mouseWas >= 0) { var (a2, b2) = Band(f, mouseWas - d); if (a2 > still && (b2 < a || a2 > b)) for (int r = a2; r <= b2; r++) f.AsSpan(r * w, w).CopyTo(rows[y + r]); } mouseWas = mouse;
        if (y + h > rows.Count && !Full)
        {
            // 不只接最下面那條，連重疊的下半部也換成新的：黏在底部的按鈕列會被蓋掉。最上面不動，黏在頂端的標題列才不會跑進來
            int from = Math.Min(Math.Max((int)Math.Min(h * .4, (h - d) / 2.0), still), h - d);
            from = Seam(f, from, Math.Min(still, from));
            for (int r = Math.Max(from, -y); r < h; r++) { var line = f.AsSpan(r * w, w); int at = y + r; if (at < rows.Count) { if (r < a || r > b) line.CopyTo(rows[at]); } else rows.Add(line.ToArray()); }
        }
        Array.Copy(f, last, f.Length); (light, lastLight) = (lastLight, light); return Step.Moved;
    }
    /// 從這一行往上往下，和已經接好的顏色不一樣的一整段。太長的不是清單的一列，不理它。
    (int From, int To) Band(int[] f, int at)
    {
        bool Off(int r) { if (r < 0 || r >= h || y + r < 0 || y + r >= rows.Count) return false; var old = rows[y + r]; int n = 0; for (int x = 0, s = r * w; x < w; x += 2) if (Diff(f[s + x], old[x]) > 12) n++; return n > w * .1; }
        int a = at, b = at; if (!Off(at)) return (0, -1); while (Off(a - 1)) a--; while (Off(b + 1)) b++; return b - a > h * .6 ? (0, -1) : (a, b);
    }
    /// 接縫往上挪一點，找新舊兩張最像的那一行，變亮的那列才不會只亮一半。
    int Seam(int[] f, int from, int top)
    {
        int low = Math.Max(Math.Max(top, -y), from - 90), n = from - low + 1; if (n < 2) return from; var off = new int[n]; for (int i = 0; i < n; i++) { int at = y + from - i; if (at >= rows.Count) { off[i] = w; continue; } var old = rows[at]; int s = (from - i) * w; for (int x = 0; x < w; x++) if (Diff(f[s + x], old[x]) > 24) off[i]++; }
        int ok = off.Min() + w / 50; return from - Array.FindIndex(off, o => o <= ok);
    }
    bool Calm(int[] f, int r) { for (int c = r * w, e = c + w; c < e; c += 3) if (Diff(f[c], last[c]) > 30) return false; return true; }
    static List<T> Thin<T>(List<T> p, int n) { if (p.Count <= n) return p; var o = new List<T>(n); for (int i = 0; i < n; i++) o.Add(p[(int)((long)i * p.Count / n)]); return o; }

    /// 往下捲了幾個像素（往上是負的）；對不起來就是 0。每個小格投一票，所以閃個不停的廣告只佔幾票，蓋不過正文。
    int Shift(List<List<int>> live)
    {
        int far = (int)(h * .85); var few = Thin(live, 300).Select(l => Thin(l, 12).ToArray()).ToArray(); var rough = new List<(int V, double Score, int D)>(); for (int d = -far; d <= far; d++) if (d != 0) { int v = Votes(few, d, .8, out int all); if (v > 0) rough.Add((v, Score((v, all, d)), d)); }
        var fine = Thin(live, 900).Select(l => Thin(l, 60).ToArray()).ToArray(); var top = rough.OrderByDescending(r => r.V).ThenBy(r => Math.Abs(r.D)).Take(16).Union(rough.OrderByDescending(r => r.Score).ThenBy(r => Math.Abs(r.D)).Take(16)).Select(r => (V: Votes(fine, r.D, .92, out int of), Of: Math.Max(1, of), r.D)).OrderByDescending(r => r.Of >= 12 && r.V >= r.Of * .95).ThenByDescending(Score).ThenBy(r => Math.Abs(r.D)).ToList(); if (top.Count == 0) return 0;
        var best = top[0]; double next = top.Where(r => Math.Abs(r.D - best.D) > 2).Select(Score).DefaultIfEmpty(0).Max();
        return best.V >= Math.Min(3, best.Of) && best.V >= best.Of * .2 && best.V > 0 && (Score(best) >= next * 1.5 || best.V >= best.Of * .75) ? best.D : 0; // 要明顯贏過第二名，寧可說接不上也不要接錯
    }
    /// 票數再乘上命中比例的三次方：清單的版面會重複，捲得少的錯答案重疊多、票也多，但只中一半；對的答案票少卻幾乎全中。幾乎全中的（至少 12 格）永遠優先。
    static double Score((int V, int Of, int D) r) => r.V * Math.Pow((double)r.V / r.Of, 3);
    int Votes(int[][] cells, int d, double need, out int of)
    {
        int yes = 0, move = d * w; of = 0; foreach (var c in cells) { int hit = 0, all = 0, hit2 = 0, all2 = 0, use = 0; foreach (var p in c) { int q = p + move; if (q <= w || q >= last.Length) continue; use++; int same = Alike(p, q, 1), turned = Alike(p, q, -1); if (same != 0) { all++; if (same > 0) hit++; } if (turned != 0) { all2++; if (turned > 0) hit2++; } } if (use < 5 || use < c.Length * .6) continue; bool Sure(int n) => n >= 5 && n >= c.Length * .6; bool ok = Sure(all) && hit >= all * need || Sure(all2) && hit2 >= all2 * need; if (!ok && !Sure(all)) continue; of++; if (ok) yes++; }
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
