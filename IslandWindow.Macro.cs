using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 自己排的膠囊文字、自訂按鈕。
public partial class IslandWindow
{
    // ───────── 膠囊文字 ─────────
    /// 名稱就是 { } 裡要打的字。量不到時回傳空字串。
    internal static readonly (string Name, Func<IslandWindow, string> Get)[] Tokens =
    [
        ("時間", _ => DateTime.Now.ToString("HH:mm")), ("秒", _ => DateTime.Now.ToString("ss")), ("日期", _ => DateTime.Now.ToString("M/d")), ("星期", _ => DateTime.Now.ToString("ddd")), ("CPU", w => $"{w.sys.Cpu:0}%"), ("GPU", w => w.sys.Gpu >= 0 ? $"{w.sys.Gpu:0}%" : ""), ("GPU溫度", w => w.sys.GpuTemp >= 0 ? $"{w.sys.GpuTemp:0}°" : ""),
        ("記憶體", w => $"{w.sys.Ram:0}%"), ("Ping", w => w.sys.PingMs >= 0 ? $"{w.sys.PingMs}ms" : ""), ("下載", w => Speed(w.sys.DownBps)), ("上傳", w => Speed(w.sys.UpBps)), ("電池", w => w.battery >= 0 ? $"{w.battery}%" : ""), ("耳機", w => w.blue.Items.FirstOrDefault(b => b.Audio && b.Battery >= 0) is { } b ? $"{b.Battery}%" : ""),
        ("天氣", w => w.weather.Now?.Text ?? ""), ("氣溫", w => w.weather.Now is { } n ? $"{n.Temp:0}°" : ""), ("下個提醒", w => w.Idle("Remind")), ("待辦", w => $"{w.cfg.Todos.Count(t => !t.Done)}"), ("今天專注", w => Mins(w.stats.Focus(1)))
    ];
    /// 「｜」分段。一段裡的 { } 全部量不到就整段不顯示；打錯的名稱照原樣留著，才看得出來哪裡錯。
    List<string> PillParts(string text)
    {
        var o = new List<string>(); foreach (var part in OneLine(text).Split('｜', '|'))
        {
            int asked = 0, got = 0; var s = Regex.Replace(part, @"\{([^{}]{1,12})\}", m => { var k = m.Groups[1].Value.Trim(); var t = Tokens.FirstOrDefault(x => x.Name.Equals(k, StringComparison.OrdinalIgnoreCase)); if (t.Get == null) return m.Value; asked++; var v = t.Get(this); if (v != "") got++; return v; }).Trim();
            if (s != "" && (asked == 0 || got > 0)) o.Add(s);
        }
        return o;
    }
    internal string PillNow() => Join([.. PillParts(cfg.PillText)]);

    // ───────── 自訂按鈕 ─────────
    string macroOn = ""; CancellationTokenSource? macroStop; internal readonly List<string> macroLog = [];
    internal void FillMacros()
    {
        LMacro.Children.Clear(); Show(LMacro, cfg.Macros.Count > 0); if (cfg.Macros.Count == 0) return;
        foreach (var m in cfg.Macros)
        {
            bool on = macroOn == m.Id; var ink = on ? Paint.Over(Tint(Paint.Cyan)) : Paint.Ink; var p = new StackPanel { Orientation = Orientation.Horizontal }; var i = Glyph(on ? "\uE71A" : m.Icon, 13, on ? ink : Tint(Paint.Cyan)); i.Margin = new(0, 0, 6, 0); p.Children.Add(i); p.Children.Add(new TextBlock { Text = Cut(m.Name, 10), FontSize = 12.5, Foreground = ink });
            var b = new Button { Style = (Style)FindResource("Btn"), Background = on ? Tint(Paint.Cyan) : (Brush)FindResource("Card"), Padding = new(12, 6, 12, 6), Margin = new(0, 0, 6, 6), Content = p, ToolTip = on ? "再按一次就停下來" : m.Steps.Count == 0 ? "還沒有設定要做什麼" : string.Join(" → ", m.Steps.Select(s => Macro.Kind(s.Do).Name)) }; System.Windows.Automation.AutomationProperties.SetName(b, m.Name); b.Click += (_, _) => RunMacro(m); LMacro.Children.Add(b);
        }
        var edit = Tiny("\uE70F", "編輯按鈕", () => { OpenSettings(); settings!.Go("按鈕"); }); edit.Margin = new(0, 1, 0, 6); LMacro.Children.Add(edit);
    }
    internal async void RunMacro(Macro m)
    {
        if (macroOn != "") { bool same = macroOn == m.Id; macroStop?.Cancel(); if (same) return; for (int i = 0; i < 40 && macroOn != ""; i++) await Task.Delay(25); if (macroOn != "") return; }
        if (m.Steps.Count == 0) { OpenSettings(); settings!.Go("按鈕"); return; }
        macroOn = m.Id; using var cut = macroStop = new(); FillMacros(); var bad = new List<string>();
        try { foreach (var s in m.Steps.ToArray()) { cut.Token.ThrowIfCancellationRequested(); bool ok; try { ok = await Do(s, cut.Token); } catch (Exception e) when (e is not OperationCanceledException) { Log.Write("自訂按鈕", e); ok = false; } if (!ok) bad.Add(Macro.Kind(s.Do).Name + (s.Do is Act.Open && s.Value != "" ? " " + Cut(Path.GetFileName(s.Value.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : s.Value, 16) : "")); } }
        catch (OperationCanceledException) { }
        finally { macroOn = ""; macroStop = null; FillMacros(); }
        if (bad.Count > 0) Push(new("\uE7BA", $"{m.Name}：{bad.Count} 件沒做到", string.Join("、", bad), Paint.Orange, 6, true, Tab.Control, "", null, true));
    }
    /// 做一件事，回傳有沒有成功。測試時不真的動到電腦，只記下來。
    async Task<bool> Do(Step s, CancellationToken ct)
    {
        if (demo && s.Do is not (Act.Timer or Act.StopTimer or Act.Scene or Act.SceneOff or Act.Page or Act.Style or Act.Wait)) { macroLog.Add($"{s.Do} {s.Value}".Trim()); return s.Value != "bad"; }
        double n = Macro.Number(s);
        switch (s.Do)
        {
            case Act.Open: return s.Value != "" && await Task.Run(() => Run(Environment.ExpandEnvironmentVariables(!s.Value.Contains(':') && !s.Value.Contains('\\') && s.Value.Contains('.') && !s.Value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? "https://" + s.Value : s.Value)), ct);
            case Act.Copy: return s.Value != "" && clips.CopyBack(new(s.Value, null, DateTime.Now));
            case Act.Volume or Act.Mute or Act.Unmute: await ReadSound(); if (volume < 0) return false; if (s.Do == Act.Volume) SetVolume(n); else if (muted != (s.Do == Act.Mute)) FlipMute(); return true;
            case Act.MicOff or Act.MicOn: await ReadSound(); if (micMuted == null) return false; if (micMuted != (s.Do == Act.MicOff)) FlipMic(); return true;
            case Act.Light: return await Task.Run(() => { if (Brightness.Get() < 0) return false; Brightness.Set(n); return true; }, ct);
            case Act.Timer: StartTimer(n == cfg.FocusMinutes ? Pomodoro : "倒數", n); return true;
            case Act.StopTimer: timer.Stop(); RefreshTimer(); return true;
            case Act.Scene: if (cfg.Scenes.FirstOrDefault(x => x.Id == s.Value) is not { } to) return false; if (SceneNow != to) await UseScene(to); return true;
            case Act.SceneOff: if (SceneNow != null) await UseScene(null); return true;
            case Act.Music: if (media.Current == null) return false; await media.Toggle(); return true;
            case Act.NextSong: if (media.Current == null) return false; await media.Next(); return true;
            case Act.Page: if (!Enum.TryParse<Tab>(s.Value, out var t) || tabs.All(x => x.Id != t)) return false; Open(t); return true;
            case Act.Style: if (StyleNamed(s.Value) is not { } look) return false; UseStyle(look); return true;
            case Act.Shot: StartMark(); return true;
            case Act.Record: ToggleRecord(); return true;
            case Act.Lock: return Native.LockWorkStation();
            case Act.Wait: await Task.Delay(TimeSpan.FromSeconds(n), ct); return true;
        }
        return false;
    }
    internal void TryPop() { keepUntil = default; if (look == Look.Full) Settle(); popTimer.Stop(); pops.Clear(); ShowPop(new("\uEA8F", "提醒會長這樣", "換個效果再按一次看看", Paint.Cyan, 3, false, Tab.Today)); }
}
