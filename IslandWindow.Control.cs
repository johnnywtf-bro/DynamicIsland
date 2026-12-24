using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 控制頁分成幾塊，順序和要不要顯示都能自己決定。
public partial class IslandWindow
{
    internal static readonly (string Id, string Name, string Icon, string Hint)[] Blocks =
    [
        ("Sound", "音量和亮度", "\uE767", ""), ("Blue", "藍牙電量", "\uE702", "有連上裝置才會出現"), ("Scene", "情境", "\uE7BE", ""), ("Macro", "自訂按鈕", "\uE945", "做了按鈕才會出現"), ("Quick", "快速按鈕", "\uE8A9", "麥克風、截圖、錄影、鎖定等五個"), ("Short", "捷徑", "\uE71B", "")
    ];
    /// 設定裡沒寫到的（例如之後新增的區塊）照預設順序排在後面。
    internal List<string> BlockOrder() => cfg.ControlOrder.Concat(Blocks.Select(b => b.Id)).Where(id => Blocks.Any(b => b.Id == id)).Distinct().ToList();

    internal void ArrangeControl()
    {
        FrameworkElement Of(string id) => id switch { "Sound" => LSound, "Blue" => LBlue, "Scene" => LScene, "Macro" => LMacro, "Quick" => LQuick, _ => LShort };
        bool Has(string id) => id switch { "Blue" => blue.Items.Count > 0, "Macro" => cfg.Macros.Count > 0, _ => true };
        var order = BlockOrder(); if (!order.Select(Of).SequenceEqual(LCtl.Children.OfType<FrameworkElement>().Where(e => e != LNone))) { LCtl.Children.Clear(); foreach (var id in order) LCtl.Children.Add(Of(id)); LCtl.Children.Add(LNone); }
        double gap = 0; foreach (var id in order)
        {
            var e = Of(id); bool on = Has(id) && !cfg.ControlHidden.Contains(id); Show(e, on); if (!on) continue;
            // 標籤那幾塊每個自己帶 6 的下緣，按鈕那幾塊四周各帶 3，扣掉之後每一塊的間隔才會一樣
            var (side, top, low) = e is System.Windows.Controls.Primitives.UniformGrid ? (-3.0, -3.0, -3.0) : e is WrapPanel ? (0, 0, -6.0) : (0, 0, 0); e.Margin = new(side, gap + top, side, low); gap = 8;
        }
        Show(LNone, gap == 0);
    }

    // ───────── 開發用 ─────────
    async Task ShotsControl(Action<string> save, string dir)
    {
        Directory.CreateDirectory(dir); FakePlus(); void Go() { ApplySettings(); FillShortcuts(); FillBlue(); Open(Tab.Control); keepUntil = DateTime.Now.AddMinutes(1); }
        blue.Items = [new("", "soundcore V20i", true, 70), new("", "無線滑鼠", false, -1)]; cfg.Scenes = Scenes.Defaults(); cfg.Macros = [new() { Name = "開始讀書", Icon = "\uE7BE" }, new() { Name = "休息" }]; Go(); await Task.Delay(700); save("ctl-usual");
        while (cfg.Shortcuts.Count < 6) cfg.Shortcuts.Add(new() { Name = "記事本", Target = @"C:\Windows\notepad.exe" }); Go(); await Task.Delay(700); save("ctl-six");
        cfg.Shortcuts = []; cfg.Macros = []; blue.Items = []; Go(); await Task.Delay(700); save("ctl-few");
        cfg.Macros = [new() { Name = "開始讀書" }]; cfg.ControlOrder = ["Quick", "Macro", "Sound"]; cfg.ControlHidden = ["Scene", "Short"]; Go(); await Task.Delay(700); save("ctl-own"); cfg.ControlHidden = [.. Blocks.Select(b => b.Id)]; Go(); await Task.Delay(700); save("ctl-none");
        OpenSettings(); settings!.Go("頁面"); await Task.Delay(300); settings.Snap(Path.Combine(dir, "ctl-set.png")); settings.ToEnd(); await Task.Delay(300); settings.Snap(Path.Combine(dir, "ctl-set2.png"));
    }
    internal async Task<string> PokeControl()
    {
        var o = new List<string>(); void Check(string n, bool ok, string info = "") => o.Add((ok ? "通過 " : "失敗 ") + n + " " + info); var keep = (cfg.Shortcuts, cfg.Macros, cfg.Scenes, blue.Items); string Seen() => string.Join(",", LCtl.Children.OfType<FrameworkElement>().Where(e => e.Visibility == Visibility.Visible).Select(e => e.Name)); void Go() { ApplySettings(); FillShortcuts(); FillBlue(); Open(Tab.Control); }
        (cfg.ControlOrder, cfg.ControlHidden) = ([], []); cfg.Scenes = Scenes.Defaults(); cfg.Macros = [new() { Name = "a" }, new() { Name = "b" }]; cfg.Shortcuts = [.. Enumerable.Range(0, 6).Select(_ => new Shortcut { Name = "記事本", Target = @"C:\Windows\notepad.exe" })]; blue.Items = [new("", "耳機", true, 70), new("", "滑鼠", false, -1)]; Go(); LRow.Visibility = Visibility.Visible; UpdateLayout(); await Task.Delay(500);
        Check("全部區塊照預設順序", Seen() == "LSound,LBlue,LScene,LMacro,LQuick,LShort", Seen()); Check("全開也不用捲", PControl.ScrollableHeight == 0, $"多出 {PControl.ScrollableHeight:0}，內容 {LCtl.ActualHeight:0}");
        LRow.Visibility = Visibility.Collapsed; UpdateLayout(); double low = PageHeight(); UpdateLayout(); LRow.Visibility = Visibility.Visible; PControl.Measure(new(462, double.PositiveInfinity)); double stale = PControl.DesiredSize.Height; double tall = PageHeight(); Check("亮度晚一步出現也算對高度", Math.Abs(tall - low - 26) < 2, $"多 {tall - low:0}（只量外層會是 {stale:0}，正確 {PControl.DesiredSize.Height:0}）");
        foreach (var (v, w) in new[] { (0.0, 380.0), (-1, 380), (150, 380), (50, 6) }) { var bar = new SlideBar { Min = 5, Value = v }; bar.Measure(new(w, 26)); bar.Arrange(new(0, 0, w, 26)); } Check("亮度 0% 或拉桿很窄不會出錯", true);
        blue.Items = []; cfg.Macros = []; Go(); Check("沒有藍牙和按鈕就不佔位子", Seen() == "LSound,LScene,LQuick,LShort", Seen());
        cfg.ControlOrder = ["Short", "沒有這個", "Sound", "Short"]; cfg.ControlHidden = ["Quick"]; Go(); Check("自己排的順序", Seen() == "LShort,LSound,LScene", Seen()); cfg.Macros = [new() { Name = "a" }]; FillMacros(); Check("新按鈕照位置出現", Seen() == "LShort,LSound,LScene,LMacro", Seen()); cfg.ControlHidden = ["Quick", "Macro"]; FillMacros(); Check("藏起來的不會自己跑出來", !Seen().Contains("LMacro"));
        cfg.ControlHidden = [.. Blocks.Select(b => b.Id)]; Go(); Check("全部藏起來有說明", Seen() == "LNone"); (cfg.ControlOrder, cfg.ControlHidden) = ([], []); (cfg.Shortcuts, cfg.Macros, cfg.Scenes, blue.Items) = keep; Go(); Check("排回來", Seen().StartsWith("LSound,") && LCtl.Children.Count == 7); keepUntil = default; Settle(); await Task.Delay(300); return string.Join("\n", o);
    }
}
