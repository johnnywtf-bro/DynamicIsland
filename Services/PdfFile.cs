using System.IO.Compression;
using System.Text;

namespace DynamicIsland.Services;

/// 給使用者看的錯誤，訊息可以直接顯示。
public sealed class FileToolException(string say) : Exception(say);

sealed record PdfRef(int Num);
sealed record PdfName(string V);
/// 數字、字串、true、null：照原本的樣子抄過去，不重新解讀。
sealed record PdfRaw(byte[] V) { public override string ToString() => Encoding.Latin1.GetString(V); }
sealed class PdfDict : Dictionary<string, object> { }
sealed record PdfStream(PdfDict Dict, int At, int Length);

/// 讀 PDF 的結構，只為了把頁面搬到新檔案，頁面內容原封不動，所以文字還是能選取、不會變模糊。
sealed class PdfFile
{
    readonly byte[] b; readonly Dictionary<int, (int Kind, long A, int B)> where = new(); readonly Dictionary<int, object> cache = new(); readonly HashSet<int> opening = new(); PdfDict trailer = new(); bool rebuilt;
    /// 每一頁的內容，已經把從上層繼承來的紙張大小、方向補進去。
    public readonly List<(int Num, PdfDict Page)> Pages = new();
    static readonly PdfRaw Null = new("null"u8.ToArray());

    public PdfFile(string path)
    {
        if (new FileInfo(path).Length > 1_500_000_000) throw new FileToolException("這個 PDF 太大了（超過 1.5 GB）");
        b = File.ReadAllBytes(path); int head = Find("%PDF-"u8, 0, Math.Min(b.Length, 2048)); if (head < 0) throw new FileToolException($"「{Path.GetFileName(path)}」不是 PDF，或檔案壞了");
        if (head > 0) b = b[head..]; // 有些檔案前面多了幾個字，位置要從 %PDF 開始算
        try { FromXref(); Load(); }
        catch (Exception e) when (e is not FileToolException) { try { Rebuild(); Load(); } catch (Exception x) when (x is not FileToolException) { Log.Write("讀 PDF", x); throw new FileToolException($"「{Path.GetFileName(path)}」的內容壞了，讀不出來"); } }
        void Load()
        {
            if (trailer.ContainsKey("Encrypt")) throw new FileToolException($"「{Path.GetFileName(path)}」有密碼保護，不能合併或拆頁");
            Pages.Clear(); var root = Get(trailer["Root"]) as PdfDict ?? throw new InvalidDataException("沒有 Root"); Walk(root["Pages"], new(), new(), 0); try { Names(root); } catch (Exception e) when (e is InvalidDataException or FormatException) { } if (Pages.Count == 0) throw new InvalidDataException("沒有頁面");
            if (rebuilt && Get(root["Pages"]) is PdfDict top && Int(top, "Count", 0) is var n && n > Pages.Count) throw new FileToolException($"「{Path.GetFileName(path)}」不完整，{n} 頁裡只剩 {Pages.Count} 頁讀得到。重新下載或存一次再試"); // 不要默默少頁
        }
    }

    // ── 頁面 ──
    static readonly string[] Inherit = ["Resources", "MediaBox", "CropBox", "Rotate"], Skip = ["Parent", "StructParents", "B", "Thumb", "PieceInfo", "Metadata", "Tabs"];
    void Walk(object node, PdfDict from, HashSet<int> seen, int deep)
    {
        int num = node is PdfRef r ? r.Num : 0; if (deep > 60 || num != 0 && !seen.Add(num)) return; if (Get(node) is not PdfDict d) return;
        var mine = new PdfDict(); foreach (var k in Inherit) if (d.TryGetValue(k, out var v) && !IsNull(v)) mine[k] = v; else if (from.TryGetValue(k, out v)) mine[k] = v;
        if (d.TryGetValue("Kids", out var kids) && Get(kids) is List<object> list) { foreach (var k in list) Walk(k, mine, seen, deep + 1); return; }
        if (d.GetValueOrDefault("Type") is PdfName { V: "Pages" }) return;
        var page = new PdfDict(); foreach (var (k, v) in d) if (!Skip.Contains(k)) page[k] = v; foreach (var (k, v) in mine) page[k] = v; page["Type"] = new PdfName("Page"); Pages.Add((num, page));
    }
    bool IsNull(object o) => Get(o) is PdfRaw r && r.V.AsSpan().SequenceEqual("null"u8);

    // ── 有名字的連結目標 ──
    readonly Dictionary<string, object> dests = new();
    /// 目錄的連結常常只寫目標的名字，名單在檔案最上層，搬頁面時帶不走，所以要先換成真正的頁面。
    void Names(PdfDict root)
    {
        dests.Clear(); void Put(string k, object v) { var o = Get(v); if (o is PdfDict d && d.TryGetValue("D", out var a)) o = Get(a); if (o is List<object>) dests.TryAdd(k, o); }
        if (root.TryGetValue("Dests", out var old) && Get(old) is PdfDict od) foreach (var (k, v) in od) Put(k, v); if (root.TryGetValue("Names", out var n) && Get(n) is PdfDict nd && nd.TryGetValue("Dests", out var t)) Tree(t, 0);
        void Tree(object node, int deep) { if (deep > 40 || dests.Count > 200000 || Get(node) is not PdfDict d) return; if (d.TryGetValue("Names", out var l) && Get(l) is List<object> a) for (int i = 0; i + 1 < a.Count; i += 2) if (Get(a[i]) is PdfRaw k) Put(Text(k), a[i + 1]); if (d.TryGetValue("Kids", out var c) && Get(c) is List<object> kids) foreach (var k in kids) Tree(k, deep + 1); }
    }
    static string Text(PdfRaw r)
    {
        var s = r.ToString(); if (s.StartsWith('<')) { var h = string.Concat(s.Where(Uri.IsHexDigit)); if (h.Length % 2 == 1) h += "0"; return Encoding.Latin1.GetString(Convert.FromHexString(h)); } if (!s.StartsWith('(')) return s; var o = new StringBuilder();
        for (int i = 1; i < s.Length - 1; i++)
        {
            if (s[i] != '\\') { o.Append(s[i]); continue; } if (++i >= s.Length - 1) break; char c = s[i];
            if (c is >= '0' and <= '7') { int v = 0, k = 0; for (; k < 3 && i < s.Length - 1 && s[i] is >= '0' and <= '7'; k++, i++) v = v * 8 + s[i] - '0'; i--; o.Append((char)(v & 255)); } else if (c == '\r') { if (s[i + 1] == '\n') i++; } else if (c != '\n') o.Append(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', _ => c });
        }
        return o.ToString();
    }
    /// 連結的目標如果是名字，換成頁面；其他原樣傳回。
    public object Dest(object o) => Get(o) switch { PdfName n when dests.TryGetValue(n.V, out var a) => a, PdfRaw r when dests.TryGetValue(Text(r), out var a) => a, _ => o };

    // ── 物件 ──
    public object Get(object o) { for (int i = 0; i < 20 && o is PdfRef r; i++) o = Get(r.Num); return o; }
    public object Get(int num)
    {
        if (cache.TryGetValue(num, out var o)) return o; if (!where.TryGetValue(num, out var w) || w.Kind == 0) return Null;
        if (!opening.Add(num)) return Null;
        try { return cache[num] = w.Kind == 1 ? At((int)w.A, num) : FromPack((int)w.A, num); } finally { opening.Remove(num); }
    }
    public ReadOnlySpan<byte> Bytes(PdfStream s) => b.AsSpan(s.At, s.Length);

    object At(int off, int num)
    {
        if (off < 0 || off >= b.Length) throw new InvalidDataException("位置超出檔案"); var x = new Lexer(b, off); if (x.Read() is not PdfRaw n || n.ToString() != num.ToString()) throw new InvalidDataException($"物件 {num} 不在原位"); x.Read(); if (x.Read() is not PdfRaw k || k.ToString() != "obj") throw new InvalidDataException("少了 obj");
        var o = x.Read(); if (o is not PdfDict d) return o; x.Blank(); if (!x.Starts("stream"u8)) return d;
        int at = x.I + 6; if (at < b.Length && b[at] == '\r') at++; if (at < b.Length && b[at] == '\n') at++;
        int len = d.TryGetValue("Length", out var l) && Get(l) is PdfRaw lr && int.TryParse(lr.ToString(), out var n0) ? n0 : -1; // 長度寫錯的檔案很常見，要對一下後面是不是 endstream
        if (len < 0 || (long)at + len > b.Length || !Ends(at + len)) { int e = Find("endstream"u8, at, b.Length); if (e < 0) throw new InvalidDataException("少了 endstream"); if (e > at && b[e - 1] == '\n') e--; if (e > at && b[e - 1] == '\r') e--; len = e - at; }
        return new PdfStream(d, at, len);
    }
    bool Ends(int i) { var x = new Lexer(b, i); x.Blank(); return x.Starts("endstream"u8); }

    readonly Dictionary<int, Dictionary<int, object>> packs = new();
    object FromPack(int pack, int num)
    {
        if (!packs.TryGetValue(pack, out var all))
        {
            all = packs[pack] = new(); if (Get(pack) is not PdfStream s) throw new InvalidDataException("物件包不見了"); var raw = Decode(s); int n = Int(s.Dict, "N"), first = Int(s.Dict, "First"); var h = new Lexer(raw, 0);
            var list = new List<(int Num, int Off)>(); for (int i = 0; i < n; i++) list.Add((int.Parse(h.Read().ToString()!), int.Parse(h.Read().ToString()!))); foreach (var (k, off) in list) all.TryAdd(k, new Lexer(raw, first + off).Read());
        }
        return all.GetValueOrDefault(num, Null);
    }
    int Int(PdfDict d, string k, int none = -1) => d.TryGetValue(k, out var v) && Get(v) is PdfRaw r && int.TryParse(r.ToString(), out var i) ? i : none >= 0 ? none : throw new InvalidDataException("少了 " + k);

    /// 只用來讀目錄和物件包；圖片、文字都不解開。
    byte[] Decode(PdfStream s)
    {
        var f = s.Dict.TryGetValue("Filter", out var v) ? Get(v) : null; if (f is List<object> l) f = l.Count == 0 ? null : l.Count == 1 ? Get(l[0]) : throw new InvalidDataException("不支援的壓縮"); if (f == null) return Bytes(s).ToArray();
        if (f is not PdfName { V: "FlateDecode" or "Fl" }) throw new InvalidDataException("不支援的壓縮"); var o = new MemoryStream();
        using (var z = new ZLibStream(new MemoryStream(b, s.At, s.Length), CompressionMode.Decompress)) { var buf = new byte[65536]; try { int n; while ((n = z.Read(buf)) > 0) { o.Write(buf, 0, n); if (o.Length > 400_000_000) throw new FileToolException("這個 PDF 的內容不正常"); } } catch (InvalidDataException) when (o.Length > 0) { } }
        var p = s.Dict.TryGetValue("DecodeParms", out v) ? Get(v) : null; if (p is List<object> pl) p = pl.Count > 0 ? Get(pl[0]) : null; var d = o.ToArray(); if (p is not PdfDict q || Int(q, "Predictor", 1) < 10) return d;
        int bpp = Math.Max(1, Int(q, "Colors", 1) * Int(q, "BitsPerComponent", 8) / 8), row = (Int(q, "Columns", 1) * Int(q, "Colors", 1) * Int(q, "BitsPerComponent", 8) + 7) / 8, rows = d.Length / (row + 1); var r = new byte[rows * row];
        for (int y = 0; y < rows; y++) for (int x = 0; x < row; x++)
            {
                int a = x >= bpp ? r[y * row + x - bpp] : 0, u = y > 0 ? r[(y - 1) * row + x] : 0, c = x >= bpp && y > 0 ? r[(y - 1) * row + x - bpp] : 0, e = a + u - c, pa = Math.Abs(e - a), pb = Math.Abs(e - u), pc = Math.Abs(e - c);
                r[y * row + x] = (byte)(d[y * (row + 1) + 1 + x] + d[y * (row + 1)] switch { 1 => a, 2 => u, 3 => (a + u) / 2, 4 => pa <= pb && pa <= pc ? a : pb <= pc ? u : c, _ => 0 });
            }
        return r;
    }

    // ── 目錄 ──
    void FromXref()
    {
        int s = b.AsSpan().LastIndexOf("startxref"u8); if (s < 0) throw new InvalidDataException("沒有 startxref"); long next = long.Parse(new Lexer(b, s + 9).Read().ToString()!); var seen = new HashSet<long>(); var todo = new Queue<long>(); todo.Enqueue(next); bool first = true;
        while (todo.TryDequeue(out var off))
        {
            if (!seen.Add(off)) continue; if (off < 0 || off >= b.Length) throw new InvalidDataException("目錄位置不對"); var x = new Lexer(b, (int)off); x.Blank(); PdfDict t;
            if (x.Starts("xref"u8))
            {
                x.I += 4;
                while (true)
                {
                    var o = x.Read().ToString(); if (o == "trailer") break; int from = int.Parse(o!), n = int.Parse(x.Read().ToString()!); if (n > 20_000_000) throw new InvalidDataException("目錄太大");
                    for (int i = 0; i < n; i++) { long a = long.Parse(x.Read().ToString()!); x.Read(); var k = x.Read().ToString(); where.TryAdd(from + i, k == "n" ? (1, a, 0) : (0, 0, 0)); }
                }
                t = (PdfDict)x.Read(); if (t.TryGetValue("XRefStm", out var h)) todo.Enqueue(long.Parse(h.ToString()!));
            }
            else
            {
                int num = int.Parse(x.Read().ToString()!); if (At((int)off, num) is not PdfStream st) throw new InvalidDataException("目錄不對"); t = st.Dict; var d = Decode(st); var w = ((List<object>)Get(t["W"])).Select(v => int.Parse(v.ToString()!)).ToArray(); if (w.Length < 3 || w.Any(v => v is < 0 or > 8)) throw new InvalidDataException("目錄不對");
                var idx = t.TryGetValue("Index", out var iv) ? ((List<object>)Get(iv)).Select(v => int.Parse(v.ToString()!)).ToArray() : [0, Int(t, "Size")]; int p = 0, size = w.Sum(); long Take(int n, long none) { if (n == 0) return none; long v = 0; while (n-- > 0) v = v << 8 | d[p++]; return v; }
                for (int k = 0; k + 1 < idx.Length; k += 2) for (int i = 0; i < idx[k + 1] && p + size <= d.Length; i++) { long kind = Take(w[0], 1), a = Take(w[1], 0), c = Take(w[2], 0); where.TryAdd(idx[k] + i, kind is 1 or 2 ? ((int)kind, a, (int)c) : (0, 0, 0)); }
            }
            foreach (var (k, v) in t) trailer.TryAdd(k, v); if (first && !trailer.ContainsKey("Root") && !t.ContainsKey("Prev")) throw new InvalidDataException("沒有 Root"); first = false; if (t.TryGetValue("Prev", out var prev)) todo.Enqueue(long.Parse(prev.ToString()!.Split('.')[0]));
        }
    }

    /// 目錄壞掉時，把整個檔案掃一遍找出每個物件。
    void Rebuild()
    {
        if (rebuilt) throw new InvalidDataException("已經重建過"); rebuilt = true; where.Clear(); cache.Clear(); packs.Clear(); opening.Clear(); var old = trailer; trailer = new();
        for (int i = 0; (i = Find("obj"u8, i, b.Length)) >= 0; i += 3)
        {
            int j = i - 1; static bool Ws(byte c) => c is 32 or 10 or 13 or 9; while (j >= 0 && Ws(b[j])) j--; int e = j; while (j >= 0 && char.IsAsciiDigit((char)b[j])) j--; if (e == j || j < 0 || !Ws(b[j])) continue; while (j >= 0 && Ws(b[j])) j--; e = j; while (j >= 0 && char.IsAsciiDigit((char)b[j])) j--;
            if (e > j && e - j < 9) where[int.Parse(Encoding.ASCII.GetString(b, j + 1, e - j))] = (1, j + 1, 0);
        }
        for (int i = 0; (i = Find("trailer"u8, i, b.Length)) >= 0; i += 7) try { if (new Lexer(b, i + 7).Read() is PdfDict t) foreach (var (k, v) in t) trailer[k] = v; } catch (InvalidDataException) { }
        foreach (var n in where.Keys.Order().ToArray())
        {
            object o; try { o = Get(n); } catch (Exception e) when (e is InvalidDataException or FormatException) { where.Remove(n); continue; }
            if (o is PdfDict { } d && d.GetValueOrDefault("Type") is PdfName { V: "Catalog" }) trailer["Root"] = new PdfRef(n);
            if (o is PdfStream s && s.Dict.GetValueOrDefault("Type") is PdfName { V: var kind }) { if (kind == "XRef") foreach (var (k, v) in s.Dict) if (k is "Root" or "Encrypt") trailer[k] = v; if (kind == "ObjStm") try { FromPack(n, -1); foreach (var (k, v) in packs[n]) { if (where.TryAdd(k, (2, n, 0))) if (v is PdfDict c && c.GetValueOrDefault("Type") is PdfName { V: "Catalog" }) trailer["Root"] = new PdfRef(k); } } catch (Exception e) when (e is InvalidDataException or FormatException) { } }
        }
        if (old.TryGetValue("Encrypt", out var enc)) trailer.TryAdd("Encrypt", enc);
    }

    int Find(ReadOnlySpan<byte> s, int from, int to) { if (from >= to) return -1; int i = b.AsSpan(from, to - from).IndexOf(s); return i < 0 ? -1 : from + i; }

    sealed class Lexer(byte[] b, int at)
    {
        public int I = at; int deep; static bool Ws(byte c) => c is 0 or 9 or 10 or 12 or 13 or 32; static bool Cut(byte c) => Ws(c) || c is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';
        public void Blank() { while (I < b.Length) if (Ws(b[I])) I++; else if (b[I] == '%') while (I < b.Length && b[I] is not (10 or 13)) I++; else return; }
        public bool Starts(ReadOnlySpan<byte> s) => I + s.Length <= b.Length && b.AsSpan(I, s.Length).SequenceEqual(s);
        PdfRaw Raw(int from) => new(b[from..I]);

        public object Read()
        {
            Blank(); if (I >= b.Length) throw new InvalidDataException("檔案提早結束"); if (++deep > 200) throw new InvalidDataException("太多層"); try { return One(); } finally { deep--; }
        }
        object One()
        {
            int s = I; byte c = b[I];
            if (c == '/') { I++; while (I < b.Length && !Cut(b[I])) I++; return new PdfName(Encoding.Latin1.GetString(b, s + 1, I - s - 1)); }
            if (c == '(') { int n = 0; for (; I < b.Length; I++) { if (b[I] == '\\') I++; else if (b[I] == '(') n++; else if (b[I] == ')' && --n == 0) { I++; return Raw(s); } } throw new InvalidDataException("字串沒結束"); }
            if (Starts("<<"u8))
            {
                I += 2; var d = new PdfDict(); while (true) { Blank(); if (Starts(">>"u8)) { I += 2; return d; } if (Read() is not PdfName k) throw new InvalidDataException("字典不對"); Blank(); if (Starts(">>"u8)) { I += 2; return d; } d[k.V] = Read(); }
            }
            if (c == '<') { while (I < b.Length && b[I] != '>') I++; I = Math.Min(I + 1, b.Length); return Raw(s); }
            if (c == '[') { I++; var l = new List<object>(); while (true) { Blank(); if (I < b.Length && b[I] == ']') { I++; return l; } l.Add(Read()); } }
            while (I < b.Length && !Cut(b[I])) I++; if (I == s) throw new InvalidDataException("看不懂的符號"); var raw = Raw(s);
            if (char.IsAsciiDigit((char)c) && raw.V.All(x => char.IsAsciiDigit((char)x)) && raw.V.Length < 10) // 「12 0 R」是指到別的物件
            {
                int keep = I, j = I; while (j < b.Length && Ws(b[j])) j++; int g = j; while (j < b.Length && char.IsAsciiDigit((char)b[j])) j++; if (j > g && j - g < 6) { int e = j; while (j < b.Length && Ws(b[j])) j++; if (j > e && j < b.Length && b[j] == 'R' && (j + 1 == b.Length || Cut(b[j + 1]))) { I = j + 1; return new PdfRef(int.Parse(raw.ToString())); } } I = keep;
            }
            return raw;
        }
    }
}

/// 寫新的 PDF：頁面可以來自別的 PDF，也可以是圖片。
sealed class PdfWriter : IDisposable
{
    readonly Stream f; readonly List<long> at = [0, 0, 0]; readonly List<int> pages = new(); readonly Dictionary<(PdfFile, int), int> map = new(); readonly Queue<(PdfFile File, int From, int To)> todo = new();
    public int Count => pages.Count;
    public PdfWriter(Stream s) { f = new BufferedStream(s, 1 << 16); Put("%PDF-1.7\n%"); f.Write([0xE2, 0xE3, 0xCF, 0xD3, 10]); pos = 15; }
    long pos; void Put(string s) => Put(Encoding.Latin1.GetBytes(s)); void Put(ReadOnlySpan<byte> s) { f.Write(s); pos += s.Length; }
    int New() { at.Add(0); return at.Count - 1; }
    void Begin(int n) { at[n] = pos; Put($"{n} 0 obj\n"); }

    /// which 從 0 開始。
    public void Add(PdfFile src, IReadOnlyList<int> which, CancellationToken ct = default)
    {
        var mine = which.Select(i => (Page: src.Pages[i], To: New())).ToList(); map.Clear(); foreach (var (p, to) in mine) if (p.Num != 0) map[(src, p.Num)] = to; // 先登記，頁面之間的連結才指得到新位置
        foreach (var (p, to) in mine) { p.Page["Parent"] = Pages0; Begin(to); Write(src, p.Page); Put("\nendobj\n"); pages.Add(to); p.Page.Remove("Parent"); }
        while (todo.TryDequeue(out var t))
        {
            ct.ThrowIfCancellationRequested(); object o; try { o = src.Get(t.From); } catch (Exception e) when (e is InvalidDataException or FormatException) { Log.Write("PDF 裡有壞掉的物件", e); o = new PdfRaw("null"u8.ToArray()); }
            Begin(t.To);
            if (o is PdfStream s) { s.Dict["Length"] = new PdfRaw(Encoding.ASCII.GetBytes(s.Length.ToString())); Write(src, s.Dict); Put("\nstream\n"); Put(src.Bytes(s)); Put("\nendstream"); }
            else if (o is PdfDict d && d.GetValueOrDefault("Type") is PdfName { V: "Page" or "Pages" or "Catalog" }) Put("null"); // 指到沒選的頁面，不要把整本都帶進來
            else Write(src, o);
            Put("\nendobj\n");
        }
    }
    static readonly object Pages0 = new();
    void Write(PdfFile src, object o)
    {
        switch (o)
        {
            case PdfName n: Put("/" + n.V); break;
            case PdfRaw r: Put(r.V); break;
            case PdfRef r: if (!map.TryGetValue((src, r.Num), out var to)) { map[(src, r.Num)] = to = New(); todo.Enqueue((src, r.Num, to)); } Put($"{to} 0 R"); break;
            case PdfDict d: Put("<<"); bool jump = d.GetValueOrDefault("S") is PdfName { V: "GoTo" }; foreach (var (k, v) in d) { Put($"/{k} "); Write(src, k == "Dest" || k == "D" && jump ? src.Dest(v) : v); Put(" "); } Put(">>"); break;
            case List<object> l: Put("["); foreach (var v in l) { Write(src, v); Put(" "); } Put("]"); break;
            default: Put("2 0 R"); break;
        }
    }

    /// 圖片放在一張 A4 裡，橫的圖用橫的紙。
    public void AddImage(byte[] data, int w, int h, bool gray, bool jpeg)
    {
        var (pw, ph) = w > h ? (842.0, 595.0) : (595.0, 842.0); double k = Math.Min(pw / w, ph / h), iw = w * k, ih = h * k; static string N(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        int img = New(), draw = New(), page = New(), c = gray ? 1 : 3; string how = jpeg ? "/Filter/DCTDecode" : $"/Filter/FlateDecode/DecodeParms<</Predictor 15/Colors {c}/BitsPerComponent 8/Columns {w}>>";
        Begin(img); Put($"<</Type/XObject/Subtype/Image/Width {w}/Height {h}/ColorSpace/{(gray ? "DeviceGray" : "DeviceRGB")}/BitsPerComponent 8{how}/Length {data.Length}>>\nstream\n"); Put(data); Put("\nendstream\nendobj\n");
        var s = $"q {N(iw)} 0 0 {N(ih)} {N((pw - iw) / 2)} {N((ph - ih) / 2)} cm /I Do Q"; Begin(draw); Put($"<</Length {s.Length}>>\nstream\n{s}\nendstream\nendobj\n");
        Begin(page); Put($"<</Type/Page/Parent 2 0 R/MediaBox[0 0 {pw} {ph}]/Resources<</XObject<</I {img} 0 R>>>>/Contents {draw} 0 R>>\nendobj\n"); pages.Add(page);
    }

    public void Dispose()
    {
        Begin(1); Put("<</Type/Catalog/Pages 2 0 R>>\nendobj\n"); Begin(2); Put($"<</Type/Pages/Count {pages.Count}/Kids[{string.Join(" ", pages.Select(p => $"{p} 0 R"))}]>>\nendobj\n");
        long x = pos; Put($"xref\n0 {at.Count}\n0000000000 65535 f \n"); for (int i = 1; i < at.Count; i++) Put($"{at[i]:0000000000} 00000 n \n"); Put($"trailer\n<</Size {at.Count}/Root 1 0 R>>\nstartxref\n{x}\n%%EOF\n"); f.Dispose();
    }
}
