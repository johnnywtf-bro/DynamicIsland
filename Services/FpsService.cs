using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// Windows 只讓系統管理員讀「畫面送出」事件。主程式不提權，另外開一個只會數格數的小幫手，用管道把數字傳回來。
public sealed class FpsService
{
    volatile Dictionary<uint, int> fps = new();
    public bool Running { get; private set; }
    public event Action? Changed;
    public int Get(uint pid) => fps.GetValueOrDefault(pid, -1);
    CancellationTokenSource? cts;

    public async Task<string?> Start()
    {
        if (Running) return null;
        var name = "DynamicIsland.fps." + Guid.NewGuid().ToString("N");
        var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        try { await Task.Run(() => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--fps-helper {name}") { UseShellExecute = true, Verb = "runas" })); }
        catch (Win32Exception) { pipe.Dispose(); return "沒有取得系統管理員權限，FPS 沒開啟"; }
        cts = new(); Running = true; var ct = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct); wait.CancelAfter(15000);
                await pipe.WaitForConnectionAsync(wait.Token);
                using var rd = new StreamReader(pipe);
                while (await rd.ReadLineAsync(ct) is { } line)
                    fps = line.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')).ToDictionary(p => uint.Parse(p[0]), p => int.Parse(p[1]));
            }
            catch (Exception e) { Log.Write("FPS 管道", e); }
            finally { pipe.Dispose(); fps = new(); Running = false; Changed?.Invoke(); }
        });
        Changed?.Invoke(); return null;
    }
    public void Stop() => cts?.Cancel();
}

/// 在提權的小幫手程序裡執行。
public static unsafe class FpsHelper
{
    [DllImport("advapi32", CharSet = CharSet.Unicode)] static extern uint StartTraceW(out ulong h, string name, byte* props);
    [DllImport("advapi32", CharSet = CharSet.Unicode)] static extern uint ControlTraceW(ulong h, string name, byte* props, uint code);
    [DllImport("advapi32")] static extern uint EnableTraceEx2(ulong h, in Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, IntPtr p);
    [DllImport("advapi32")] static extern ulong OpenTraceW(byte* log);
    [DllImport("advapi32")] static extern uint ProcessTrace(ulong* h, uint n, IntPtr a, IntPtr b);

    const string Session = "DynamicIslandFps";
    static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3d9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9"), Kernel = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    static readonly Dictionary<uint, int[]> counts = new();

    static byte[] Props()
    {
        var b = new byte[120 + 512];              // EVENT_TRACE_PROPERTIES 後面接 session 名稱
        void Put(int at, uint v) => BitConverter.TryWriteBytes(b.AsSpan(at), v);
        Put(0, (uint)b.Length); Put(40, 1); Put(44, 0x20000); // QPC 時鐘、TRACED_GUID
        Put(48, 64); Put(64, 0x100); Put(68, 1); Put(116, 120); // 64KB 緩衝、即時模式、每秒送出
        return b;
    }

    [UnmanagedCallersOnly]
    static void OnEvent(byte* rec)
    {
        uint pid = *(uint*)(rec + 12); var provider = *(Guid*)(rec + 24); ushort id = *(ushort*)(rec + 40);
        int slot = provider == Dxgi && (id is 42 or 55) ? 0 : provider == D3d9 && id == 1 ? 1 : provider == Kernel && id == 184 ? 2 : -1;
        if (slot < 0) return;
        lock (counts) { if (!counts.TryGetValue(pid, out var c)) counts[pid] = c = new int[3]; c[slot]++; }
    }

    public static uint Run(string pipeName)
    {
        fixed (byte* p = Props()) ControlTraceW(0, Session, p, 1); // 上次沒關乾淨的先關掉
        ulong session; uint err;
        fixed (byte* p = Props()) err = StartTraceW(out session, Session, p);
        if (err != 0) return err;
        try
        {
            EnableTraceEx2(session, Dxgi, 1, 4, 0, 0, 0, 0);
            EnableTraceEx2(session, D3d9, 1, 4, 0, 0, 0, 0);
            EnableTraceEx2(session, Kernel, 1, 4, 0x8000000, 0, 0, 0); // Present：給 OpenGL / Vulkan 用
            var worker = new Thread(() =>
            {
                var log = stackalloc byte[448]; new Span<byte>(log, 448).Clear(); // EVENT_TRACE_LOGFILEW (x64)
                fixed (char* n = Session)
                {
                    *(char**)(log + 8) = n; *(uint*)(log + 28) = 0x10000100;
                    *(delegate* unmanaged<byte*, void>*)(log + 424) = &OnEvent;
                    ulong h = OpenTraceW(log); if (h != ulong.MaxValue) ProcessTrace(&h, 1, 0, 0);
                }
            }) { IsBackground = true };
            worker.Start();
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out); pipe.Connect(10000);
            using var w = new StreamWriter(pipe) { AutoFlush = true };
            var clock = Stopwatch.StartNew();
            while (worker.IsAlive)
            {
                Thread.Sleep(1000); string line;
                lock (counts)
                {
                    double sec = clock.Elapsed.TotalSeconds; clock.Restart();
                    line = string.Join(";", counts.Select(c => (c.Key, N: c.Value[0] > 0 ? c.Value[0] : c.Value[1] > 0 ? c.Value[1] : c.Value[2])).Where(c => c.N > 0).Select(c => $"{c.Key}={(int)Math.Round(c.N / sec)}"));
                    counts.Clear();
                }
                w.WriteLine(line); // 主程式關掉時這裡會丟例外，小幫手就跟著結束
            }
        }
        catch (IOException) { }
        catch (TimeoutException) { }
        finally { fixed (byte* p = Props()) ControlTraceW(session, Session, p, 1); }
        return 0;
    }
}
