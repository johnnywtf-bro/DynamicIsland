using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// CPU、記憶體、顯示卡、網路。全部在背景執行緒量，介面只讀欄位。
public sealed class SystemMonitor
{
    public double Cpu, Ram, RamUsedGb, RamTotalGb;
    public double Gpu = -1;              // -1＝讀不到
    public double GpuTemp = -1;          // -1＝沒有 NVIDIA 或正在睡
    public bool GpuAsleep;
    public double DownBps, UpBps;
    public int PingMs = -1;
    public readonly int[] PingHistory = Enumerable.Repeat(int.MinValue, 24).ToArray(); // MinValue＝還沒測，-1＝掉包
    public volatile bool Active;         // 展開或在玩遊戲時量得比較勤

    public double LossPercent
    {
        get { var h = PingHistory.Where(p => p != int.MinValue).ToArray(); return h.Length == 0 ? 0 : 100.0 * h.Count(p => p < 0) / h.Length; }
    }
    public bool HasPing => PingHistory[^1] != int.MinValue;

    readonly Settings cfg; readonly NetLog? log;
    public int RouterMs = -1; public volatile bool WatchRouter; // 打開網路頁時才量路由器
    readonly PdhGpu pdh = new();
    long idle0, kernel0, user0, rx0, tx0;
    DateTime netAt;
    NetworkInterface? nic; string nicId = ""; int nicAge;

    public SystemMonitor(Settings s, NetLog? l = null) { cfg = s; log = l; }

    public void Start(CancellationToken ct)
    {
        _ = Task.Run(() => Loop(ct));
        _ = Task.Run(() => PingLoop(ct));
    }

    async Task Loop(CancellationToken ct)
    {
        for (int n = 0; !ct.IsCancellationRequested; n++)
        {
            try { Cpus(); Memory(); Network(); } catch (Exception e) { Log.Write("系統資訊", e); }
            if (n % (Active || Calm.Locked ? 2 : 5) == 0) try { Graphics(); } catch (Exception e) { Log.Write("顯示卡資訊", e); }
            try { if (Active && !Calm.Locked) await Task.Delay(1000, ct); else await Calm.Rest(1000, 2000, 10000, ct); } catch { return; }
        }
    }

    void Cpus()
    {
        Native.GetSystemTimes(out var i, out var k, out var u);
        long di = i - idle0, total = k - kernel0 + u - user0; // kernel 時間已經包含 idle
        if (kernel0 != 0 && total > 0) Cpu = Math.Clamp(100.0 * (total - di) / total, 0, 100);
        (idle0, kernel0, user0) = (i, k, u);
    }

    void Memory()
    {
        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (!Native.GlobalMemoryStatusEx(ref m)) return;
        Ram = m.dwMemoryLoad; RamTotalGb = m.ullTotalPhys / 1073741824.0; RamUsedGb = RamTotalGb - m.ullAvailPhys / 1073741824.0;
    }

    void Network()
    {
        if (nic == null || ++nicAge > 15)
        {
            nicAge = 0;
            Native.GetBestInterface(0x08080808, out var index);
            nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(a =>
            {
                try { return a.GetIPProperties().GetIPv4Properties()?.Index == index; } catch { return false; }
            });
            if (nic?.Id != nicId) { nicId = nic?.Id ?? ""; rx0 = tx0 = 0; }
        }
        if (nic == null) { DownBps = UpBps = 0; return; }
        var s = nic.GetIPStatistics(); var now = DateTime.UtcNow;
        var dt = (now - netAt).TotalSeconds;
        if (rx0 > 0 && dt > 0.2) { DownBps = Math.Max(0, (s.BytesReceived - rx0) / dt); UpBps = Math.Max(0, (s.BytesSent - tx0) / dt); }
        (rx0, tx0, netAt) = (s.BytesReceived, s.BytesSent, now);
    }

    void Graphics()
    {
        Gpu = pdh.Read();
        // 筆電的獨立顯卡閒置時會斷電；先看電源狀態，睡著就不要去問溫度把它吵醒
        GpuAsleep = Nvidia.IsAsleep();
        GpuTemp = GpuAsleep ? -1 : Nvidia.Temperature(); if (!GpuAsleep && GpuTemp < 0) GpuTemp = AnyGpu.Temperature();
    }

    async Task PingLoop(CancellationToken ct)
    {
        using var ping = new Ping();
        while (!ct.IsCancellationRequested)
        {
            int ms = -1;
            try { var r = await ping.SendPingAsync(cfg.PingHost, 1500); if (r.Status == IPStatus.Success) ms = (int)r.RoundtripTime; }
            catch { }
            PingMs = ms;
            Array.Copy(PingHistory, 1, PingHistory, 0, PingHistory.Length - 1);
            PingHistory[^1] = ms;
            var health = Health.Ok;
            try { health = await probe.Check(cfg.PingHost, ms >= 0); if (WatchRouter) RouterMs = await probe.Router(); } catch (Exception e) { Log.Write("網路檢查", e); }
            log?.Step(DateTime.Now, health);
            try { if (Active && !Calm.Locked || health != Health.Ok || log?.Doubt == true) await Task.Delay(2000, ct); else await Calm.Rest(8000, 15000, 20000, ct); } catch { return; }
        }
    }
    readonly NetProbe probe = new();
}

/// 用 Windows 效能計數器讀顯示卡使用率，各廠牌通用，也不會喚醒睡著的顯卡。
sealed unsafe class PdhGpu(string path = @"\GPU Engine(*)\Utilization Percentage")
{
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? src, IntPtr user, out IntPtr q);
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
    [DllImport("pdh")] static extern uint PdhCollectQueryData(IntPtr q);
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr c, uint fmt, ref uint size, ref uint count, byte* items);
    [StructLayout(LayoutKind.Sequential)] struct Item { public char* Name; public uint Status; public uint Pad; public double Value; }

    IntPtr q, c; bool tried;

    /// 每個處理程序各引擎的值。第一次呼叫只是起頭，會是空的。
    public Dictionary<uint, Dictionary<string, double>> ByProcess()
    {
        var o = new Dictionary<uint, Dictionary<string, double>>();
        foreach (var (name, v) in Items())
        {
            if (!name.StartsWith("pid_")) continue; int end = name.IndexOf('_', 4); if (end < 0 || !uint.TryParse(name.AsSpan(4, end - 4), out var pid)) continue;
            if (!o.TryGetValue(pid, out var d)) o[pid] = d = new(); var k = name[(end + 1)..]; d[k] = d.GetValueOrDefault(k) + v;
        }
        return o;
    }

    List<(string Name, double Value)> Items()
    {
        var o = new List<(string, double)>();
        if (!tried) { tried = true; if (PdhOpenQuery(null, 0, out q) != 0 || PdhAddEnglishCounter(q, path, 0, out c) != 0) { c = 0; return o; } PdhCollectQueryData(q); if (path.Contains("Engine")) return o; }
        if (c == 0 || PdhCollectQueryData(q) != 0) return o;
        uint size = 0, n = 0; PdhGetFormattedCounterArray(c, 0x200, ref size, ref n, null); if (size == 0) return o;
        var buf = new byte[size + 4096]; size = (uint)buf.Length;
        fixed (byte* p = buf) if (PdhGetFormattedCounterArray(c, 0x200, ref size, ref n, p) == 0) for (uint i = 0; i < n; i++) { var it = ((Item*)p)[i]; if (it.Status <= 1 && it.Value > 0) o.Add((new string(it.Name), it.Value)); }
        return o;
    }

    public double Read()
    {
        if (!tried)
        {
            tried = true;
            if (PdhOpenQuery(null, 0, out q) != 0 || PdhAddEnglishCounter(q, path, 0, out c) != 0) { c = 0; return -1; }
            PdhCollectQueryData(q); return 0;
        }
        if (c == 0 || PdhCollectQueryData(q) != 0) return -1;
        uint size = 0, n = 0;
        PdhGetFormattedCounterArray(c, 0x200, ref size, ref n, null);
        if (size == 0) return 0;
        var buf = new byte[size];
        fixed (byte* p = buf)
        {
            if (PdhGetFormattedCounterArray(c, 0x200, ref size, ref n, p) != 0) return -1;
            // 名稱像 pid_12_luid_0x0_0xABCD_phys_0_eng_3_engtype_3D；同一個引擎把各程式加起來，再取最忙的引擎
            var sum = new Dictionary<string, double>();
            var it = (Item*)p;
            for (uint i = 0; i < n; i++)
            {
                if (it[i].Status > 1 || it[i].Value <= 0) continue;
                var name = new string(it[i].Name); int at = name.IndexOf("luid", StringComparison.Ordinal);
                var key = at < 0 ? name : name[at..];
                sum[key] = sum.GetValueOrDefault(key) + it[i].Value;
            }
            return sum.Count == 0 ? 0 : Math.Min(100, sum.Values.Max());
        }
    }
}

/// AMD、Intel 等其他廠牌：問 Windows 的顯示驅動介面，工作管理員的 GPU 溫度也是從這裡來的。
public static unsafe class AnyGpu
{
    [StructLayout(LayoutKind.Sequential)] struct Info { public uint Adapter; public uint LuidLow; public int LuidHigh; public uint Sources; public int Precise; }
    [StructLayout(LayoutKind.Sequential)] struct Enum2 { public uint Count; public Info* List; }
    [StructLayout(LayoutKind.Sequential)] struct Query { public uint Adapter; public int Type; public void* Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)] struct Perf { public uint Index; public ulong MemFreq, MemMax, MemMaxOc, MemBand, Pcie; public uint Fan, Power, Temp; public byte State; }
    [DllImport("gdi32")] static extern int D3DKMTEnumAdapters2(ref Enum2 e);
    [DllImport("gdi32")] static extern int D3DKMTQueryAdapterInfo(ref Query q);
    [DllImport("gdi32")] static extern int D3DKMTCloseAdapter(ref uint h);

    /// 所有顯示卡裡最高的溫度；驅動沒有回報就是 -1。
    public static double Temperature()
    {
        try
        {
            var e = new Enum2(); if (D3DKMTEnumAdapters2(ref e) != 0 || e.Count is 0 or > 64) return -1;
            var list = stackalloc Info[(int)e.Count]; e.List = list; if (D3DKMTEnumAdapters2(ref e) != 0) return -1; double best = -1;
            for (int i = 0; i < e.Count; i++)
            {
                var p = new Perf(); var q = new Query { Adapter = list[i].Adapter, Type = 62, Data = &p, Size = (uint)sizeof(Perf) };
                if (D3DKMTQueryAdapterInfo(ref q) == 0 && p.Temp is > 0 and < 1500) best = Math.Max(best, p.Temp / 10.0); // 單位是 0.1 度
                D3DKMTCloseAdapter(ref list[i].Adapter);
            }
            return best;
        }
        catch (EntryPointNotFoundException) { return -1; }
    }
}

static unsafe class Nvidia
{
    [DllImport("nvml")] static extern int nvmlInit_v2();
    [DllImport("nvml")] static extern int nvmlShutdown();
    [DllImport("nvml")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr d);
    [DllImport("nvml")] static extern int nvmlDeviceGetTemperature(IntPtr d, int sensor, out uint t);

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_Size(out uint len, string filter, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List(string filter, char[] buf, uint len, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNode(out uint node, string id, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Id; public uint Pid; }
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_PropertyW")]
    static extern int CM_Get_DevNode_Property(uint node, ref PropKey key, out uint type, byte[] buf, ref uint size, uint flags);

    static bool missing = Settings.Bare; static uint node; static bool looked;

    public static bool IsAsleep()
    {
        if (!looked)
        {
            looked = true;
            const string display = "{4d36e968-e325-11ce-bfc1-08002be10318}";
            if (CM_Get_Device_ID_List_Size(out var len, display, 0x300) == 0 && len > 0) // CLASS | PRESENT
            {
                var buf = new char[len];
                if (CM_Get_Device_ID_List(display, buf, len, 0x300) == 0)
                {
                    var id = new string(buf).Split('\0').FirstOrDefault(s => s.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase));
                    if (id == null) missing = true; else CM_Locate_DevNode(out node, id, 0);
                }
            }
        }
        if (missing || node == 0) return false;
        var key = new PropKey { Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 32 }; // DEVPKEY_Device_PowerData
        var data = new byte[128]; uint size = 128;
        if (CM_Get_DevNode_Property(node, ref key, out _, data, ref size, 0) != 0) return false;
        return BitConverter.ToInt32(data, 4) == 4; // D3
    }

    public static double Temperature()
    {
        if (missing) return -1;
        try
        {
            // 用完就關，一直握著 NVML 顯卡會睡不著
            if (nvmlInit_v2() != 0) return -1;
            try { return nvmlDeviceGetHandleByIndex_v2(0, out var d) == 0 && nvmlDeviceGetTemperature(d, 0, out var t) == 0 ? t : -1; }
            finally { nvmlShutdown(); }
        }
        catch (DllNotFoundException) { missing = true; return -1; }
    }
}
