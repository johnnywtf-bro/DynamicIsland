using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// 錄電腦正在播的聲音，或麥克風。輸出固定是 48kHz、16 位元、雙聲道；依錄影的時鐘排好，沒聲音的地方補靜音。
sealed unsafe class SoundTap : IDisposable
{
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IClient
    {
        [PreserveSig] int Initialize(int share, uint flags, long buffer, long period, IntPtr fmt, IntPtr session); [PreserveSig] int GetBufferSize(out uint n); [PreserveSig] int GetStreamLatency(out long t); [PreserveSig] int GetCurrentPadding(out uint n);
        [PreserveSig] int IsFormatSupported(int share, IntPtr f, IntPtr near); [PreserveSig] int GetMixFormat(out IntPtr f); [PreserveSig] int GetDevicePeriod(out long a, out long b); [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr h); [PreserveSig] int GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }
    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICapture { [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong pos, out ulong qpc); [PreserveSig] int ReleaseBuffer(uint frames); [PreserveSig] int GetNextPacketSize(out uint frames); }

    public const int Rate = 48000; readonly bool mic; readonly Stopwatch clock; readonly Thread thread; volatile bool stop; readonly object gate = new();
    readonly short[] ring = new short[Rate * 2 * 4]; long wrote; // 最近四秒；wrote 是寫到第幾格（一格＝左右各一個樣本）
    public volatile string Error = ""; public volatile bool Heard;

    public SoundTap(bool microphone, Stopwatch time) { (mic, clock) = (microphone, time); thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; thread.Start(); }

    void Loop() { while (!stop) { try { Run(); } catch (Exception e) { Error = e.Message; Log.Write(mic ? "錄麥克風" : "錄電腦聲音", e); } for (int i = 0; i < 10 && !stop; i++) Thread.Sleep(100); } } // 錄到一半拔耳機，一秒後接上新的裝置

    void Run()
    {
        var o = Audio.OpenClient(mic) ?? throw new InvalidOperationException(mic ? "找不到麥克風" : "找不到喇叭"); object? s = null; var fmt = Marshal.AllocHGlobal(18);
        try
        {
            var c = (IClient)o; var b = (byte*)fmt; *(ushort*)b = 1; *(ushort*)(b + 2) = 2; *(uint*)(b + 4) = Rate; *(uint*)(b + 8) = Rate * 4; *(ushort*)(b + 12) = 4; *(ushort*)(b + 14) = 16; *(ushort*)(b + 16) = 0;
            int hr = c.Initialize(0, 0x88000000u | (mic ? 0 : 0x20000u), 5_000_000, 0, fmt, 0); if (hr == unchecked((int)0x80070005)) throw new InvalidOperationException("Windows 不准使用麥克風，要到「設定 › 隱私權 › 麥克風」打開"); Marshal.ThrowExceptionForHR(hr);
            Marshal.ThrowExceptionForHR(c.GetService(typeof(ICapture).GUID, out s)); var cap = (ICapture)s; Marshal.ThrowExceptionForHR(c.Start()); Error = "";
            while (!stop)
            {
                Thread.Sleep(8);
                while (true)
                {
                    Marshal.ThrowExceptionForHR(cap.GetNextPacketSize(out var n)); if (n == 0) break; Marshal.ThrowExceptionForHR(cap.GetBuffer(out var data, out n, out var flags, out _, out _));
                    Put((short*)data, (int)n, (flags & 2) != 0); cap.ReleaseBuffer(n);
                }
            }
            c.Stop();
        }
        finally { Marshal.FreeHGlobal(fmt); if (s != null) Marshal.ReleaseComObject(s); Marshal.ReleaseComObject(o); }
    }

    void Put(short* d, int n, bool silent)
    {
        lock (gate)
        {
            long at = clock.ElapsedTicks * Rate / Stopwatch.Frequency - n; if (at < 0) return; // 開始錄之前的不要
            if (at - wrote > Rate / 16) while (wrote < at) { long k = wrote++ % (ring.Length / 2) * 2; ring[k] = ring[k + 1] = 0; } // 中間沒聲音，補到現在；差一點點就接著寫，避免爆音
            for (int i = 0; i < n; i++, wrote++) { long k = wrote % (ring.Length / 2) * 2; ring[k] = silent ? (short)0 : d[i * 2]; ring[k + 1] = silent ? (short)0 : d[i * 2 + 1]; if (!silent && d[i * 2] != 0) Heard = true; }
        }
    }

    /// 把第 from 格開始的 n 格加進 mix；還沒錄到的當成靜音。
    public void Mix(long from, int[] mix)
    {
        lock (gate) for (int i = 0; i < mix.Length / 2; i++) { long p = from + i; if (p >= wrote || p < wrote - ring.Length / 2) continue; long k = p % (ring.Length / 2) * 2; mix[i * 2] += ring[k]; mix[i * 2 + 1] += ring[k + 1]; }
    }
    public void Dispose() { stop = true; thread.Join(1500); }
}

public static partial class Audio
{
    internal static object? OpenClient(bool mic)
    {
        object e = new Enumerator(); IDevice? d = null;
        try { return ((IEnumerator)e).GetDefaultAudioEndpoint(mic ? 1 : 0, mic ? 2 : 1, out d) == 0 && d.Activate(typeof(SoundTap.IClient).GUID, 23, 0, out var c) == 0 ? c : null; }
        finally { if (d != null) Marshal.ReleaseComObject(d); Marshal.ReleaseComObject(e); }
    }
}
