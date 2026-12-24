using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DynamicIsland.Services;

public sealed record Track(string Title, string Artist, bool Playing, byte[]? Cover, TimeSpan Position, TimeSpan Length, DateTimeOffset At)
{
    public TimeSpan Now { get { var p = Playing ? Position + (DateTimeOffset.Now - At) : Position; return p > Length ? Length : p < TimeSpan.Zero ? TimeSpan.Zero : p; } }
}

/// 任何會跟 Windows 回報播放狀態的程式都抓得到（Spotify、瀏覽器、哔哩哔哩…）。
public sealed class MediaService
{
    public Track? Current { get; internal set; }
    public event Action<bool>? Changed;   // true＝換歌

    GlobalSystemMediaTransportControlsSessionManager? mgr;
    GlobalSystemMediaTransportControlsSession? ses;
    readonly SemaphoreSlim gate = new(1, 1);

    public async Task Start()
    {
        try
        {
            mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            mgr.CurrentSessionChanged += (_, _) => Attach();
            Attach();
        }
        catch (Exception e) { Log.Write("媒體控制", e); }
    }

    void Attach()
    {
        try
        {
            var next = mgr!.GetCurrentSession();
            if (ses != null) { ses.MediaPropertiesChanged -= OnMedia; ses.PlaybackInfoChanged -= OnPlay; ses.TimelinePropertiesChanged -= OnTime; }
            ses = next;
            if (ses != null) { ses.MediaPropertiesChanged += OnMedia; ses.PlaybackInfoChanged += OnPlay; ses.TimelinePropertiesChanged += OnTime; }
        }
        catch (Exception e) { Log.Write("切換播放來源", e); }
        _ = Refresh(true);
    }

    void OnMedia(object s, object e) => _ = Refresh(true);
    void OnPlay(object s, object e) => _ = Refresh(false);
    void OnTime(object s, object e) => _ = Refresh(false);

    async Task Refresh(bool media)
    {
        await gate.WaitAsync();
        try
        {
            var s = ses; var old = Current;
            if (s == null) { Current = null; Changed?.Invoke(false); return; }
            var t = s.GetTimelineProperties();
            bool playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            string title = old?.Title ?? "", artist = old?.Artist ?? ""; var cover = old?.Cover;
            if (media || old == null)
            {
                var p = await s.TryGetMediaPropertiesAsync();
                title = p?.Title ?? ""; artist = p?.Artist ?? ""; cover = p?.Thumbnail is { } th ? await ReadAll(th) : null;
            }
            if (title == "") { Current = null; Changed?.Invoke(false); return; }
            Current = new Track(title, artist, playing, cover, t.Position, t.EndTime - t.StartTime, t.LastUpdatedTime.Year < 2000 ? DateTimeOffset.Now : t.LastUpdatedTime);
            Changed?.Invoke(old?.Title != title);
        }
        catch (Exception e) { Log.Write("讀取歌曲", e); }
        finally { gate.Release(); }
    }

    static async Task<byte[]?> ReadAll(IRandomAccessStreamReference r)
    {
        try
        {
            using var s = await r.OpenReadAsync();
            if (s.Size == 0 || s.Size > 8_000_000) return null;
            using var rd = new DataReader(s); await rd.LoadAsync((uint)s.Size);
            var b = new byte[s.Size]; rd.ReadBytes(b); return b;
        }
        catch { return null; }
    }

    async Task Do(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> f)
    {
        try { if (ses is { } s) await f(s); } catch (Exception e) { Log.Write("播放控制", e); }
    }
    public Task Toggle() => Do(s => s.TryTogglePlayPauseAsync());
    public Task Next() => Do(s => s.TrySkipNextAsync());
    public Task Previous() => Do(s => s.TrySkipPreviousAsync());
}
