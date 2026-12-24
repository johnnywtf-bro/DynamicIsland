using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

/// 手機和電腦互傳檔案。只在使用者按下開始後才開門，只聽區域網路那一張網卡；網址裡有一組每次都不同的密碼，不知道的人連首頁都看不到。
/// 手機只能下載 Shared 裡的檔案，傳來的檔案只會進到指定的資料夾，而且不會覆蓋任何東西。
public sealed class PhoneLink : IDisposable
{
    public string Url { get; private set; } = ""; public bool Running => listener != null; public bool Seen { get; private set; } public int Busy => busy; public string Now { get; private set; } = "";
    public volatile string[] Shared = []; public string Folder = "";
    public event Action? Changed; public event Action<string>? Received; public event Action<string>? Texted;
    public const long MaxFile = 8L << 30; public const int IdleMinutes = 10;
    TcpListener? listener; CancellationTokenSource? stop; string token = ""; int busy, open; DateTime last;

    public void Start(IPAddress ip, int port = 52737)
    {
        Stop(); var t = new TcpListener(ip, port); try { t.Start(16); } catch (SocketException) { t = new TcpListener(ip, 0); t.Start(16); }
        listener = t; stop = new(); token = RandomNumberGenerator.GetString("abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789", 18); Seen = false; last = DateTime.UtcNow; Url = $"http://{ip}:{((IPEndPoint)t.LocalEndpoint).Port}/{token}/"; var ct = stop.Token; _ = Task.Run(() => Accept(t, ct)); Changed?.Invoke();
    }
    public void Stop() { if (listener == null) return; stop!.Cancel(); listener.Stop(); listener = null; Url = ""; token = ""; Now = ""; Changed?.Invoke(); }
    public void Dispose() => Stop();
    /// 太久沒人用就自己關掉。
    public bool Expire() { if (Running && busy == 0 && DateTime.UtcNow - last > TimeSpan.FromMinutes(IdleMinutes)) { Stop(); return true; } return false; }

    /// 可以讓手機連的位址，最可能對的排第一。VPN 和虛擬網卡排後面。
    public static List<(IPAddress Ip, string Name)> Addresses()
    {
        var o = new List<(IPAddress, string, int)>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue; IPInterfaceProperties p; try { p = n.GetIPProperties(); } catch { continue; }
            bool gate = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)), wifi = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, fake = System.Text.RegularExpressions.Regex.IsMatch(n.Description, "virtual|vpn|zerotier|tailscale|wireguard|hyper-v|vmware|tap-|wintun|loopback", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (var a in p.UnicastAddresses.Select(u => u.Address).Where(Private)) o.Add((a, wifi ? "Wi-Fi" : n.Name, (gate ? 0 : 4) + (fake ? 2 : 0) + (wifi ? 0 : 1)));
        }
        return o.OrderBy(x => x.Item3).Select(x => (x.Item1, x.Item2)).ToList();
    }
    static bool Private(IPAddress a) { if (a.AddressFamily != AddressFamily.InterNetwork) return false; var b = a.GetAddressBytes(); return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 100 && b[1] is >= 64 and < 128; } // 沒有對外公開的位址才開

    async Task Accept(TcpListener t, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested) { TcpClient c; try { c = await t.AcceptTcpClientAsync(ct); } catch { return; } if (Volatile.Read(ref open) >= 24) { c.Dispose(); continue; } Interlocked.Increment(ref open); _ = Task.Run(async () => { try { using (c) await Serve(c, ct); } catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { } catch (Exception e) { Log.Write("手機傳檔", e); } finally { Interlocked.Decrement(ref open); } }); }
    }

    async Task Serve(TcpClient c, CancellationToken all)
    {
        c.NoDelay = true; using var s = c.GetStream(); using var idle = CancellationTokenSource.CreateLinkedTokenSource(all); void Alive(int sec) => idle.CancelAfter(TimeSpan.FromSeconds(sec)); Alive(10); var ct = idle.Token;
        var buf = new byte[16384]; int have = 0, end; while ((end = buf.AsSpan(0, have).IndexOf("\r\n\r\n"u8)) < 0) { if (have == buf.Length) { await Say(s, 431, "text/plain", "", ct); return; } int n = await s.ReadAsync(buf.AsMemory(have), ct); if (n == 0) return; have += n; }
        var head = Encoding.Latin1.GetString(buf, 0, end).Split("\r\n"); var req = head[0].Split(' '); if (req.Length != 3) { await Say(s, 400, "text/plain", "", ct); return; } var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var l in head.Skip(1)) if (l.IndexOf(':') is > 0 and var k) h[l[..k].Trim()] = l[(k + 1)..].Trim();
        var full = req[1]; int q = full.IndexOf('?'); string query = q < 0 ? "" : full[(q + 1)..], path = q < 0 ? full : full[..q]; var part = path.Split('/'); // 「/密碼/要做的事/…」
        if (part.Length < 3 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(part[1]), Encoding.UTF8.GetBytes(token))) { await Say(s, 404, "text/plain; charset=utf-8", "找不到。請重新掃一次電腦上的 QR Code。", ct); return; }
        last = DateTime.UtcNow; if (!Seen) { Seen = true; Changed?.Invoke(); } var body = buf.AsMemory(end + 4, have - end - 4);
        switch (req[0], part[2])
        {
            case ("GET", ""): await Say(s, 200, "text/html; charset=utf-8", Page, ct); break;
            case ("GET", "list"): await Say(s, 200, "application/json; charset=utf-8", JsonSerializer.Serialize(Shared.Where(File.Exists).Select(f => new { id = Id(f), name = Path.GetFileName(f), size = new FileInfo(f).Length })), ct); break;
            case ("GET", "get") when part.Length >= 4: await Give(s, Shared.FirstOrDefault(f => Id(f) == part[3] && File.Exists(f)), Alive, ct); break;
            case ("PUT", "up"): await Take(s, query, h, body, Alive, ct); break;
            case ("POST", "text"):
                if (!int.TryParse(h.GetValueOrDefault("Content-Length"), out var n0) || n0 is <= 0 or > 200_000) { await Say(s, 413, "text/plain", "", ct); break; }
                var t = new byte[n0]; int got = Math.Min(body.Length, n0); body[..got].CopyTo(t); await s.ReadExactlyAsync(t.AsMemory(got), ct); Texted?.Invoke(Encoding.UTF8.GetString(t)); await Say(s, 200, "text/plain", "ok", ct); break;
            default: await Say(s, 404, "text/plain", "", ct); break;
        }
    }
    /// 檔案的代號，手機看不到電腦上的路徑。
    string Id(string f) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(f)))[..16];

    static Task Say(Stream s, int code, string type, string text, CancellationToken ct) { var b = Encoding.UTF8.GetBytes(text); var h = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {(code == 200 ? "OK" : "Error")}\r\nContent-Type: {type}\r\nContent-Length: {b.Length}\r\n{Safe}\r\n"); return s.WriteAsync(h.Concat(b).ToArray(), ct).AsTask(); }
    const string Safe = "Connection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'\r\n";

    async Task Give(NetworkStream s, string? f, Action<int> alive, CancellationToken ct)
    {
        if (f == null) { await Say(s, 404, "text/plain; charset=utf-8", "這個檔案已經不在暫存區了", ct); return; }
        FileStream d; try { d = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Say(s, 500, "text/plain; charset=utf-8", "電腦讀不到這個檔案", ct); return; }
        using (d) using (Working("傳到手機：" + Path.GetFileName(f)))
        {
            await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: {d.Length}\r\nContent-Disposition: attachment; filename*=UTF-8''{Uri.EscapeDataString(Path.GetFileName(f))}\r\n{Safe}\r\n"), ct);
            var b = new byte[1 << 16]; long left = d.Length; while (left > 0) { int n = await d.ReadAsync(b.AsMemory(0, (int)Math.Min(b.Length, left)), ct); if (n == 0) break; alive(60); await s.WriteAsync(b.AsMemory(0, n), ct); left -= n; last = DateTime.UtcNow; }
        }
    }

    async Task Take(NetworkStream s, string query, Dictionary<string, string> h, ReadOnlyMemory<byte> first, Action<int> alive, CancellationToken ct)
    {
        if (!long.TryParse(h.GetValueOrDefault("Content-Length"), out var size) || size < 0) { await Say(s, 411, "text/plain", "", ct); return; }
        var name = Clean(query.Split('&').Where(p => p.StartsWith("name=")).Select(p => Uri.UnescapeDataString(p[5..])).FirstOrDefault() ?? ""); Directory.CreateDirectory(Folder);
        long room; try { room = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Folder))!).AvailableFreeSpace; } catch { room = long.MaxValue; } if (size > MaxFile || size > room - 500_000_000) { await Say(s, 413, "text/plain; charset=utf-8", size > MaxFile ? "檔案太大了（最多 8 GB）" : "電腦的硬碟空間不夠", ct); return; }
        if (h.GetValueOrDefault("Expect") == "100-continue") await s.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), ct);
        var temp = Path.Combine(Folder, $".接收中-{Guid.NewGuid():N}"); string? done = null;
        try
        {
            using (Working("從手機收：" + name)) using (var d = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, true))
            {
                long left = size; int n = (int)Math.Min(first.Length, left); await d.WriteAsync(first[..n], ct); left -= n; var b = new byte[1 << 16];
                while (left > 0) { alive(60); n = await s.ReadAsync(b.AsMemory(0, (int)Math.Min(b.Length, left)), ct); if (n == 0) throw new IOException("手機中途斷線"); await d.WriteAsync(b.AsMemory(0, n), ct); left -= n; last = DateTime.UtcNow; }
            }
            // 不是照片、影片這類的檔案，標記成「從外面來的」，讓 Windows 照平常的方式檢查
            if (!Harmless.Contains(Path.GetExtension(name).ToLowerInvariant())) try { File.WriteAllText(temp + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException) { }
            for (int i = 1; done == null; i++) { var p = Path.Combine(Folder, i == 1 ? name : $"{Path.GetFileNameWithoutExtension(name)} {i}{Path.GetExtension(name)}"); try { File.Move(temp, p, false); done = p; } catch (IOException) when (File.Exists(p) || Directory.Exists(p)) { } }
        }
        finally { if (done == null) try { File.Delete(temp); } catch { } }
        await Say(s, 200, "text/plain", "ok", ct); Received?.Invoke(done);
    }
    static readonly string[] Harmless = [".jpg", ".jpeg", ".png", ".gif", ".heic", ".webp", ".mp4", ".mov", ".m4a", ".mp3", ".wav", ".pdf", ".txt"];

    /// 檔名只留名字，拿掉路徑和 Windows 不能用的字。
    public static string Clean(string name)
    {
        name = name.Replace('\\', '/'); name = name[(name.LastIndexOf('/') + 1)..]; name = string.Concat(name.Select(c => c < 32 || "<>:\"|?*".Contains(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' ? '_' : c)).Trim().TrimEnd('.', ' ').TrimStart('.');
        var ext = Path.GetExtension(name); var stem = Path.GetFileNameWithoutExtension(name); if (ext.Length > 20) (stem, ext) = (name, ""); if (stem.Length > 120) stem = stem[..120]; if (stem == "") stem = "檔案";
        if (System.Text.RegularExpressions.Regex.IsMatch(stem.Split('.')[0].Trim(), "^(con|prn|aux|nul|com[0-9]|lpt[0-9])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) stem = "_" + stem; return stem + ext;
    }

    IDisposable Working(string what) { Interlocked.Increment(ref busy); Now = what; Changed?.Invoke(); return new Done(() => { Interlocked.Decrement(ref busy); last = DateTime.UtcNow; if (busy == 0) Now = ""; Changed?.Invoke(); }); }
    sealed class Done(Action a) : IDisposable { public void Dispose() => a(); }

    const string Page = """
<!DOCTYPE html><html lang="zh-Hant"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover"><title>動態島傳檔</title><style>
:root{color-scheme:dark}*{box-sizing:border-box}body{margin:0;background:#0a0a0c;color:#f5f5f7;font:16px/1.5 system-ui,"PingFang TC","Noto Sans TC",sans-serif;padding:20px 16px calc(32px + env(safe-area-inset-bottom));max-width:560px;margin:auto}
h1{font-size:22px;margin:4px 0 2px}h2{font-size:16px;margin:28px 0 8px}p{margin:0;color:#a1a1aa;font-size:14px}.pick{display:block;background:#32d74b;color:#06210b;font-weight:700;font-size:18px;text-align:center;padding:18px;border-radius:18px;margin-top:16px}.pick:focus-within{outline:3px solid #fff}input[type=file]{position:absolute;opacity:0;width:1px;height:1px}
.row{background:#1c1c20;border-radius:14px;padding:12px 14px;margin-top:8px;display:flex;gap:12px;align-items:center}.row div{flex:1;min-width:0}.name{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.bar{height:5px;border-radius:3px;background:#3a3a40;margin-top:7px;overflow:hidden}.bar i{display:block;height:100%;width:0;background:#32d74b}
a.btn,button{background:#2e2e34;color:#f5f5f7;border:0;border-radius:12px;padding:11px 16px;font:600 15px system-ui,sans-serif;text-decoration:none;min-height:44px}textarea{width:100%;background:#1c1c20;color:#f5f5f7;border:1px solid #3a3a40;border-radius:14px;padding:12px;font:16px/1.5 system-ui,sans-serif;min-height:76px}small{color:#a1a1aa}.bad{color:#ff8a80}
</style></head><body><h1>動態島傳檔</h1><p>傳完之前，這個頁面先不要關掉</p>
<label class="pick">選照片或檔案傳到電腦<input type="file" multiple id="f"></label><div id="up" aria-live="polite"></div>
<h2>電腦要給你的檔案</h2><div id="list"><p>讀取中…</p></div><h2>傳文字到電腦</h2><textarea id="t" placeholder="貼上網址或文字，電腦按 Ctrl+V 就能用"></textarea><button id="s" style="margin-top:6px">傳文字</button> <small id="m" aria-live="polite"></small>
<script>
const $=i=>document.getElementById(i),size=b=>b>=1e9?(b/1e9).toFixed(2)+' GB':b>=1e6?(b/1e6).toFixed(1)+' MB':Math.ceil(b/1e3)+' KB';
function row(name,info){const r=document.createElement('div');r.className='row';const d=document.createElement('div'),n=document.createElement('div'),s=document.createElement('small');n.className='name';n.textContent=name;s.textContent=info;d.append(n,s);r.append(d);return{r,d,s}}
let q=Promise.resolve();$('f').onchange=e=>{for(const f of e.target.files){const x=row(f.name,'等待中'),b=document.createElement('div'),i=document.createElement('i');b.className='bar';b.append(i);x.d.append(b);$('up').append(x.r);q=q.then(()=>new Promise(ok=>{const h=new XMLHttpRequest;h.open('PUT','up?name='+encodeURIComponent(f.name));h.upload.onprogress=p=>{i.style.width=100*p.loaded/p.total+'%';x.s.textContent=size(p.loaded)+' / '+size(f.size)};h.onload=()=>{const y=h.status==200;x.s.textContent=y?'傳好了 '+size(f.size):h.responseText||'沒有成功';if(y)i.style.width='100%';else x.s.className='bad';ok()};h.onerror=()=>{x.s.textContent='斷線了，確認電腦上的傳檔還開著';x.s.className='bad';ok()};h.send(f)}))}e.target.value=''};
let old='';async function list(){try{const t=await(await fetch('list')).text();if(t==old)return;old=t;const a=JSON.parse(t);$('list').textContent='';if(!a.length)$('list').innerHTML='<p>目前沒有。在電腦上把檔案拖進動態島的暫存區，這裡就會出現。</p>';for(const f of a){const x=row(f.name,size(f.size)),b=document.createElement('a');b.className='btn';b.textContent='下載';b.href='get/'+f.id+'/'+encodeURIComponent(f.name);b.download=f.name;x.r.append(b);$('list').append(x.r)}}catch{old='';$('list').innerHTML='<p class="bad">連不到電腦，傳檔可能已經關掉了</p>'}}list();setInterval(()=>document.hidden||list(),4000);
$('s').onclick=async()=>{const v=$('t').value;if(!v)return;try{const r=await fetch('text',{method:'POST',body:v});$('m').textContent=r.ok?'傳好了':'文字太長了';if(r.ok)$('t').value=''}catch{$('m').textContent='斷線了'}};
</script></body></html>
""";
}
