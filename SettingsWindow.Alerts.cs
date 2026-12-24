using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DynamicIsland.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// 設定裡的自訂提醒和聲音，還有左邊的分組。
public sealed partial class SettingsWindow
{
    // ───────── 分組 ─────────
    static readonly (string Name, string Icon, string[] Parts)[] Groups =
    [
        ("風格", "\uE790", ["風格"]), ("版面", "\uE8A9", ["膠囊", "頁面", "大小與位置"]), ("提醒", "\uEA8F", ["提醒", "自訂提醒", "聲音", "專注"]), ("快速操作", "\uE945", ["按鈕", "捷徑", "情境", "快捷鍵"]), ("工具", "\uE90F", ["計時與天氣", "遊戲", "錄影與搜尋", "AI"]), ("其他", "\uE712", ["其他"])
    ];
    static readonly Dictionary<string, string> lastPart = []; int top;
    static (string Name, string Icon, string[] Parts) GroupOf(string part) => Groups.First(g => g.Parts.Contains(part));
    static string PartName(string part) => part == "提醒" ? "內建提醒" : part; // 和整組同名，換個說法才分得出來
    static string PathOf(string part) => GroupOf(part) is var g && g.Parts.Length > 1 ? $"{g.Name} › {PartName(part)}" : part;
    /// 上面的小標籤，和動態島展開後的分頁長得一樣。
    void Parts(string on)
    {
        var g = GroupOf(on); lastPart[g.Name] = on; if (g.Parts.Length == 1) return; var w = new WrapPanel { Margin = new(0, 0, 0, 10) };
        foreach (var p in g.Parts) { bool yes = p == on; var b = Button(new TextBlock { Text = PartName(p), FontSize = 12.5, Foreground = yes ? Paint.Over(Paint.Ink) : Paint.Ink }, () => Go(p), true); b.Background = yes ? Paint.Ink : Paint.Card; b.Padding = new(12, 6, 12, 6); b.Margin = new(0, 0, 6, 4); System.Windows.Automation.AutomationProperties.SetName(b, "分頁：" + PartName(p)); w.Children.Add(b); }
        page.Children.Add(w);
    }

    /// 按了往下拉出一串可以選的。
    void Drop(FrameworkElement by, IEnumerable<(string Value, string Name)> all, string now, Action<string> pick, bool stay = false)
    {
        var list = new StackPanel(); var drop = new Popup { PlacementTarget = by, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Child = new Border { Background = Paint.Page, BorderBrush = Paint.Track, BorderThickness = new(1), CornerRadius = Paint.R(12), Padding = new(5), Margin = new(0, 4, 0, 0), Child = new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } } };
        foreach (var (v, n) in all) { var t = new TextBlock { Text = n, Foreground = v == now ? Paint.Cyan : Paint.Ink, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis }; var x = Button(t, () => { if (!stay) drop.IsOpen = false; else foreach (Button o in list.Children) ((TextBlock)o.Content).Foreground = o.Content == t ? Paint.Cyan : Paint.Ink; pick(v); }); x.HorizontalContentAlignment = HorizontalAlignment.Left; list.Children.Add(x); }
        if (list.Children.Count == 0) list.Children.Add(new TextBlock { Text = "沒有可以選的", Foreground = Paint.Dim, Margin = new(10, 6, 10, 6) }); drop.IsOpen = true;
    }

    // ───────── 聲音 ─────────
    string saySound = ""; bool addingSound;
    /// 選聲音的按鈕。選的時候先播給你聽，選單不會關掉，可以一個一個試。
    Button SoundPick(string name, Func<string> get, Action<string> set)
    {
        var t = new TextBlock { MaxWidth = tiny ? 90 : 140, TextTrimming = TextTrimming.CharacterEllipsis }; void Show() => t.Text = Sounds.NameOf(get()) + "  ▾"; Show(); Button b = null!; b = Button(t, () => Drop(b, [.. Sounds.Ready, .. Sounds.Own()], get(), v => { set(v); Apply(); Show(); island.Ring(v); }, true), true); System.Windows.Automation.AutomationProperties.SetName(b, name + "的聲音"); return b;
    }
    Button KindPick(string key) => SoundPick(Sounds.Kinds.First(k => k.Key == key).Name, () => cfg.Sounds.GetValueOrDefault(key, ""), v => cfg.Sounds[key] = v);
    void SoundPage()
    {
        Head("每種提醒的聲音", "選的時候會先播給你聽"); foreach (var (key, name, icon) in Sounds.Kinds) Row(name, "", KindPick(key), icon, Paint.Dim); Slide("音量", 0, 100, 5, "%", () => cfg.SoundVolume, v => cfg.SoundVolume = v);
        Note("「Windows 預設」的大小聲跟著 Windows，不受上面的音量影響。自訂提醒的聲音在每一條裡選。專注或安靜的情境裡，被收起來的通知不會響。");
        Head("自己的音效", "mp3、wav、m4a 等都可以，最長留十秒。會另外存一份，原本的檔案可以搬走"); foreach (var (id, name) in indexing ? [] : Sounds.Own())
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal }; var play = Button(Glyph("\uE768", 12), () => island.Ring(id)); play.ToolTip = "聽聽看"; System.Windows.Automation.AutomationProperties.SetName(play, "播放 " + name); p.Children.Add(play);
            var x = Button(Glyph("\uE74D", 13), () => { try { Sounds.Remove(id); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { saySound = "刪不掉，可能正在播。等一下再試。"; Go(now); return; } foreach (var k in cfg.Sounds.Where(k => k.Value == id).Select(k => k.Key).ToArray()) cfg.Sounds[k] = "ding"; foreach (var r in cfg.Rules.Where(r => r.Sound == id)) r.Sound = "ding"; Apply(); Go(now); }); x.ToolTip = "刪除，用到它的會改成「叮」"; System.Windows.Automation.AutomationProperties.SetName(x, "刪除 " + name); p.Children.Add(x); Row(name, "", p);
        }
        var add = Button(Text(addingSound ? "處理中…" : "加入音效…"), () => { if (Pick("聲音|*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac;*.ogg|所有檔案|*.*") is { } f) AddSound(f); }, true); add.IsEnabled = !addingSound; page.Children.Add(AtLeft(add)); if (saySound != "") { Note(saySound); if (!indexing) saySound = ""; }
    }
    async void AddSound(string f)
    {
        addingSound = true; Go(now); try { var id = await Task.Run(() => Sounds.Add(f)); saySound = $"「{Sounds.NameOf(id)}」加好了，上面每一種都可以選它。"; island.Ring(id); } catch (FileToolException e) { saySound = e.Message + "。"; } catch (Exception e) { Log.Write("加入音效", e); saySound = "這個檔案加不進來。"; }
        addingSound = false; if (now == "聲音" && !Searching) Go(now);
    }

    // ───────── 自訂提醒 ─────────
    string ruleOpen = "";
    void RulePage()
    {
        Head("自訂提醒", "你在意的事發生時叫你"); if (cfg.Rules.Count == 0) Note("例如「記憶體超過 90%」「Blender 算完關掉時」「通知裡有媽媽」。");
        foreach (var r in cfg.Rules.ToArray())
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal }; bool open = ruleOpen == r.Id; var more = Button(Glyph(open ? "\uE70E" : "\uE70F", 12), () => { ruleOpen = open ? "" : r.Id; Go(now); }); more.ToolTip = open ? "收起來" : "修改"; System.Windows.Automation.AutomationProperties.SetName(more, (open ? "收起 " : "修改 ") + r.Tell); p.Children.Add(more);
            var on = Switch(() => r.On, v => { r.On = v; }); on.Margin = new(8, 0, 0, 0); System.Windows.Automation.AutomationProperties.SetName(on, r.Tell); p.Children.Add(on); Row(r.Tell, !r.Ready ? "還沒填完，不會跳" : r.Say == "" ? "" : $"會說「{r.Say}」", p, r.Me.Icon, r.On && r.Ready ? Paint.Orange : Paint.Dim); if (open) Edit(r);
        }
        if (cfg.Rules.Count >= 20) { Note("最多 20 條。"); return; }
        Head("加一條", "挑一種，加進來再改數字"); var w = new WrapPanel();
        foreach (var k in Rule.Kinds) { var b = Button(Text(k.Name), () => { var r = new Rule { When = k.When, Value = k.Need == 0 ? k.Start.ToString("0") : "" }; cfg.Rules.Add(r); ruleOpen = r.Id; Changed(); }, true); b.Margin = new(0, 0, 6, 6); w.Children.Add(b); spots.Add(new(now, head, k.Name, "自訂提醒", w)); }
        page.Children.Add(w); Note("同一件事跳過之後，要先恢復正常才會再跳，不會一直吵。這台電腦量不到的（例如沒有獨立顯卡）就不會跳。提醒要在動態島開著時才有。");

        void Changed() { Apply(); Go(now); }
        void Edit(Rule r)
        {
            var k = r.Me; void In(string label, string hint, FrameworkElement e) => Row(label, hint, e).Padding = new(42, 7, 10, 7);
            if (k.Need == 0)
            {
                var n = new StackPanel { Orientation = Orientation.Horizontal }; var b = Box(r.Limit.ToString("0"), v => { r.Value = double.TryParse(v, out var x) ? Math.Clamp(Math.Round(x), k.Min, k.Max).ToString("0") : k.Start.ToString("0"); Changed(); }, 56); b.MaxLength = 5; n.Children.Add(b); n.Children.Add(new TextBlock { Text = k.Unit, Foreground = Paint.Dim, Margin = new(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }); In(r.Below ? "低於多少" : "超過多少", "", n);
                if (r.When is not (When.Disk or When.Battery)) { var h = new StackPanel { Orientation = Orientation.Horizontal }; h.Children.Add(Box(r.Hold.ToString("0"), v => { r.Hold = double.TryParse(v, out var x) ? Math.Clamp(Math.Round(x), 0, 3600) : 10; Changed(); }, 56)); h.Children.Add(new TextBlock { Text = "秒", Foreground = Paint.Dim, Margin = new(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }); In("要連續多久", "一下子衝高不算", h); }
            }
            else if (k.Need == 1)
            {
                var a = new StackPanel { Orientation = Orientation.Horizontal }; a.Children.Add(Box(r.Value, v => { r.Value = v.Trim(); Changed(); }, narrow ? 90 : 130)); Button b = null!; b = Button(Text("正在開的…"), () => Drop(b, Open().Select(x => (x, x)), r.App, v => { r.Value = v; Changed(); }), true); b.Margin = new(6, 0, 0, 0); a.Children.Add(b); In("哪個程式", "打名稱，或從正在開的挑", a);
            }
            else In(k.Need == 2 ? "要有哪個字" : "檔名要有哪個字", k.Need == 2 ? "程式名稱、標題、內容都會找" : "空白＝每一個下載都算", Box(r.Value, v => { r.Value = v.Trim(); Changed(); }, narrow ? 110 : 160));
            In("提醒時說什麼", "空白＝自動寫", Box(r.Say, v => { r.Say = v.Trim(); Changed(); }, narrow ? 110 : 160)); In("聲音", "", SoundPick(r.Tell, () => r.Sound, v => r.Sound = v)); In("專注或玩遊戲時也跳", "關掉的話會先收著", Switch(() => r.Loud, v => r.Loud = v));
            var end = new StackPanel { Orientation = Orientation.Horizontal }; end.Children.Add(Button(Text("試一下"), () => island.TryRule(r), true)); var del = Button(Text("刪除這一條"), () => { cfg.Rules.Remove(r); Changed(); }, true); del.Margin = new(6, 0, 0, 0); end.Children.Add(del); In("", "", end);
        }
        static IEnumerable<string> Open()
        {
            var o = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase); foreach (var p in Process.GetProcesses()) using (p) try { if (p.MainWindowHandle != 0 && p.MainWindowTitle != "" && p.Id != Environment.ProcessId) o.Add(p.ProcessName); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } return o;
        }
    }
}
