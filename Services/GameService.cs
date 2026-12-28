using System.Diagnostics;

namespace DynamicIsland.Services;

public sealed record Game(string Name, DateTime Since, uint Pid, int SteamId);

public sealed class GameService
{
    public Game? Current { get; internal set; }
    public bool Fullscreen { get; private set; }           // 主螢幕被某個視窗蓋滿
    public bool FullscreenIsGame { get; private set; }
    public uint ForegroundPid { get; private set; }
    public IntPtr MinecraftWindow { get; private set; }    // Minecraft 在最前面時才有值
    public event Action<Game>? Started;
    public event Action<Game>? Ended;
    public event Action? FullscreenChanged;

    readonly Settings cfg;
    static readonly string[] NotGames = ["explorer", "msedge", "chrome", "firefox", "brave", "opera", "vlc", "potplayermini64", "mpc-hc64", "powerpnt", "applicationframehost", "哔哩哔哩", "parsecd", "obs64", "code", "devenv", "discord"];
    public GameService(Settings s) => cfg = s;

    public void Start(CancellationToken ct) => _ = Task.Run(async () =>
    {
        while (!ct.IsCancellationRequested)
        {
            try { Look(); } catch (Exception e) { Log.Write("遊戲偵測", e); }
            try { if (Current != null && !Calm.Locked) await Task.Delay(1500, ct); else await Calm.Rest(1500, 3000, 6000, ct); } catch { return; }
        }
    });

    void Look()
    {
        var fg = Native.GetForegroundWindow(); Native.GetWindowThreadProcessId(fg, out var pid);
        string path = pid == 0 ? "" : Native.ProcessPath(pid), exe = Path.GetFileNameWithoutExtension(path), title = fg == 0 ? "" : Native.Title(fg);
        ForegroundPid = pid;
        bool mc = exe.StartsWith("java", StringComparison.OrdinalIgnoreCase) && title.StartsWith("Minecraft", StringComparison.OrdinalIgnoreCase);
        MinecraftWindow = mc ? fg : 0;

        bool full = pid != Environment.ProcessId && IsFullscreen(fg);
        int steam = Steam.RunningAppId;
        bool listed = cfg.ExtraGameProcesses.Contains(exe, StringComparer.OrdinalIgnoreCase);
        Native.SHQueryUserNotificationState(out var state);

        Game? next = Current;
        if (steam != 0) { if (Current?.SteamId != steam) next = FromSteam(steam, pid, path); else if (Current.Pid == 0 && SteamOwns(steam, path)) next = Current with { Pid = pid }; }
        else if (mc || listed || (full && state == 3 && !NotGames.Contains(exe.ToLowerInvariant())))
        { if (Current?.Pid != pid) next = new Game(mc ? "Minecraft" : Name(path, exe), Started0(pid), pid, 0); }
        else if (Current is { SteamId: not 0 } || Current != null && !Alive(Current.Pid)) next = null;

        bool isGame = full && (mc || listed || state == 3 && !NotGames.Contains(exe.ToLowerInvariant()) || steam != 0 && SteamOwns(steam, path));
        var before = Current; Current = next;
        if (before != null && (next == null || (next.Name, next.SteamId) != (before.Name, before.SteamId))) Ended?.Invoke(before);
        if (next != null && (before == null || (next.Name, next.SteamId) != (before.Name, before.SteamId))) Started?.Invoke(next);
        if (full != Fullscreen || isGame != FullscreenIsGame) { Fullscreen = full; FullscreenIsGame = isGame; FullscreenChanged?.Invoke(); }
    }

    static SteamGame? cached;
    static bool SteamOwns(int id, string path)
    {
        if (cached?.Id != id) cached = Steam.Find(id);
        return cached != null && path.StartsWith(cached.Dir + "\\", StringComparison.OrdinalIgnoreCase);
    }
    static Game FromSteam(int id, uint pid, string path)
    {
        bool own = SteamOwns(id, path);
        return new Game(cached?.Name ?? $"Steam 遊戲 {id}", own ? Started0(pid) : DateTime.Now, own ? pid : 0, id);
    }
    static string Name(string path, string exe) { try { var d = FileVersionInfo.GetVersionInfo(path).FileDescription; return string.IsNullOrWhiteSpace(d) ? exe : d; } catch { return exe; } }
    static DateTime Started0(uint pid) { try { using var p = Process.GetProcessById((int)pid); return p.StartTime; } catch { return DateTime.Now; } }
    static bool Alive(uint pid) => pid != 0 && Native.ProcessPath(pid) != "";

    static bool IsFullscreen(IntPtr h)
    {
        if (h == 0 || Native.ClassName(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "XamlExplorerHostIslandWindow") return false;
        if ((Native.GetWindowLong(h, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION) return false; // 只是最大化
        var mi = new Native.MONITORINFO { cbSize = 40 };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(h, 2), ref mi) || (mi.dwFlags & 1) == 0 || !Native.GetWindowRect(h, out var r)) return false;
        var m = mi.rcMonitor; return r.L <= m.L && r.T <= m.T && r.R >= m.R && r.B >= m.B;
    }
}
