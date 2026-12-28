using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DynamicIsland.Services;

public sealed record Track(string Title, string Artist, bool Playing, byte[]? Cover, TimeSpan Position, TimeSpan Length, DateTimeOffset At, bool CanSeek = false, double Rate = 1)
{
    public TimeSpan Now { get { var p = Playing ? Position + (DateTimeOffset.Now - At) * Rate : Position; return p > Length && Length > TimeSpan.Zero ? Length : p < TimeSpan.Zero ? TimeSpan.Zero : p; } }
}
/// 一個正在播放（或暫停中）的程式。On＝現在顯示、按鈕控制的是它。
public sealed record Source(string Id, string Name, string Title, bool Playing, bool On);

/// 一個播放來源：別的程式，或動態島自己放的本機歌曲。
public interface IDeck
{
    string Id { get; }
    string Name { get; }
    /// true＝歌名、封面也可能變了。會從任何執行緒來。
    event Action<IDeck, bool>? Changed;
    /// names＝要不要重讀歌名和封面；不用的話沿用 old 的。沒有東西在放就回傳 null。
    Task<Track?> Read(Track? old, bool names);
    Task<bool> Toggle(); Task<bool> Pause(); Task<bool> Next(); Task<bool> Previous(); Task<bool> Seek(TimeSpan to);
    void Close();
}

/// 任何會跟 Windows 回報播放狀態的程式都抓得到（Spotify、瀏覽器、哔哩哔哩…）。同時有好幾個時可以自己選要控制哪一個。
public sealed class MediaService
{
    public Track? Current { get; internal set; }
    public IReadOnlyList<Source> Sources { get; internal set; } = [];
    public event Action<bool>? Changed;   // true＝換歌
    public readonly SongPlayer Songs = new();

    sealed class Slot(IDeck deck) { public readonly IDeck Deck = deck; public Track? Track; }
    /// 哪些程式在放、Windows 覺得哪個是主要的。測試時換成假的。
    readonly Func<(IDeck[] Decks, string Main)>? list; GlobalSystemMediaTransportControlsSessionManager? mgr;
    List<Slot> slots = []; Slot? active; string pinned = "", main = "";
    // Windows 的通知會從好幾條執行緒同時進來。全部排隊、一次做一件，才不會一個在換來源、另一個還在用舊的
    readonly SemaphoreSlim gate = new(1, 1); int rebuild;
    (Slot? Slot, TimeSpan To, DateTimeOffset At) jumped;

    public MediaService() { Songs.Changed += (d, n) => _ = Update(d, n); Songs.Came += () => _ = Rebuild(); }
    internal MediaService(Func<(IDeck[], string)> fake) : this() => list = fake;

    public async Task Start()
    {
        try
        {
            if (list == null)
            {
                mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                mgr.CurrentSessionChanged += (_, _) => _ = Rebuild(); mgr.SessionsChanged += (_, _) => _ = Rebuild();
            }
            await Rebuild();
        }
        catch (Exception e) { Log.Write("媒體控制", e); }
    }

    (IDeck[] Decks, string Main) Look()
    {
        if (list != null) return list(); if (mgr is not { } m) return ([], "");
        string first = ""; try { first = m.GetCurrentSession()?.SourceAppUserModelId ?? ""; } catch (Exception e) { Log.Write("目前的播放來源", e); }
        var o = new List<IDeck>(); foreach (var s in m.GetSessions()) try { var d = new AppDeck(s); if (!SongPlayer.IsMine(d.Id)) o.Add(d); } catch (Exception e) { Log.Write("讀取播放來源", e); } // 有的程式剛好在這時候關掉
        return ([.. o], first);
    }

    /// 有程式開始或結束播放：重新列一次。連續來很多次時只做最後一次。
    internal async Task Rebuild()
    {
        int me = Interlocked.Increment(ref rebuild); await gate.WaitAsync();
        try
        {
            if (me != Volatile.Read(ref rebuild)) return;
            var (decks, first) = await Task.Run(Look); main = first; var old = slots; var now = new List<Slot>();
            if (Songs.Loaded) now.Add(old.FirstOrDefault(s => s.Deck == Songs) ?? new(Songs));
            foreach (var d in decks) { d.Changed += OnDeck; now.Add(new(d) { Track = old.FirstOrDefault(s => s.Deck != Songs && s.Deck.Id == d.Id)?.Track }); }
            slots = now; foreach (var s in old) if (!now.Contains(s) && s.Deck != Songs) { s.Deck.Changed -= OnDeck; s.Deck.Close(); }
            foreach (var s in now) await Read(s, true); Publish();
        }
        catch (Exception e) { Log.Write("切換播放來源", e); }
        finally { gate.Release(); }
    }
    void OnDeck(IDeck d, bool names) => _ = Update(d, names);

    async Task Update(IDeck d, bool names)
    {
        await gate.WaitAsync();
        try { if (slots.FirstOrDefault(s => s.Deck == d) is not { } s) return; await Read(s, names); Publish(); }
        catch (Exception e) { Log.Write("讀取歌曲", e); }
        finally { gate.Release(); }
    }

    async Task Read(Slot s, bool names)
    {
        Track? t; try { t = await s.Deck.Read(s.Track, names || s.Track == null); } catch (Exception e) { Log.Write("讀取歌曲", e); t = null; } // 一個程式出問題，不要連累其他的
        // 剛跳過去的時候，程式可能還會回報一次舊位置，先不要理它，進度條才不會彈回去
        if (t != null && jumped.Slot == s && t.Title == s.Track?.Title && DateTimeOffset.Now - jumped.At is var ago && ago < TimeSpan.FromSeconds(1.5) && (t.Now - jumped.To - ago).Duration() > TimeSpan.FromSeconds(3)) t = t with { Position = jumped.To, At = jumped.At };
        s.Track = t;
    }

    void Publish()
    {
        var live = slots.Where(s => s.Track != null).ToList(); if (pinned != "" && live.All(s => s.Deck.Id != pinned)) pinned = "";
        // 自己選的 → 正在出聲的（Windows 認定的那個優先）→ 都停著就維持原本的，按播放才會接著放剛剛那個 → Windows 認定的
        var next = live.FirstOrDefault(s => s.Deck.Id == pinned) ?? live.FirstOrDefault(s => s.Track!.Playing && s.Deck.Id == main) ?? live.FirstOrDefault(s => s == active && s.Track!.Playing) ?? live.FirstOrDefault(s => s.Track!.Playing) ?? live.FirstOrDefault(s => s == active || active != null && s.Deck.Id == active.Deck.Id) ?? live.FirstOrDefault(s => s.Deck.Id == main) ?? live.FirstOrDefault();
        var was = Current; active = next; Current = next?.Track; Sources = [.. live.Select(s => new Source(s.Deck.Id, s.Deck.Name, s.Track!.Title, s.Track.Playing, s == next))];
        Changed?.Invoke(Current != null && was?.Title != Current.Title);
    }

    /// 改成控制這個來源。它關掉之後會自動回到正在出聲的那個。
    public async Task Pick(string id) { await gate.WaitAsync(); try { pinned = id; Publish(); } finally { gate.Release(); } }

    async Task<bool> Do(Func<IDeck, Task<bool>> f) { try { return active is { } s && await f(s.Deck); } catch (Exception e) { Log.Write("播放控制", e); return false; } }
    public Task Toggle() => Do(d => d.Toggle());
    public Task Next() { jumped = default; return Do(d => d.Next()); }
    public Task Previous() { jumped = default; return Do(d => d.Previous()); }

    /// 跳到這首歌的某個時間。先照使用者按的顯示，程式不接受的話再改回來。
    public async Task<bool> Seek(TimeSpan to)
    {
        if (active is not { Track: { CanSeek: true } t } s) return false; to = to < TimeSpan.Zero ? TimeSpan.Zero : to > t.Length ? t.Length : to;
        jumped = (s, to, DateTimeOffset.Now); Current = s.Track = t with { Position = to, At = jumped.At }; bool ok = await Do(d => d.Seek(to));
        if (!ok) jumped = default; _ = Task.Run(async () => { await Task.Delay(ok ? 1700 : 0); await Update(s.Deck, false); }); return ok;
    }

    /// 放本機的歌。其他正在出聲的先暫停，才不會兩邊一起放。
    public async Task PlaySongs(IReadOnlyList<string> files, int at)
    {
        await Hush(); pinned = ""; await Songs.Play(files, at);
    }
    public async Task Hush() { foreach (var s in slots.ToArray()) if (s.Deck != Songs && s.Track is { Playing: true }) try { await s.Deck.Pause(); } catch (Exception e) { Log.Write("暫停別的播放", e); } }
}

/// 別的程式的播放控制。
sealed class AppDeck : IDeck
{
    readonly GlobalSystemMediaTransportControlsSession s; public string Id { get; } public string Name { get; }
    public event Action<IDeck, bool>? Changed;
    public AppDeck(GlobalSystemMediaTransportControlsSession session)
    {
        s = session; Id = s.SourceAppUserModelId ?? ""; Name = NameOf(Id);
        s.MediaPropertiesChanged += OnNames; s.PlaybackInfoChanged += OnPlay; s.TimelinePropertiesChanged += OnTime;
    }
    void OnNames(object a, object b) => Changed?.Invoke(this, true); void OnPlay(object a, object b) => Changed?.Invoke(this, false); void OnTime(object a, object b) => Changed?.Invoke(this, false);
    public void Close() { try { s.MediaPropertiesChanged -= OnNames; s.PlaybackInfoChanged -= OnPlay; s.TimelinePropertiesChanged -= OnTime; } catch (Exception e) { Log.Write("放掉播放來源", e); } } // 程式已經關掉時，取消訂閱會出錯

    public async Task<Track?> Read(Track? old, bool names)
    {
        var line = s.GetTimelineProperties(); var info = s.GetPlaybackInfo(); string title = old?.Title ?? "", artist = old?.Artist ?? ""; var cover = old?.Cover;
        if (names || old == null) { var p = await s.TryGetMediaPropertiesAsync(); title = p?.Title ?? ""; artist = p?.Artist ?? ""; cover = p?.Thumbnail is { } th ? await ReadAll(th) : null; }
        if (title == "") return null; var from = line?.StartTime ?? default; var length = (line?.EndTime ?? default) - from;
        return new(title, artist, info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing, cover, (line?.Position ?? default) - from, length, line == null || line.LastUpdatedTime.Year < 2000 ? DateTimeOffset.Now : line.LastUpdatedTime,
            length > TimeSpan.Zero && info?.Controls?.IsPlaybackPositionEnabled == true, info?.PlaybackRate is > 0 and var r ? r : 1);
    }
    internal static async Task<byte[]?> ReadAll(IRandomAccessStreamReference r)
    {
        try
        {
            using var st = await r.OpenReadAsync(); if (st.Size == 0 || st.Size > 8_000_000) return null;
            using var rd = new DataReader(st); await rd.LoadAsync((uint)st.Size); var b = new byte[st.Size]; rd.ReadBytes(b); return b;
        }
        catch { return null; }
    }

    public Task<bool> Toggle() => s.TryTogglePlayPauseAsync().AsTask();
    public Task<bool> Pause() => s.TryPauseAsync().AsTask();
    public Task<bool> Next() => s.TrySkipNextAsync().AsTask();
    public Task<bool> Previous() => s.TrySkipPreviousAsync().AsTask();
    public Task<bool> Seek(TimeSpan to) => s.TryChangePlaybackPositionAsync(((s.GetTimelineProperties()?.StartTime ?? default) + to).Ticks).AsTask();

    /// 把 Windows 內部的代號換成看得懂的名字。
    internal static string NameOf(string id)
    {
        (string Key, string Name)[] known = [("youtube-music", "YouTube Music"), ("youtubemusic", "YouTube Music"), ("msedge", "Edge"), ("chrome", "Chrome"), ("308046B0AF4A39CB", "Firefox"), ("firefox", "Firefox"), ("brave", "Brave"), ("opera", "Opera"), ("vivaldi", "Vivaldi"), ("spotify", "Spotify"), ("applemusic", "Apple Music"), ("itunes", "iTunes"), ("ZuneMusic", "媒體播放器"), ("ZuneVideo", "電影與電視"), ("vlc", "VLC"), ("potplayer", "PotPlayer"), ("foobar", "foobar2000"), ("kkbox", "KKBOX"), ("youtube", "YouTube"), ("cloudmusic", "網易雲音樂"), ("qqmusic", "QQ 音樂"), ("bilibili", "哔哩哔哩"), ("discord", "Discord"), ("tidal", "TIDAL")];
        foreach (var (k, n) in known) if (id.Contains(k, StringComparison.OrdinalIgnoreCase)) return n;
        if (id.Contains('!')) try { if (Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(id)?.DisplayInfo.DisplayName is { Length: > 0 } n) return n; } catch { }
        var s = id[(id.LastIndexOf('\\') + 1)..]; if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4]; int cut = s.IndexOf('!'); if (cut > 0) s = s[..cut]; cut = s.IndexOf('_'); if (cut > 0) s = s[..cut]; return s == "" ? "其他程式" : s;
    }
}
