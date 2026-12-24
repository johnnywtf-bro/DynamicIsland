using System.Text;

namespace DynamicIsland.Services;

/// 產生 QR Code（位元組模式、容錯 M、版本 1～10，最多約 210 個字）。true＝黑點。
public static class Qr
{
    // 每個版本：每塊的容錯碼數、第一組塊數與資料數、第二組塊數與資料數（容錯 M）
    static readonly (int Ec, int N1, int D1, int N2, int D2)[] Spec = [(10, 1, 16, 0, 0), (16, 1, 28, 0, 0), (26, 1, 44, 0, 0), (18, 2, 32, 0, 0), (24, 2, 43, 0, 0), (16, 4, 27, 0, 0), (18, 4, 31, 0, 0), (22, 2, 38, 2, 39), (22, 3, 36, 2, 37), (26, 4, 43, 1, 44)];
    static readonly int[][] Marks = [[], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50]];
    static readonly int[] Exp = new int[512], Log = new int[256];
    static Qr() { for (int i = 0, x = 1; i < 255; i++) { Exp[i] = Exp[i + 255] = x; Log[x] = i; x <<= 1; if (x > 255) x ^= 0x11D; } }

    public static bool[,] Make(string text)
    {
        var data = Encoding.UTF8.GetBytes(text); int v = 1; while (v <= 10 && Room(v) < data.Length) v++; if (v > 10) throw new ArgumentException("文字太長");
        var s = Spec[v - 1]; int total = s.N1 * s.D1 + s.N2 * s.D2; var bits = new List<bool>(); void Put(int x, int n) { for (int i = n - 1; i >= 0; i--) bits.Add((x >> i & 1) == 1); }
        Put(4, 4); Put(data.Length, v < 10 ? 8 : 16); foreach (var b in data) Put(b, 8); Put(0, Math.Min(4, total * 8 - bits.Count)); while (bits.Count % 8 != 0) bits.Add(false); for (int i = 0; bits.Count < total * 8; i++) Put(i % 2 == 0 ? 0xEC : 0x11, 8);
        var words = Enumerable.Range(0, total).Select(i => (byte)Enumerable.Range(0, 8).Aggregate(0, (a, k) => a << 1 | (bits[i * 8 + k] ? 1 : 0))).ToArray();
        var blocks = new List<(byte[] D, byte[] E)>(); for (int i = 0, at = 0; i < s.N1 + s.N2; i++) { int n = i < s.N1 ? s.D1 : s.D2; var d = words[at..(at + n)]; at += n; blocks.Add((d, Check(d, s.Ec))); }
        var all = new List<byte>(); for (int i = 0; i < Math.Max(s.D1, s.D2); i++) foreach (var b in blocks) if (i < b.D.Length) all.Add(b.D[i]); for (int i = 0; i < s.Ec; i++) foreach (var b in blocks) all.Add(b.E[i]);

        int size = 17 + 4 * v; var best = new bool[0, 0]; int low = int.MaxValue;
        for (int mask = 0; mask < 8; mask++) { var (m, f) = Frame(v, size); Fill(m, f, size, all, mask); Format(m, size, mask); int p = Penalty(m, size); if (p < low) { low = p; best = m; } }
        return best;
    }
    static int Room(int v) { var s = Spec[v - 1]; return s.N1 * s.D1 + s.N2 * s.D2 - (v < 10 ? 2 : 3); }

    static byte[] Check(byte[] d, int n)
    {
        var g = new int[n + 1]; g[0] = 1; for (int i = 0; i < n; i++) for (int j = i + 1; j > 0; j--) g[j] ^= g[j - 1] == 0 ? 0 : Exp[Log[g[j - 1]] + i];
        var r = new int[d.Length + n]; for (int i = 0; i < d.Length; i++) r[i] = d[i]; for (int i = 0; i < d.Length; i++) if (r[i] != 0) { int l = Log[r[i]]; for (int j = 0; j <= n; j++) if (g[j] != 0) r[i + j] ^= Exp[l + Log[g[j]]]; }
        return r[d.Length..].Select(x => (byte)x).ToArray();
    }

    /// 固定的圖案：三個定位角、對齊點、時序線。f＝這格不能放資料。
    static (bool[,] M, bool[,] F) Frame(int v, int n)
    {
        var m = new bool[n, n]; var f = new bool[n, n]; void Set(int y, int x, bool b) { if (y < 0 || x < 0 || y >= n || x >= n) return; m[y, x] = b; f[y, x] = true; }
        foreach (var (cy, cx) in new[] { (3, 3), (3, n - 4), (n - 4, 3) }) for (int y = -4; y <= 4; y++) for (int x = -4; x <= 4; x++) { int r = Math.Max(Math.Abs(x), Math.Abs(y)); Set(cy + y, cx + x, r is 0 or 1 or 3); }
        for (int i = 8; i < n - 8; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        var a = Marks[v - 1]; foreach (var cy in a) foreach (var cx in a) if (!(cy == 6 && cx == 6 || cy == 6 && cx == n - 7 || cy == n - 7 && cx == 6)) for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++) Set(cy + y, cx + x, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
        for (int i = 0; i < 9; i++) { if (i != 6) { f[8, i] = f[i, 8] = true; } if (i < 8) f[8, n - 1 - i] = f[n - 1 - i, 8] = true; } Set(n - 8, 8, true);
        if (v >= 7) { int r = v; for (int i = 0; i < 12; i++) r = r << 1 ^ (r >> 11) * 0x1F25; int b = v << 12 | r; for (int i = 0; i < 18; i++) { bool on = (b >> i & 1) == 1; Set(n - 11 + i % 3, i / 3, on); Set(i / 3, n - 11 + i % 3, on); } }
        return (m, f);
    }
    static void Fill(bool[,] m, bool[,] f, int n, List<byte> all, int mask)
    {
        int k = 0; bool up = true;
        for (int x = n - 1; x > 0; x -= 2, up = !up)
        {
            if (x == 6) x--; for (int i = 0; i < n; i++) for (int j = 0; j < 2; j++) { int y = up ? n - 1 - i : i, c = x - j; if (f[y, c]) continue; bool b = k < all.Count * 8 && (all[k / 8] >> (7 - k % 8) & 1) == 1; k++; m[y, c] = b ^ Mask(mask, y, c); }
        }
    }
    static bool Mask(int k, int y, int x) => k switch { 0 => (y + x) % 2 == 0, 1 => y % 2 == 0, 2 => x % 3 == 0, 3 => (y + x) % 3 == 0, 4 => (y / 2 + x / 3) % 2 == 0, 5 => y * x % 2 + y * x % 3 == 0, 6 => (y * x % 2 + y * x % 3) % 2 == 0, _ => ((y + x) % 2 + y * x % 3) % 2 == 0 };
    static void Format(bool[,] m, int n, int mask)
    {
        int d = mask, r = d; for (int i = 0; i < 10; i++) r = r << 1 ^ (r >> 9) * 0x537; int b = (d << 10 | r) ^ 0x5412; bool Bit(int i) => (b >> i & 1) == 1; // 容錯 M 的代號是 00
        for (int i = 0; i <= 5; i++) m[i, 8] = Bit(i); m[7, 8] = Bit(6); m[8, 8] = Bit(7); m[8, 7] = Bit(8); for (int i = 9; i < 15; i++) m[8, 14 - i] = Bit(i);
        for (int i = 0; i < 8; i++) m[8, n - 1 - i] = Bit(i); for (int i = 8; i < 15; i++) m[n - 15 + i, 8] = Bit(i); m[n - 8, 8] = true;
    }
    static int Penalty(bool[,] m, int n)
    {
        int p = 0, dark = 0; for (int t = 0; t < 2; t++) for (int y = 0; y < n; y++) { int run = 0; bool last = false; for (int x = 0; x < n; x++) { bool b = t == 0 ? m[y, x] : m[x, y]; if (t == 0 && b) dark++; if (x > 0 && b == last) { run++; if (run == 5) p += 3; else if (run > 5) p++; } else run = 1; last = b; } }
        for (int y = 0; y + 1 < n; y++) for (int x = 0; x + 1 < n; x++) if (m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) p += 3; return p + Math.Abs(dark * 20 / (n * n) - 10) * 10;
    }
}
