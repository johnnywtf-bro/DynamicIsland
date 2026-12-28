using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace DynamicIsland.Services;

/// Battery -1＝這個裝置沒有回報電量
public sealed record BtDevice(string Mac, string Name, bool Audio, int Battery);

/// 現在連著的藍牙裝置。Windows 的清單會留著舊資料（藍牙關掉後還說「已連線」），所以每一個都要直接跟裝置確認。
public sealed class BluetoothService
{
    public IReadOnlyList<BtDevice> Items { get; internal set; } = [];
    public bool RadioOn { get; private set; }
    public event Action<BtDevice>? Connected, Disconnected;
    public event Action? Changed;
    readonly HashSet<string> candidates = new(); readonly SemaphoreSlim gate = new(1, 1), poke = new(0, 1); readonly List<DeviceWatcher> watchers = new();

    public void Start(CancellationToken ct)
    {
        try
        {
            Watch(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
            Watch(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
        }
        catch (Exception e) { Log.Write("藍牙", e); return; }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500, ct); await Refresh(false); // 程式剛開時本來就連著的，不用跳提醒
                while (true) { bool news = await poke.WaitAsync(Calm.Of(10000, 20000, 30000), ct); if (news) await Task.Delay(2500, ct); await Refresh(true); } // 剛連上時要等一下，耳機才會回報電量
            }
            catch (OperationCanceledException) { }
            foreach (var w in watchers) try { w.Stop(); } catch { }
        });
    }

    void Watch(string selector)
    {
        var w = DeviceInformation.CreateWatcher(selector);
        w.Added += (_, d) => { lock (candidates) candidates.Add(d.Id); Poke(); };
        w.Removed += (_, d) => { lock (candidates) candidates.Remove(d.Id); Poke(); };
        w.Updated += (_, _) => { }; // 沒接這個事件，Windows 就不會送 Removed
        w.Start(); watchers.Add(w);
    }
    void Poke() { try { poke.Release(); } catch (SemaphoreFullException) { } }

    internal async Task Refresh(bool tell)
    {
        await gate.WaitAsync();
        try
        {
            string[] ids; lock (candidates) ids = candidates.ToArray();
            RadioOn = (await Windows.Devices.Radios.Radio.GetRadiosAsync()).Any(r => r.Kind == Windows.Devices.Radios.RadioKind.Bluetooth && r.State == Windows.Devices.Radios.RadioState.On);
            var found = new List<BtDevice>();
            if (RadioOn) foreach (var id in ids) if (await Ask(id) is { } d) found.Add(d);
            if (found.Count > 0)
            {
                var bat = Batteries(); // 有些耳機會同時以傳統藍牙和低功耗藍牙出現，合成一個
                found = found.Select(f => f with { Battery = bat.GetValueOrDefault(f.Mac, -1) }).GroupBy(f => f.Name).Select(g => g.First() with { Audio = g.Any(i => i.Audio), Battery = g.Max(i => i.Battery) }).OrderByDescending(f => f.Audio).ToList();
            }
            var old = Items; Items = found; if (!old.SequenceEqual(found)) Changed?.Invoke(); if (!tell) return;
            foreach (var d in found.Where(d => old.All(o => o.Name != d.Name))) Connected?.Invoke(d);
            foreach (var d in old.Where(d => found.All(f => f.Name != d.Name))) Disconnected?.Invoke(d);
        }
        catch (Exception e) { Log.Write("藍牙清單", e); }
        finally { gate.Release(); }
    }

    static async Task<BtDevice?> Ask(string id)
    {
        try
        {
            if (id.StartsWith("BluetoothLE"))
            {
                using var l = await BluetoothLEDevice.FromIdAsync(id); if (l?.ConnectionStatus != BluetoothConnectionStatus.Connected || l.Name == "") return null;
                return new(MacOf(id), l.Name, l.Appearance is { Category: 37 }, -1); // 37＝穿戴式音訊
            }
            using var b = await BluetoothDevice.FromIdAsync(id); if (b?.ConnectionStatus != BluetoothConnectionStatus.Connected || b.Name == "") return null;
            return new(MacOf(id), b.Name, b.ClassOfDevice.MajorClass == BluetoothMajorClass.AudioVideo, -1);
        }
        catch (System.Runtime.InteropServices.COMException) { return null; }
    }

    /// 裝置代號最後一段是它自己的位址，例如 Bluetooth#Bluetooth本機-aa:bb:cc:dd:ee:ff
    public static string MacOf(string id) => Regex.Match(id, @"([0-9a-fA-F]{2}(?::[0-9a-fA-F]{2}){5})$").Groups[1].Value.Replace(":", "").ToUpperInvariant();

    [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Id; public uint Pid; }
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_Size(out uint len, string filter, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List(string filter, char[] buf, uint len, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNode(out uint node, string id, uint flags);
    [DllImport("cfgmgr32", EntryPoint = "CM_Get_DevNode_PropertyW")] static extern int CM_Get_DevNode_Property(uint node, ref PropKey key, out uint type, byte[] buf, ref uint size, uint flags);

    /// Windows 把電量記在裝置節點上（「設定 › 藍牙」顯示的也是這個值）。
    static Dictionary<string, int> Batteries()
    {
        var o = new Dictionary<string, int>();
        foreach (var bus in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE", "BTHHFENUM" })
        {
            if (CM_Get_Device_ID_List_Size(out var len, bus, 0x101) != 0 || len < 2) continue; // ENUMERATOR | PRESENT
            var buf = new char[len]; if (CM_Get_Device_ID_List(bus, buf, len, 0x101) != 0) continue;
            foreach (var id in new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (CM_Locate_DevNode(out var node, id, 0) != 0) continue;
                var key = new PropKey { Id = new("104ea319-6ee2-4701-bd47-8ddbf425bbe5"), Pid = 2 }; var b = new byte[8]; uint size = 8;
                if (CM_Get_DevNode_Property(node, ref key, out _, b, ref size, 0) != 0 || size == 0 || b[0] > 100) continue;
                if (MacIn(id) is { } mac) o[mac] = b[0];
            }
        }
        return o;
    }
    public static string? MacIn(string id)
    {
        // DEV_AABBCCDDEEFF，或尾端的 &AABBCCDDEEFF_C00000000；全零的是本機服務
        foreach (Match m in Regex.Matches(id.ToUpperInvariant(), @"(?<=DEV_|&|_)([0-9A-F]{12})(?=_|\\|&|$)")) if (m.Value != "000000000000") return m.Value;
        return null;
    }
}
