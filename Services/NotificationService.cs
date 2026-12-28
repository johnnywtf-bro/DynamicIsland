using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace DynamicIsland.Services;

public sealed record Notice(uint Id, string App, string Title, string Body, DateTimeOffset At);

/// 讀 Windows 通知中心。Discord、遊戲等只要有跳 Windows 通知就會出現在這裡。
public sealed class NotificationService
{
    public string Status { get; internal set; } = "正在連接 Windows 通知…";
    public IReadOnlyList<Notice> Items { get; internal set; } = [];
    public event Action<Notice>? Arrived;
    public event Action? Changed;
    UserNotificationListener? listener;

    /// 要在介面執行緒呼叫，Windows 才能跳出授權詢問。
    public async Task Start(CancellationToken ct)
    {
        try
        {
            listener = UserNotificationListener.Current;
            var access = await listener.RequestAccessAsync();
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                Status = "Windows 沒有允許讀取通知。請到「設定 › 隱私權與安全性 › 通知」打開。"; Changed?.Invoke(); return;
            }
            Status = "";
        }
        catch (Exception e) { Status = "這台電腦讀不到 Windows 通知"; Log.Write("通知授權", e); Changed?.Invoke(); return; }
        _ = Task.Run(() => Loop(ct));
    }

    async Task Loop(CancellationToken ct)
    {
        HashSet<uint>? known = null; var cache = new Dictionary<uint, Notice?>(); // 讀一則的內容很慢，每則只讀一次
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var raw = await listener!.GetNotificationsAsync(NotificationKinds.Toast);
                var ids = raw.Select(n => n.Id).ToHashSet();
                if (known == null || !known.SetEquals(ids))
                {
                    foreach (var id in cache.Keys.Except(ids).ToArray()) cache.Remove(id);
                    foreach (var n in raw.Where(n => !cache.ContainsKey(n.Id))) cache[n.Id] = Read(n);
                    var all = cache.Values.OfType<Notice>().OrderByDescending(n => n.At).ToList();
                    Items = all;
                    if (known != null) foreach (var n in all.Where(n => !known.Contains(n.Id)).Reverse().TakeLast(3)) Arrived?.Invoke(n);
                    known = ids; Changed?.Invoke();
                }
            }
            catch (Exception e) { Log.Write("讀取通知", e); }
            try { await Calm.Rest(1000, 2000, 5000, ct); } catch { return; }
        }
    }

    static Notice? Read(UserNotification n)
    {
        try
        {
            string app = ""; try { app = n.AppInfo.DisplayInfo.DisplayName; } catch { }
            var texts = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => t.Text).ToList() ?? [];
            if (texts.Count == 0) return null;
            return new Notice(n.Id, app, texts[0], string.Join(" ", texts.Skip(1)), n.CreationTime);
        }
        catch { return null; }
    }

    public void Dismiss(uint id) { try { listener?.RemoveNotification(id); Items = Items.Where(i => i.Id != id).ToList(); Changed?.Invoke(); } catch (Exception e) { Log.Write("清除通知", e); } }
}
