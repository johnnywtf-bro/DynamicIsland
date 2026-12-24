using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Gdi = System.Drawing;

namespace DynamicIsland;

/// 右下角圖示：開關和設定都在這裡。
public sealed class Tray : IDisposable
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly Forms.NotifyIcon icon;

    public Tray(Settings cfg, IslandWindow win, Action quit)
    {
        var menu = new Forms.ContextMenuStrip();
        Forms.ToolStripMenuItem Item(string t, Action a) { var i = new Forms.ToolStripMenuItem(t); i.Click += (_, _) => a(); return i; }
        Forms.ToolStripMenuItem Check(string t, Func<bool> get, Action<bool> set)
        {
            var i = new Forms.ToolStripMenuItem(t); i.Click += (_, _) => { set(!get()); cfg.Save(); win.ApplySettings(); };
            menu.Opening += (_, _) => i.Checked = get(); return i;
        }
        Forms.ToolStripMenuItem Mode(string t, Func<FullscreenMode> get, Action<FullscreenMode> set)
        {
            var i = new Forms.ToolStripMenuItem(t);
            foreach (var (m, n) in new[] { (FullscreenMode.Mini, "縮成迷你資訊條"), (FullscreenMode.Hide, "隱藏，只跳警告"), (FullscreenMode.Keep, "照常顯示") }) i.DropDownItems.Add(Check(n, () => get() == m, _ => set(m)));
            return i;
        }
        menu.Items.Add(Item("設定…", win.OpenSettings));
        menu.Items.Add(Item("看教學", win.StartGuide));
        menu.Items.Add(Item("截圖標註", win.StartMark)); menu.Items.Add(Item("開始／停止錄影", win.ToggleRecord));
        var stuck = Item("關掉釘住的圖", win.CloseStuck); menu.Items.Add(stuck); menu.Opening += (_, _) => { stuck.Visible = win.StuckCount > 0; stuck.Text = $"關掉釘住的圖（{win.StuckCount}）"; };
        var scenes = new Forms.ToolStripMenuItem("情境"); scenes.DropDownItems.Add("…"); menu.Items.Add(scenes);
        menu.Opening += (_, _) => { scenes.Visible = cfg.Scenes.Count > 0; scenes.DropDownItems.Clear(); foreach (var s in cfg.Scenes) { var i = Item(s.Name.Replace("&", "&&"), () => _ = win.UseScene(win.SceneNow == s ? null : s)); i.Checked = win.SceneNow == s; scenes.DropDownItems.Add(i); } };
        menu.Items.Add(Check("顯示動態島", () => win.Enabled, v => win.Enabled = v));
        menu.Items.Add(Item("移回螢幕正中央", () => { cfg.OffsetX = 0; cfg.Save(); win.ApplySettings(); }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Mode("遊戲全螢幕時", () => cfg.InGame, v => cfg.InGame = v));
        menu.Items.Add(Mode("影片全螢幕時", () => cfg.InVideo, v => cfg.InVideo = v));
        menu.Items.Add(Check("顯示 Windows 通知", () => cfg.ShowNotifications, v => cfg.ShowNotifications = v));
        menu.Items.Add(Check("記錄剪貼簿", () => cfg.WatchClipboard, v => cfg.WatchClipboard = v));
        menu.Items.Add(Check("Minecraft 血量警告", () => cfg.MinecraftGuard, v => cfg.MinecraftGuard = v));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Check("開機自動啟動", AutoStart, SetAutoStart));
                menu.Items.Add(Item("結束", quit));
        icon = new Forms.NotifyIcon { Icon = Draw(), Text = "動態島", Visible = !Settings.ReadOnly, ContextMenuStrip = menu };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) win.Open(null); };
    }

    internal static bool AutoStart() { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("DynamicIsland") is string s && s.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase); }
    internal static void SetAutoStart(bool on)
    {
        try { using var k = Registry.CurrentUser.CreateSubKey(RunKey); if (on) k.SetValue("DynamicIsland", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("DynamicIsland", false); }
        catch (Exception e) { Log.Write("開機啟動", e); }
    }

    static Gdi.Icon Draw()
    {
        using var b = new Gdi.Bitmap(32, 32); using var g = Gdi.Graphics.FromImage(b); g.SmoothingMode = Gdi.Drawing2D.SmoothingMode.AntiAlias;
        using var p = new Gdi.Drawing2D.GraphicsPath(); p.AddArc(1, 8, 16, 16, 90, 180); p.AddArc(15, 8, 16, 16, 270, 180); p.CloseFigure();
        g.FillPath(Gdi.Brushes.Black, p); using var pen = new Gdi.Pen(Gdi.Color.FromArgb(200, 255, 255, 255), 2); g.DrawPath(pen, p);
        using var c = new Gdi.SolidBrush(Gdi.Color.FromArgb(90, 200, 250)); g.FillEllipse(c, 6, 13, 6, 6);
        return Gdi.Icon.FromHandle(b.GetHicon());
    }
    public void Dispose() { icon.Visible = false; icon.Dispose(); }
}
