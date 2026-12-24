using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// Key 是執行檔路徑，系統音效是 "system"。同一個程式的好幾個聲音合成一列。
public sealed record AppSound(string Key, string Name, string Path, double Volume, bool Muted, bool Playing);

/// 每個程式自己的音量，和 Windows「音量混音程式」調的是同一個值。
public static partial class Audio
{
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices { [PreserveSig] int GetCount(out uint n); [PreserveSig] int Item(uint i, out IDevice d); }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IManager { [PreserveSig] int GetAudioSessionControl(IntPtr id, uint f, out IntPtr c); [PreserveSig] int GetSimpleAudioVolume(IntPtr id, uint f, out IntPtr v); [PreserveSig] int GetSessionEnumerator(out ISessions e); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISession
    {
        [PreserveSig] int GetState(out int s); [PreserveSig] int GetDisplayName(out IntPtr s); [PreserveSig] int SetDisplayName(IntPtr s, IntPtr c); [PreserveSig] int GetIconPath(out IntPtr s); [PreserveSig] int SetIconPath(IntPtr s, IntPtr c);
        [PreserveSig] int GetGroupingParam(out Guid g); [PreserveSig] int SetGroupingParam(in Guid g, IntPtr c); [PreserveSig] int Register(IntPtr n); [PreserveSig] int Unregister(IntPtr n);
        [PreserveSig] int GetSessionIdentifier(out IntPtr s); [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr s); [PreserveSig] int GetProcessId(out uint pid); [PreserveSig] int IsSystemSoundsSession();
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimple { [PreserveSig] int SetMasterVolume(float v, IntPtr c); [PreserveSig] int GetMasterVolume(out float v); [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr c); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m); }

    /// 走過每個喇叭、耳機上的每個聲音（遊戲和語音可能各用各的裝置）。
    static void Walk(Action<string, uint, bool, ISimple> each)
    {
        object? e = null, list = null;
        try
        {
            e = new Enumerator(); if (((IEnumerator)e).EnumAudioEndpoints(0, 1, out list) != 0) return;
            ((IDevices)list).GetCount(out var n);
            for (uint i = 0; i < n; i++)
            {
                IDevice? d = null; object? m = null; ISessions? all = null;
                try
                {
                    if (((IDevices)list).Item(i, out d) != 0 || d.Activate(typeof(IManager).GUID, 23, 0, out m) != 0 || ((IManager)m).GetSessionEnumerator(out all) != 0) continue;
                    all.GetCount(out var c);
                    for (int k = 0; k < c; k++)
                    {
                        if (all.GetSession(k, out var o) != 0) continue;
                        try
                        {
                            var s = (ISession)o; if (s.GetState(out var state) != 0 || state == 2) continue; bool sys = s.IsSystemSoundsSession() == 0; uint pid = 0; if (!sys && (s.GetProcessId(out pid) < 0 || pid == 0)) continue;
                            var key = sys ? "system" : Native.ProcessPath(pid); if (key == "") continue; each(key, pid, state == 1, (ISimple)o);
                        }
                        finally { Marshal.ReleaseComObject(o); }
                    }
                }
                finally { foreach (var o in new[] { all, m, d }) if (o != null) Marshal.ReleaseComObject(o); }
            }
        }
        catch (Exception x) { Log.Write("各程式音量", x); }
        finally { foreach (var o in new[] { list, e }) if (o != null) Marshal.ReleaseComObject(o); }
    }

    public static List<AppSound> Apps()
    {
        var got = new Dictionary<string, AppSound>(StringComparer.OrdinalIgnoreCase);
        Walk((key, pid, playing, v) =>
        {
            v.GetMasterVolume(out var x); v.GetMute(out var mute); double vol = Math.Round(x * 100);
            got[key] = got.TryGetValue(key, out var a) ? a with { Volume = Math.Max(a.Volume, vol), Muted = a.Muted && mute, Playing = a.Playing || playing } : new(key, key == "system" ? "系統音效" : NameOf(key, pid), key == "system" ? "" : key, vol, mute, playing);
        });
        return got.Values.OrderBy(a => a.Key == "system").ThenBy(a => a.Name, StringComparer.CurrentCulture).ToList();
    }

    public static void SetApp(string key, double? volume, bool? mute) => Walk((k, _, _, v) =>
    {
        if (!k.Equals(key, StringComparison.OrdinalIgnoreCase)) return;
        if (volume is { } x) v.SetMasterVolume((float)Math.Clamp(x / 100, 0, 1), 0); if (mute is { } m) v.SetMute(m, 0);
    });

    static string NameOf(string path, uint pid)
    {
        string exe = Path.GetFileNameWithoutExtension(path), d = ""; try { d = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() ?? ""; } catch { }
        if (d is "" or "Electron" || exe.StartsWith("java", StringComparison.OrdinalIgnoreCase)) try { using var p = Process.GetProcessById((int)pid); if (p.MainWindowTitle != "") return p.MainWindowTitle; } catch { }
        return d == "" ? exe : d;
    }
}
