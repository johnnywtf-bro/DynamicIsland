using System.Windows.Controls;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 截圖抓文字、遊玩與專注統計。
public partial class IslandWindow
{
    bool snipping;
    /// 讓使用者框一塊主螢幕，回傳當時的整張畫面和框的範圍；取消就是 null。
    async Task<(int[]? Pixels, Int32Rect? Area)> PickArea(string say)
    {
        bool outer = snipping; snipping = true;
        try
        {
            keepUntil = default; if (typing) StopTyping(); popTimer.Stop(); pop = null; Show(Look.Hidden); await Task.Delay(320); // 等動態島消失，才不會被拍進去
            int w = Native.GetSystemMetrics(0), h = Native.GetSystemMetrics(1); var px = await Task.Run(() => Native.Capture(0, 0, w, h)); if (px == null) return (null, null);
            var win = new SnipWindow(px, w, h, say); win.ShowDialog(); return (px, win.Picked);
        }
        finally { Settle(); snipping = outer; }
    }
    async void StartSnip()
    {
        if (snipping || asking != null) return; snipping = true;
        try
        {
            int w = Native.GetSystemMetrics(0); var (px, got) = await PickArea("拖曳框選要抓的文字，按 Esc 取消"); if (px == null || got is not { } r) return;
            string text; try { text = await ScreenText.Read(SnipWindow.Crop(px, w, r), r.Width, r.Height, cfg.OcrLanguage); } catch (InvalidOperationException e) { Open(Tab.Ai); Bubble(e.Message, false); return; }
            Open(Tab.Ai); keepUntil = DateTime.Now.AddSeconds(15); ShowSnip(text);
        }
        catch (Exception e) { Log.Write("截圖抓文字", e); Settle(); }
        finally { snipping = false; NextPop(); }
    }

    void ShowSnip(string text)
    {
        if (text.Trim() == "") { Bubble("這一塊沒有看到文字，框大一點再試試。", false); return; }
        var t = Bubble(text, false); var box = (Border)t.Parent; box.Child = null; var s = new StackPanel(); s.Children.Add(t); box.Child = s; var row = new WrapPanel { Margin = new(0, 8, 0, 2) }; s.Children.Add(row);
        Button copy = null!; copy = Chip("複製", () => { ((TextBlock)copy.Content).Text = clips.CopyBack(new(text, null, DateTime.Now)) ? "已複製" : "再按一次"; }); row.Children.Add(copy);
        row.Children.Add(Chip("翻譯", () => Ask("翻譯這段文字", text, AiService.Translator(text))));
        row.Children.Add(Chip("解釋", () => Ask("解釋這段文字", text, AiService.Explain))); AScroll.ScrollToEnd();
    }

    // ───────── 統計 ─────────
    static string Mins(double m) => m >= 60 ? $"{(int)m / 60} 小時 {(int)m % 60} 分" : $"{(int)m} 分";
    void Count() => stats.Tick(games.Current?.Name, timer.Active && !timer.Paused && timer.Label == Pomodoro);
    void FillPlayStats()
    {
        SPlay.Text = $"今天玩了 {Mins(stats.Play(1))}"; var top = stats.Top(7);
        SPlayInfo.Text = $"這七天 {Mins(stats.Play(7))}" + (top.Count > 0 ? $"\n最常玩 {top[0].Name}" : ""); SPlayBars.Set(stats.PlayDays(), Tint(Paint.Orange));
    }
}
