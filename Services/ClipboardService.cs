using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DynamicIsland.Services;

public sealed record Clip(string? Text, BitmapSource? Image, DateTime At);

/// 只存在記憶體裡，關掉就沒了，不寫進硬碟（使用者自己釘選的除外）。
public sealed class ClipboardService
{
    public readonly List<Clip> Items = new();
    public event Action? Changed;
    public event Action<string>? Copied;                     // 使用者剛複製了文字（從這裡複製回去的不算）
    string mine = "";
    readonly Settings cfg; readonly Dispatcher ui; bool busy;
    public ClipboardService(Settings s, Dispatcher d) { cfg = s; ui = d; }

    public async void OnUpdate()
    {
        if (!cfg.WatchClipboard || busy) return;
        busy = true;
        try
        {
            for (int i = 0; i < 5; i++)
            {
                await Task.Delay(60 + i * 80); // 複製的程式可能還握著剪貼簿
                try { Read(); return; }
                catch (System.Runtime.InteropServices.COMException) { }
                catch (Exception e) { Log.Write("剪貼簿", e); return; }
            }
        }
        finally { busy = false; }
    }

    void Read()
    {
        var d = Clipboard.GetDataObject(); if (d == null || IsSecret(d)) return;
        if (d.GetDataPresent(DataFormats.UnicodeText) && d.GetData(DataFormats.UnicodeText) is string t && !string.IsNullOrWhiteSpace(t))
        {
            if (t.Length > 200_000) return;
            Items.RemoveAll(c => c.Text == t); Add(new Clip(t, null, DateTime.Now)); if (t != mine) Copied?.Invoke(t); mine = "";
        }
        else if (d.GetDataPresent(DataFormats.Bitmap) && Clipboard.GetImage() is { } img)
        {
            var solid = new FormatConvertedBitmap(img, System.Windows.Media.PixelFormats.Bgr32, null, 0); // 有些程式的透明度是壞的
            var copy = new WriteableBitmap(solid); copy.Freeze();
            Add(new Clip(null, copy, DateTime.Now));
            foreach (var old in Items.Where(c => c.Image != null).Skip(4).ToArray()) Items.Remove(old);
        }
    }

    void Add(Clip c) { Items.Insert(0, c); if (Items.Count > 30) Items.RemoveAt(30); Changed?.Invoke(); }

    /// 密碼管理程式會標記「不要記錄」，要尊重它。
    static bool IsSecret(IDataObject d)
    {
        if (d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || d.GetDataPresent("Clipboard Viewer Ignore")) return true;
        return d.GetDataPresent("CanIncludeInClipboardHistory") && d.GetData("CanIncludeInClipboardHistory") is MemoryStream m && m.Length >= 4 && BitConverter.ToInt32(m.ToArray(), 0) == 0;
    }

    public bool CopyBack(Clip c)
    {
        try { mine = c.Text ?? ""; if (c.Text != null) Clipboard.SetDataObject(c.Text, true); else if (c.Image != null) Clipboard.SetImage(c.Image); return true; }
        catch (Exception e) { Log.Write("複製回剪貼簿", e); return false; }
    }
    /// 同時放一般點陣圖和 PNG，聊天軟體和瀏覽器會挑 PNG，不會變色也不會糊。
    public bool CopyImage(BitmapSource img)
    {
        try { var m = new MemoryStream(); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(img)); e.Save(m); m.Position = 0; var d = new DataObject(); d.SetImage(img); d.SetData("PNG", m); Clipboard.SetDataObject(d, true); return true; }
        catch (Exception e) { Log.Write("複製截圖", e); return false; }
    }
    public void Clear() { Items.Clear(); Changed?.Invoke(); }
}
