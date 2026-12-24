namespace DynamicIsland.Services;

/// 邊錄邊寫的 GIF 編碼器。每張圖只存有變動的範圍，各自挑 255 個顏色。
public sealed class GifWriter : IDisposable
{
    readonly Stream f; readonly int w, h; readonly int[] shown; bool any;
    byte[]? held; int delay; // 要等到下一張有變動時，才知道這一張停留多久
    public GifWriter(Stream s, int width, int height)
    {
        (f, w, h) = (s, width, height); shown = new int[w * h];
        f.Write("GIF89a"u8); Short(f, w); Short(f, h); f.Write([0x70, 0, 0]); f.Write([0x21, 0xFF, 11]); f.Write("NETSCAPE2.0"u8); f.Write([3, 1, 0, 0, 0]);
    }
    static void Short(Stream s, int v) { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); }

    /// px 是 0x00RRGGBB；cs 是這張要停留的時間，單位 1/100 秒。
    public void Add(int[] px, int cs)
    {
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        if (!any) { (x0, y0, x1, y1) = (0, 0, w - 1, h - 1); }
        else for (int y = 0, i = 0; y < h; y++) for (int x = 0; x < w; x++, i++) if (Differs(px[i], shown[i])) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; y1 = y; }
        if (x1 < 0) { delay += cs; return; }
        Flush(); delay = cs; held = Encode(px, x0, y0, x1 - x0 + 1, y1 - y0 + 1); any = true;
    }
    static bool Differs(int a, int b) => a != b && (Math.Abs((a >> 16 & 255) - (b >> 16 & 255)) > 3 || Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) > 3 || Math.Abs((a & 255) - (b & 255)) > 3);

    void Flush() { if (held == null) return; f.Write([0x21, 0xF9, 4, 0x05]); Short(f, Math.Clamp(delay, 2, 65535)); f.Write([255, 0]); f.Write(held); held = null; } // 不清畫面，第 255 色是透明

    byte[] Encode(int[] px, int x0, int y0, int bw, int bh)
    {
        var idx = new byte[bw * bh]; var count = new int[32768]; var use = new bool[bw * bh];
        for (int y = 0, i = 0; y < bh; y++) for (int x = 0; x < bw; x++, i++) { int at = (y0 + y) * w + x0 + x, c = px[at]; if (any && !Differs(c, shown[at])) continue; use[i] = true; shown[at] = c; count[Bin(c)]++; }
        var (pal, map) = Palette(count);
        for (int y = 0, i = 0; y < bh; y++) for (int x = 0; x < bw; x++, i++) idx[i] = use[i] ? map[Bin(px[(y0 + y) * w + x0 + x])] : (byte)255;
        var o = new MemoryStream(); o.WriteByte(0x2C); Short(o, x0); Short(o, y0); Short(o, bw); Short(o, bh); o.WriteByte(0x87); o.Write(pal); Lzw(o, idx); return o.ToArray();
    }
    static int Bin(int c) => (c >> 9 & 0x7C00) | (c >> 6 & 0x3E0) | (c >> 3 & 0x1F);

    /// 中位切割法：一直把最大的一群顏色切成兩半，直到有 255 群。
    static (byte[], byte[]) Palette(int[] count)
    {
        var bins = Enumerable.Range(0, 32768).Where(i => count[i] > 0).ToArray(); var pal = new byte[768]; var map = new byte[32768]; if (bins.Length == 0) return (pal, map);
        static int Ch(int b, int k) => b >> (10 - 5 * k) & 31;
        (int A, int N, int Axis, double Weight) Box(int a, int n)
        {
            int axis = 0, wide = -1; long sum = 0; for (int i = a; i < a + n; i++) sum += count[bins[i]];
            for (int k = 0; k < 3; k++) { int lo = 31, hi = 0; for (int i = a; i < a + n; i++) { int v = Ch(bins[i], k); if (v < lo) lo = v; if (v > hi) hi = v; } if (hi - lo > wide) { wide = hi - lo; axis = k; } }
            return (a, n, axis, n < 2 ? -1 : wide * Math.Sqrt(sum));
        }
        var q = new PriorityQueue<(int A, int N, int Axis, double Weight), double>(); void Put((int, int, int, double W) b) => q.Enqueue(b, -b.W); Put(Box(0, bins.Length));
        while (q.Count < 255 && q.Peek().Weight > 0)
        {
            var b = q.Dequeue(); Array.Sort(bins, b.A, b.N, Comparer<int>.Create((x, y) => Ch(x, b.Axis) - Ch(y, b.Axis))); long half = 0, run = 0; for (int i = b.A; i < b.A + b.N; i++) half += count[bins[i]]; half /= 2; int cut = 1;
            for (int i = b.A; i < b.A + b.N - 1; i++) { run += count[bins[i]]; cut = i - b.A + 1; if (run >= half) break; }
            Put(Box(b.A, cut)); Put(Box(b.A + cut, b.N - cut));
        }
        int p = 0; foreach (var (b, _) in q.UnorderedItems)
        {
            long n = 0, r = 0, g = 0, bl = 0; for (int i = b.A; i < b.A + b.N; i++) { int c = count[bins[i]]; n += c; r += (long)c * Ch(bins[i], 0); g += (long)c * Ch(bins[i], 1); bl += (long)c * Ch(bins[i], 2); map[bins[i]] = (byte)p; }
            pal[p * 3] = (byte)(r * 255 / (n * 31)); pal[p * 3 + 1] = (byte)(g * 255 / (n * 31)); pal[p * 3 + 2] = (byte)(bl * 255 / (n * 31)); p++;
        }
        return (pal, map);
    }

    static void Lzw(Stream o, byte[] idx)
    {
        o.WriteByte(8); var block = new byte[255]; int have = 0, bits = 0, acc = 0, size = 9, next = 258; var table = new Dictionary<int, int>(4096);
        void Byte(byte b) { block[have++] = b; if (have == 255) { o.WriteByte(255); o.Write(block, 0, 255); have = 0; } }
        void Code(int c) { acc |= c << bits; bits += size; while (bits >= 8) { Byte((byte)acc); acc >>= 8; bits -= 8; } }
        Code(256); int cur = idx[0];
        for (int i = 1; i < idx.Length; i++)
        {
            int key = cur << 8 | idx[i]; if (table.TryGetValue(key, out var hit)) { cur = hit; continue; }
            Code(cur); if (next < 4096) { table[key] = next++; if (next - 1 == 1 << size && size < 12) size++; } else { Code(256); table.Clear(); size = 9; next = 258; } cur = idx[i];
        }
        Code(cur); Code(257); if (bits > 0) Byte((byte)acc); if (have > 0) { o.WriteByte((byte)have); o.Write(block, 0, have); } o.WriteByte(0);
    }

    public void Dispose() { Flush(); f.WriteByte(0x3B); f.Dispose(); }
}
