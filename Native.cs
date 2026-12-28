using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland;

internal static unsafe class Native
{
    public const int GWL_EXSTYLE = -20, GWL_STYLE = -16;
    public const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_CAPTION = 0x00C00000;
    public const int WM_MOUSEACTIVATE = 0x21, WM_CLIPBOARDUPDATE = 0x031D, WM_HOTKEY = 0x0312, WM_DISPLAYCHANGE = 0x7E, WM_SETTINGCHANGE = 0x1A;

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; public int W => R - L; public int H => B - T; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] public static extern bool LockWorkStation();
    [DllImport("user32")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32")] public static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("shell32")] public static extern int SHQueryUserNotificationState(out int state);

    [DllImport("kernel32")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [StructLayout(LayoutKind.Sequential)] public struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, a, b, c, d, e; }
    [DllImport("kernel32")] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint f, StringBuilder s, ref uint n);
    [DllImport("kernel32")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    [DllImport("iphlpapi")] public static extern int GetBestInterface(uint dest, out uint index);

    // 截畫面（Minecraft 血量用）
    [DllImport("user32")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32")] public static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] public static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint op);
    [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int x, y; public uint u, i; }
    [DllImport("gdi32")] public static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, int[] bits, ref BITMAPINFOHEADER bi, uint usage);

    public static string ClassName(IntPtr h) { var s = new StringBuilder(128); GetClassName(h, s, 128); return s.ToString(); }
    public static string Title(IntPtr h) { var s = new StringBuilder(256); GetWindowText(h, s, 256); return s.ToString(); }

    public static string ProcessPath(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid); // QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return "";
        try { var s = new StringBuilder(1024); uint n = 1024; return QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : ""; }
        finally { CloseHandle(h); }
    }

    /// 擷取螢幕上一塊區域，回傳 0x00RRGGBB 陣列（由上到下）。
    public static int[]? Capture(int x, int y, int w, int h, bool cursor = false)
    {
        if (w <= 0 || h <= 0) return null;
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h);
        try
        {
            var old = SelectObject(mem, bmp);
            bool ok = BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020);
            if (ok && cursor) DrawCursor(mem, x, y);
            SelectObject(mem, old);
            if (!ok) return null;
            var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            var px = new int[w * h];
            return GetDIBits(mem, bmp, 0, (uint)h, px, ref bi, 0) == h ? px : null;
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int Size, Flags; public IntPtr Cursor; public POINT At; }
    [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public int IsIcon, X, Y; public IntPtr Mask, Color; }
    [DllImport("user32")] static extern bool GetCursorInfo(ref CURSORINFO c);
    [DllImport("user32")] static extern bool GetIconInfo(IntPtr i, out ICONINFO o);
    [DllImport("user32")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr i, int w, int h, uint step, IntPtr brush, uint flags);
    static void DrawCursor(IntPtr dc, int x, int y)
    {
        var c = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() }; if (!GetCursorInfo(ref c) || c.Flags != 1 || !GetIconInfo(c.Cursor, out var i)) return;
        DrawIconEx(dc, c.At.X - i.X - x, c.At.Y - i.Y - y, c.Cursor, 0, 0, 0, 0, 3); if (i.Mask != 0) DeleteObject(i.Mask); if (i.Color != 0) DeleteObject(i.Color);
    }
    [StructLayout(LayoutKind.Sequential)] struct THROTTLE { public uint Version, Control, State; }
    [DllImport("kernel32")] static extern bool SetProcessInformation(IntPtr p, int cls, in THROTTLE t, int size);
    /// true＝請 Windows 不要為了省電把我們放慢；false＝交還給 Windows 決定。
    /// 鎖定和解鎖電腦時通知這個視窗。
    [DllImport("wtsapi32")] public static extern bool WTSRegisterSessionNotification(IntPtr h, uint flags);
    [DllImport("wtsapi32")] public static extern bool WTSUnRegisterSessionNotification(IntPtr h);
    public const int WM_WTSSESSION_CHANGE = 0x2B1;
    public static bool FullSpeed(bool on) { try { return SetProcessInformation(-1, 4, new THROTTLE { Version = 1, Control = on ? 1u : 0, State = 0 }, 12); } catch (EntryPointNotFoundException) { return false; } }
    [DllImport("user32")] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint mode); // 0x11＝不要被錄到
    [DllImport("user32")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);

    public static void PressWinH()
    {
        keybd_event(0x5B, 0, 0, 0); keybd_event(0x48, 0, 0, 0);
        keybd_event(0x48, 0, 2, 0); keybd_event(0x5B, 0, 2, 0);
    }
}
