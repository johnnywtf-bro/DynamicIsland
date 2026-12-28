using System.IO.Enumeration;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace DynamicIsland.Services;

/// 存起來的網頁歌曲。
public sealed class WebSong { public string Name { get; set; } = ""; public string Url { get; set; } = ""; }
public sealed record Song(string Path, string Name, string Folder);

/// 動態島自己放本機的歌，不用另外開播放器。鍵盤上的播放鍵也能控制。
public sealed class SongPlayer : IDeck
{
    public string Id => "DynamicIsland.songs";
    public string Name => "本機";
    public static bool IsMine(string id) => id.Contains("DynamicIsland", StringComparison.OrdinalIgnoreCase);
    public event Action<IDeck, bool>? Changed;
    /// 開始有歌可以控制，或全部收掉了。
    public event Action? Came;
    /// 這首放不出來。
    public event Action<string>? Failed;
    public bool Loaded { get; private set; }
    public string Path { get; private set; } = "";
    /// 測試時不出聲、不讓 Windows 的播放控制看到。
    internal static bool Silent = false, Hidden = false; internal int Waiting => list.Length;

    MediaPlayer? p; string[] list = []; int at, turn, bad; string title = "", artist = ""; byte[]? cover; bool ended; readonly object gate = new();

    MediaPlayer Player()
    {
        lock (gate)
        {
            if (p != null) return p; var m = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Media, IsMuted = Silent };
            var c = m.CommandManager; c.NextBehavior.EnablingRule = c.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
            c.IsEnabled = !Hidden; c.NextReceived += (x, e) => { e.Handled = true; _ = Next(); }; c.PreviousReceived += (x, e) => { e.Handled = true; _ = Previous(); };
            m.MediaEnded += (x, y) => { int me = turn; _ = Task.Run(() => Ended(me)); }; m.MediaFailed += (x, e) => { int me = turn; _ = Task.Run(() => me == turn ? Broken(e.ErrorMessage) : Task.CompletedTask); }; m.MediaOpened += (x, y) => { bad = 0; Tell(false); };
            m.PlaybackSession.PlaybackStateChanged += (s, _) => { Tell(false); Doze(); }; m.PlaybackSession.SeekCompleted += (_, _) => Tell(false); return p = m;
        }
    }
    void Tell(bool names) => Changed?.Invoke(this, names);

    public Task Play(IReadOnlyList<string> files, int from) { if (files.Count == 0) return Task.CompletedTask; list = [.. files]; bad = 0; return Go(Math.Clamp(from, 0, files.Count - 1)); }

    async Task Go(int i)
    {
        int me = Interlocked.Increment(ref turn); at = i; var file = list[i]; ended = false;
        try
        {
            var f = await StorageFile.GetFileFromPathAsync(file); if (me != turn) return; string name = System.IO.Path.GetFileNameWithoutExtension(file), by = ""; byte[]? pic = null;
            try { var tag = await f.Properties.GetMusicPropertiesAsync(); if (tag.Title.Trim() != "") name = tag.Title.Trim(); by = tag.Artist.Trim(); } catch (Exception e) { Log.Write("讀取歌曲資料", e); }
            try { using var th = await f.GetThumbnailAsync(ThumbnailMode.MusicView, 300); if (th is { Type: ThumbnailType.Image, Size: > 0 and < 8_000_000 }) { using var rd = new DataReader(th); await rd.LoadAsync((uint)th.Size); pic = new byte[th.Size]; rd.ReadBytes(pic); } } catch (Exception e) { Log.Write("讀取封面", e); }
            if (me != turn) return; // 已經又點了別首
            var item = new MediaPlaybackItem(MediaSource.CreateFromStorageFile(f)); var show = item.GetDisplayProperties(); show.Type = Windows.Media.MediaPlaybackType.Music; show.MusicProperties.Title = name; show.MusicProperties.Artist = by; if (pic != null) show.Thumbnail = await Ram(pic); item.ApplyDisplayProperties(show);
            if (me != turn) return; (Path, title, artist, cover) = (file, name, by, pic); bool first = !Loaded; Loaded = true; var m = Player(); m.Source = item; m.Play(); if (first) Came?.Invoke(); else Tell(true);
        }
        catch (Exception e) when (me == turn) { Log.Write("放本機歌曲", e); await Broken(System.IO.Path.GetFileName(file) + " " + e.Message); }
        catch (Exception e) { Log.Write("放本機歌曲", e); }
    }
    static async Task<RandomAccessStreamReference> Ram(byte[] b) { var m = new InMemoryRandomAccessStream(); using var w = new DataWriter(m.GetOutputStreamAt(0)); w.WriteBytes(b); await w.StoreAsync(); return RandomAccessStreamReference.CreateFromStream(m); }

    async Task Ended(int me) { if (me != turn) return; if (at + 1 < list.Length) await Go(at + 1); else { ended = true; Tell(false); } }
    /// 壞掉的檔案跳過去放下一首；連續五首都不行就停下來，不要一直試。
    async Task Broken(string why)
    {
        Failed?.Invoke(System.IO.Path.GetFileNameWithoutExtension(list.ElementAtOrDefault(at) ?? "")); if (++bad < 5 && at + 1 < list.Length) await Go(at + 1); else Stop();
    }

    public Task<Track?> Read(Track? old, bool names)
    {
        if (!Loaded || p is not { } m) return Task.FromResult<Track?>(null); var s = m.PlaybackSession;
        return Task.FromResult<Track?>(new(title, artist, !ended && s.PlaybackState is MediaPlaybackState.Playing or MediaPlaybackState.Buffering or MediaPlaybackState.Opening, cover, ended ? s.NaturalDuration : s.Position, s.NaturalDuration, DateTimeOffset.Now, s.CanSeek && s.NaturalDuration > TimeSpan.Zero));
    }
    public async Task<bool> Toggle() { if (p is not { } m) return false; var s = m.PlaybackSession; bool on = s.PlaybackState == MediaPlaybackState.Playing; if (ended || !on && s.NaturalDuration > TimeSpan.Zero && s.Position >= s.NaturalDuration - TimeSpan.FromSeconds(.2)) { await Go(at); return true; } if (on) m.Pause(); else m.Play(); return true; }
    public Task<bool> Pause() { p?.Pause(); return Task.FromResult(p != null); }
    public async Task<bool> Next() { if (at + 1 >= list.Length) return false; await Go(at + 1); return true; }
    /// 放超過三秒先回到開頭，再按一次才是上一首。
    public async Task<bool> Previous() { if (p is not { } m) return false; if (m.PlaybackSession.Position > TimeSpan.FromSeconds(3) || at == 0) { m.PlaybackSession.Position = TimeSpan.Zero; Tell(false); } else await Go(at - 1); return true; }
    public async Task<bool> Seek(TimeSpan to) { if (p is not { } m) return false; if (ended) { await Go(at); } m.PlaybackSession.Position = to; return true; }

    /// 暫停很久就整個收掉，不要一直佔著喇叭和記憶體。
    int nap; void Doze() { int me = Interlocked.Increment(ref nap); if (p?.PlaybackSession.PlaybackState == MediaPlaybackState.Playing) return; _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromMinutes(10)); if (me == nap) Stop(); }); }
    public void Stop() { MediaPlayer? m; lock (gate) { m = p; p = null; } Interlocked.Increment(ref turn); Interlocked.Increment(ref nap); bool had = Loaded; Loaded = false; Path = ""; cover = null; m?.Dispose(); if (had) Came?.Invoke(); }
    public void Close() => Stop();
}

/// 找得到哪些歌：本機資料夾裡的，和自己存的網頁。
public static partial class SongBook
{
    static readonly HashSet<string> Kinds = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".m4a", ".flac", ".wav", ".wma", ".aac", ".ogg", ".opus" }; const int Most = 20000; const string NoName = "（沒有名字的歌）";
    /// 沒有自己選過資料夾時，找「音樂」和「下載」。
    public static List<string> Folders(Settings cfg) => cfg.SongFolders.Count > 0 ? cfg.SongFolders : [.. new[] { Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), DownloadService.Folder() }.Where(d => d != "" && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// 只看檔名，不打開檔案，幾千首也很快；放在雲端還沒下載的也不會因此被抓下來。
    public static List<Song> Scan(IEnumerable<string> folders, CancellationToken ct = default)
    {
        var o = new List<Song>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var opt = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 8 };
        foreach (var root in folders.Where(Directory.Exists))
            try
            {
                foreach (var f in new FileSystemEnumerable<string>(root, (ref FileSystemEntry e) => e.ToFullPath(), opt) { ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && Kinds.Contains(System.IO.Path.GetExtension(e.FileName).ToString()) })
                { if (ct.IsCancellationRequested || o.Count >= Most) return o; if (seen.Add(f)) o.Add(new(f, System.IO.Path.GetFileNameWithoutExtension(f).Trim() is { Length: > 0 } n ? n : NoName, System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(f)) ?? "")); }
            }
            catch (Exception e) { Log.Write("找歌", e); }
        o.Sort((a, b) => a.Name == NoName || b.Name == NoName ? (a.Name == NoName).CompareTo(b.Name == NoName) : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase)); return o;
    }
    /// 歌名或資料夾名稱符合就算，歌名符合的排前面。
    public static List<Song> Find(IEnumerable<Song> all, string q) => q.Trim() == "" ? [.. all] : [.. all.Select(s => (S: s, N: Math.Max(SearchService.Score(q, s.Name), SearchService.Score(q, s.Folder + " " + s.Name) * .7))).Where(x => x.N > 0).OrderByDescending(x => x.N).Select(x => x.S)];

    // ───────── 網頁 ─────────
    public static readonly (string Name, string Url)[] Sites = [("YouTube", "https://www.youtube.com/results?search_query="), ("YouTube Music", "https://music.youtube.com/search?q="), ("Spotify", "https://open.spotify.com/search/")];
    static readonly HttpClient web = Client();
    static HttpClient Client() { var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(8) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)"); h.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue("zh-TW")); return h; }
    /// 問那個網頁自己叫什麼名字。問不到就用網址。
    public static async Task<string> NameOf(string url)
    {
        var u = new Uri(url); var plain = u.Host.Replace("www.", "") + (u.AbsolutePath.Length > 1 ? u.AbsolutePath : "");
        try
        {
            if (Regex.IsMatch(u.Host, @"(^|\.)(youtube\.com|youtu\.be)$", RegexOptions.IgnoreCase)) // YouTube 的網頁很大，它有專門問名字的地方
            { using var d = JsonDocument.Parse(await web.GetStringAsync("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString(url.Replace("//music.youtube.com", "//www.youtube.com")))); if (d.RootElement.TryGetProperty("title", out var t) && Neat(t.GetString() ?? "") is { Length: > 0 } n) return n; return plain; }
            using var r = await web.GetAsync(url, HttpCompletionOption.ResponseHeadersRead); if (!r.IsSuccessStatusCode || r.Content.Headers.ContentType?.MediaType?.Contains("html") != true) return plain;
            using var s = await r.Content.ReadAsStreamAsync(); using var stop = new CancellationTokenSource(8000); var b = new byte[300_000]; int got = 0; while (got < b.Length && await s.ReadAsync(b.AsMemory(got), stop.Token) is > 0 and var n) got += n;
            return Title(Encoding.UTF8.GetString(b, 0, got)) is { Length: > 0 } name ? name : plain;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidOperationException) { Log.Write("讀網頁名稱", e); return plain; }
    }
    internal static string Title(string html)
    {
        var m = OgTitle().Match(html); var t = m.Success ? m.Groups[1].Value : PlainTitle().Match(html).Groups[1].Value; return Neat(System.Net.WebUtility.HtmlDecode(t));
    }
    static string Neat(string s) { s = Regex.Replace(s, @"\s+", " ").Trim(); return s.Length > 120 ? s[..120] : s; }
    [GeneratedRegex("<meta[^>]+property=[\"']og:title[\"'][^>]+content=\"([^\"]*)\"", RegexOptions.IgnoreCase)] private static partial Regex OgTitle();
    [GeneratedRegex("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex PlainTitle();
}
