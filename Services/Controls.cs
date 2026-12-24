using System.Management;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// 喇叭音量和麥克風靜音。每次都重新問預設裝置，插拔耳機後不會控制錯。
public static partial class Audio
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, [MarshalAs(UnmanagedType.IUnknown)] out object list); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice dev); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice { [PreserveSig] int Activate(in Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr n); [PreserveSig] int UnregisterControlChangeNotify(IntPtr n); [PreserveSig] int GetChannelCount(out uint n);
        [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr ctx); [PreserveSig] int SetMasterVolumeLevelScalar(float v, IntPtr ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db); [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
        [PreserveSig] int SetChannelVolumeLevel(uint c, float db, IntPtr ctx); [PreserveSig] int SetChannelVolumeLevelScalar(uint c, float v, IntPtr ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint c, out float db); [PreserveSig] int GetChannelVolumeLevelScalar(uint c, out float v);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr ctx); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }

    static T With<T>(bool mic, T none, Func<IVolume, T> use)
    {
        object? e = null, v = null; IDevice? d = null;
        try
        {
            e = new Enumerator();
            if (((IEnumerator)e).GetDefaultAudioEndpoint(mic ? 1 : 0, mic ? 2 : 1, out d) != 0 || d == null) return none;
            return d.Activate(typeof(IVolume).GUID, 23, 0, out v) == 0 ? use((IVolume)v) : none;
        }
        catch (Exception x) { Log.Write("音量控制", x); return none; }
        finally { foreach (var o in new[] { v, d, e }) if (o != null) Marshal.ReleaseComObject(o); }
    }

    /// 0~100；沒有喇叭時是 -1
    public static double Volume { get => With(false, -1.0, v => v.GetMasterVolumeLevelScalar(out var x) == 0 ? Math.Round(x * 100) : -1); set => With(false, 0, v => v.SetMasterVolumeLevelScalar((float)Math.Clamp(value / 100, 0, 1), 0)); }
    public static bool Muted { get => With(false, false, v => v.GetMute(out var m) == 0 && m); set => With(false, 0, v => v.SetMute(value, 0)); }
    /// null＝沒有麥克風
    public static bool? MicMuted { get => With(true, (bool?)null, v => v.GetMute(out var m) == 0 ? m : null); set => With(true, 0, v => v.SetMute(value == true, 0)); }
}

/// 筆電螢幕亮度。外接螢幕多半不支援，讀到 -1 時介面會把這一列藏起來。WMI 很慢，都要在背景呼叫。
public static class Brightness
{
    static ManagementObjectCollection All(string cls) => new ManagementObjectSearcher(@"root\wmi", $"SELECT * FROM {cls} WHERE Active=TRUE").Get();
    public static double Get()
    {
        try { foreach (ManagementObject o in All("WmiMonitorBrightness")) using (o) return Convert.ToDouble(o["CurrentBrightness"]); } catch (ManagementException) { } catch (Exception e) { Log.Write("讀亮度", e); }
        return -1;
    }
    public static void Set(double v)
    {
        try { foreach (ManagementObject o in All("WmiMonitorBrightnessMethods")) using (o) o.InvokeMethod("WmiSetBrightness", [1u, (byte)Math.Clamp(v, 0, 100)]); } catch (Exception e) { Log.Write("調亮度", e); }
    }
}

public static class Battery
{
    [StructLayout(LayoutKind.Sequential)] struct Status { public byte Ac, Flag, Percent, Saver; public uint Life, Full; }
    [DllImport("kernel32")] static extern bool GetSystemPowerStatus(out Status s);
    /// Percent -1＝沒有電池
    public static (int Percent, bool Plugged) Read() => !GetSystemPowerStatus(out var s) || (s.Flag & 128) != 0 || s.Percent > 100 ? (-1, true) : (s.Percent, s.Ac == 1);
}

/// 倒數計時。用「結束時刻」算，電腦睡眠後醒來也不會慢掉。
public sealed class Countdown
{
    public string Label { get; private set; } = ""; public TimeSpan Total { get; private set; }
    public bool Active { get; private set; } public bool Paused { get; private set; }
    DateTime end; TimeSpan left;
    public TimeSpan Remaining { get { var r = !Active ? TimeSpan.Zero : Paused ? left : end - DateTime.UtcNow; return r < TimeSpan.Zero ? TimeSpan.Zero : r; } }

    public void Start(string label, TimeSpan t) { Label = label; Total = t; end = DateTime.UtcNow + t; Active = true; Paused = false; }
    public void Toggle() { if (!Active) return; if (Paused) { end = DateTime.UtcNow + left; Paused = false; } else { left = Remaining; Paused = true; } }
    public void Add(TimeSpan t) { if (!Active) return; end += t; left += t; Total += t; }
    public void Stop() => Active = false;
    /// 時間到時回傳 true，只會有一次。
    public bool Finished() { if (!Active || Paused || Remaining > TimeSpan.Zero) return false; Active = false; return true; }
}
