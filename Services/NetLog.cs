using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DynamicIsland.Services;

/// Line＝路由器有回應但出不去；Router＝路由器沒回應；Adapter＝沒接上任何網路；Unknown＝路由器從來不回應，分不出來；Server＝網路正常，只有指定的主機沒回應
public enum Health { Ok, Line, Router, Adapter, Unknown, Server }
public sealed class Outage { public DateTime Start { get; set; } public DateTime End { get; set; } public Health Cause { get; set; } public string Host { get; set; } = ""; [JsonIgnore] public TimeSpan Length => End - Start; }

/// 斷線紀錄，存在 netlog.json，保留 60 天。掉一兩個封包不算，連續兩次、超過 3 秒都不通才算斷線。
public sealed class NetLog
{
    public readonly List<Outage> Items = new();              // 新的在前面
    public Outage? Now { get; private set; }
    public bool Doubt => first != null;                      // 剛有一次不通，要快點再確認
    public event Action<Outage, bool>? Changed;              // true＝剛斷線，false＝恢復
    public string Host = "";
    DateTime? first; DateTime last, quiet; readonly bool keep; readonly object gate = new();
    static string File0 => Path.Combine(Settings.Dir, "netlog.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public NetLog(bool store = true)
    {
        keep = store && !Settings.ReadOnly; if (!keep) return;
        try { if (File.Exists(File0)) Items = JsonSerializer.Deserialize<List<Outage>>(File.ReadAllText(File0), Json) ?? new(); }
        catch (Exception e) { Log.Write("netlog.json 讀不懂，重新開始記", e); try { File.Copy(File0, File0 + ".bad", true); } catch { } }
    }

    public void Step(DateTime now, Health h)
    {
        Outage? began = null, ended = null;
        lock (gate)
        {
            // 隔很久才又檢查＝電腦剛睡醒：睡著那段不算，剛醒來連網路的那幾秒也不算
            if (last != default && now - last > TimeSpan.FromSeconds(60)) { if (Now != null) { Now.End = last; ended = Now; Now = null; } first = null; quiet = now.AddSeconds(25); }
            last = now;
            if (h == Health.Ok || now < quiet) { first = null; if (Now != null) { Now.End = now; ended = Now; Now = null; } }
            else if (Now != null) { Now.End = now; if ((Now.Cause == Health.Server) != (h == Health.Server)) { ended = Now; Now = null; first = now; } }
            else if (first == null) first = now;
            else if (now - first >= TimeSpan.FromSeconds(3)) { Now = began = new() { Start = first.Value, End = now, Cause = h, Host = h == Health.Server ? Host : "" }; first = null; Items.Insert(0, began); }
            if (ended != null || began != null) { Items.RemoveAll(o => now - o.Start > TimeSpan.FromDays(60)); Save(); }
        }
        if (ended != null) Changed?.Invoke(ended, false); if (began != null) Changed?.Invoke(began, true);
    }

    public void Save() { if (!keep) return; try { lock (gate) { File.WriteAllText(File0 + ".tmp", JsonSerializer.Serialize(Items, Json)); File.Move(File0 + ".tmp", File0, true); } } catch (Exception e) { Log.Write("斷線紀錄存不進去", e); } }
    /// 換成備份裡的，正在斷線的那一筆留著。
    public void Take(List<Outage> all) { lock (gate) { Items.Clear(); if (Now != null) Items.Add(Now); Items.AddRange(all); } Save(); }
    public void Clear() { lock (gate) { Items.Clear(); if (Now != null) Items.Add(Now); } Save(); }
    public List<Outage> All() { lock (gate) return [.. Items]; }
    /// 真的斷線的次數，不含「只有指定主機沒回應」。
    public double[] Days() { var a = All(); return Enumerable.Range(0, 7).Select(i => (double)a.Count(o => o.Cause != Health.Server && o.Start.Date == DateTime.Today.AddDays(i - 6))).ToArray(); }

    public static string Why(Outage o) => o.Cause switch
    {
        Health.Adapter => "電腦沒接上 Wi-Fi 或網路線", Health.Router => "連不到路由器，可能是 Wi-Fi 或路由器的問題", Health.Line => "路由器正常，是外面的網路斷了", Health.Server => $"網路正常，只有 {o.Host} 沒回應", _ => "連不上網路"
    };
}

/// 平常只看 Ping；Ping 不通時才進一步查是哪一段斷了。
sealed class NetProbe
{
    bool hostWorked, routerWorked; string host0 = "", router0 = "";

    public async Task<Health> Check(string host, bool ok)
    {
        if (host != host0) { host0 = host; hostWorked = false; }
        if (ok) { hostWorked = true; if (Gateway() is { } g && g.ToString() != router0) { router0 = g.ToString(); routerWorked = await Ping(g.ToString()) >= 0; } return Health.Ok; }
        if (!Connected()) return Health.Adapter;
        // 有些學校、公司會擋 Ping，要用一般連線再確認一次，不然會一直誤報斷線
        var tries = new[] { Tcp("1.1.1.1", 443), Tcp("www.msftconnecttest.com", 80), PingOk("1.1.1.1") }.ToList();
        while (tries.Count > 0) { var t = await Task.WhenAny(tries); tries.Remove(t); if (await t) return hostWorked && host is not ("1.1.1.1" or "8.8.8.8") ? Health.Server : Health.Ok; }
        if (Gateway() is not { } gw) return Health.Unknown;
        return await Ping(gw.ToString()) >= 0 ? Health.Line : routerWorked && router0 == gw.ToString() ? Health.Router : Health.Unknown;
    }
    public async Task<int> Router() => Gateway() is { } g ? await Ping(g.ToString()) : -1;

    static async Task<int> Ping(string host) { try { using var p = new Ping(); var r = await p.SendPingAsync(host, 1500); return r.Status == IPStatus.Success ? (int)r.RoundtripTime : -1; } catch { return -1; } }
    static async Task<bool> PingOk(string host) => await Ping(host) >= 0;
    static async Task<bool> Tcp(string host, int port) { try { using var c = new TcpClient(); using var t = new CancellationTokenSource(2500); await c.ConnectAsync(host, port, t.Token); return true; } catch { return false; } }
    static IEnumerable<NetworkInterface> Up() => NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel));
    static bool Connected() => Up().Any(n => { try { return n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any)); } catch { return false; } });
    static System.Net.IPAddress? Gateway()
    {
        if (Native.GetBestInterface(0x01010101, out var index) != 0) return null;
        foreach (var n in Up()) try { var p = n.GetIPProperties(); if (p.GetIPv4Properties()?.Index == index) return p.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(System.Net.IPAddress.Any)); } catch { }
        return null;
    }
}
