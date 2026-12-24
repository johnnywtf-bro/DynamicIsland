using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

public enum ProcSort { Memory, Cpu, Gpu }
/// Count＝同一個程式開了幾個處理程序；Gpu、Vram 讀不到時是 0
public sealed record ProcUse(string Exe, string Name, string Path, int Count, double Cpu, long Memory, double Gpu, long Vram, IReadOnlyList<(uint Pid, long Born)> Ids);

/// 找出最吃資源的程式。同名的處理程序（例如瀏覽器）加在一起算，和工作管理員一樣用「私人工作集」算記憶體。
/// 只有打開「程式」頁時才會量。
public sealed unsafe class ProcessService
{
    [DllImport("ntdll")] static extern int NtQuerySystemInformation(int cls, byte* buf, uint len, out uint need);
    readonly PdhGpu gpu = new(), vram = new(@"\GPU Process Memory(*)\Dedicated Usage");
    readonly Dictionary<uint, (long Cpu, long Born)> before = new(); long at; byte[] buf = new byte[1 << 20];
    readonly Dictionary<string, (string Name, string Path)> names = new(StringComparer.OrdinalIgnoreCase);
    readonly object gate = new();

    /// 第一次呼叫還沒有前後差可以算，CPU 會是 0。
    public List<ProcUse> Sample()
    {
        lock (gate)
        {
            var raw = new List<(uint Pid, string Exe, double Cpu, long Mem, long Born)>(); long now = Stopwatch.GetTimestamp(); double span = Stopwatch.GetElapsedTime(at, now).TotalSeconds * 1e7 * Environment.ProcessorCount;
            uint need; int err;
            while (true) { fixed (byte* b = buf) err = NtQuerySystemInformation(5, b, (uint)buf.Length, out need); if (err != unchecked((int)0xC0000004)) break; buf = new byte[need + 65536]; }
            if (err != 0) return [];
            var seen = new HashSet<uint>();
            fixed (byte* b = buf)
                for (byte* p = b; ;)   // SYSTEM_PROCESS_INFORMATION (x64)
                {
                    uint pid = (uint)*(long*)(p + 80); long mem = *(long*)(p + 8), born = *(long*)(p + 32), cpu = *(long*)(p + 40) + *(long*)(p + 48); ushort len = *(ushort*)(p + 56); char* s = *(char**)(p + 64);
                    if (pid > 4 && s != null)
                    {
                        seen.Add(pid); double use = at != 0 && before.TryGetValue(pid, out var old) && old.Born == born ? Math.Max(0, 100.0 * (cpu - old.Cpu) / span) : 0;
                        before[pid] = (cpu, born); raw.Add((pid, new string(s, 0, len / 2), use, mem, born));
                    }
                    uint next = *(uint*)p; if (next == 0) break; p += next;
                }
            foreach (var k in before.Keys.Where(k => !seen.Contains(k)).ToArray()) before.Remove(k); at = now;

            var g = gpu.ByProcess(); var v = vram.ByProcess();
            return raw.GroupBy(r => r.Exe, StringComparer.OrdinalIgnoreCase).Select(x =>
            {
                // 同一個引擎把這個程式的各處理程序加起來，再取最忙的引擎
                var eng = new Dictionary<string, double>(); double mem = 0;
                foreach (var r in x) { if (g.TryGetValue(r.Pid, out var e)) foreach (var (k, u) in e) eng[k] = eng.GetValueOrDefault(k) + u; if (v.TryGetValue(r.Pid, out var m)) mem += m.Values.Sum(); }
                var (name, path) = Describe(x.Key, x.First().Pid);
                if (Generic.Contains(name) && x.Select(r => WindowTitle(r.Pid)).FirstOrDefault(t => t != "") is { } title) name = title;
                else if (name.StartsWith("Java(TM)") || name.StartsWith("OpenJDK")) name = "Java";
                return new ProcUse(x.Key, name, path, x.Count(), x.Sum(r => r.Cpu), x.Sum(r => r.Mem), eng.Count == 0 ? 0 : Math.Min(100, eng.Values.Max()), (long)mem, x.Select(r => (r.Pid, r.Born)).ToList());
            }).ToList();
        }
    }

    public static IEnumerable<ProcUse> Order(IEnumerable<ProcUse> all, ProcSort by) => by switch
    {
        ProcSort.Cpu => all.OrderByDescending(p => p.Cpu).ThenByDescending(p => p.Memory),
        ProcSort.Gpu => all.Where(p => p.Gpu >= .1 || p.Vram > 20_000_000).OrderByDescending(p => Math.Round(p.Gpu)).ThenByDescending(p => p.Vram),
        _ => all.OrderByDescending(p => p.Memory)
    };

    // 很多程式共用這些名稱，直接顯示看不出是誰，改用視窗標題
    static readonly HashSet<string> Generic = ["Electron", "Java(TM) Platform SE binary", "OpenJDK Platform binary", "Python"];

    static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
    /// Windows 自己的程式、看不到路徑的系統程式和動態島本身，都不給關。
    public static bool CanEnd(ProcUse u) => u.Path != "" && !u.Path.StartsWith(Win, StringComparison.OrdinalIgnoreCase) && !u.Path.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) && u.Ids.All(i => i.Pid != Environment.ProcessId);

    /// 先請它自己關（才有機會存檔），沒有視窗的才直接結束。Left＝還剩幾個沒關掉。force 只在使用者第二次確認後才用。
    public static (int Left, string Why) End(ProcUse u, bool force)
    {
        var mine = new List<Process>(); bool denied = false;
        try
        {
            foreach (var (pid, born) in u.Ids)
            {
                Process? p = null; try { p = Process.GetProcessById((int)pid); if (p.StartTime.ToFileTimeUtc() != born || p.SessionId == 0) { if (p.SessionId == 0) denied = true; p.Dispose(); continue; } mine.Add(p); } // 編號會重複使用，要對過開啟時間才不會關錯
                catch (ArgumentException) { p?.Dispose(); } catch (InvalidOperationException) { p?.Dispose(); } catch (System.ComponentModel.Win32Exception) { denied = true; p?.Dispose(); }
            }
            bool asked = false; if (!force) foreach (var p in mine) try { asked |= p.CloseMainWindow(); } catch (InvalidOperationException) { }
            if (!asked) foreach (var p in mine) try { p.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { denied |= !p.HasExited; }
            var t = Stopwatch.StartNew(); while (mine.Any(p => !Gone(p)) && t.ElapsedMilliseconds < 4000) Thread.Sleep(100); int left = mine.Count(p => !Gone(p));
            return denied ? (left + 1, "這個程式的權限比較高，要到工作管理員關") : (left, "");
        }
        finally { foreach (var p in mine) p.Dispose(); }
        static bool Gone(Process p) { try { return p.HasExited; } catch { return true; } }
    }

    internal static string WindowTitle(uint pid) { try { using var p = Process.GetProcessById((int)pid); return p.MainWindowTitle; } catch { return ""; } }

    (string, string) Describe(string exe, uint pid)
    {
        if (names.TryGetValue(exe, out var n)) return n;
        if (exe == "Memory Compression") return names[exe] = ("Windows 記憶體壓縮", "");
        var path = Native.ProcessPath(pid); string? d = null; try { if (path != "") d = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch { }
        return names[exe] = (string.IsNullOrWhiteSpace(d) ? Path.GetFileNameWithoutExtension(exe) : d.Trim(), path);
    }
}
