using System.Runtime.InteropServices;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace DynamicIsland.Services;

/// 提醒的聲音。內建的是程式算出來的，不用帶音檔；自己的音效會轉成一小段存起來。
public static class Sounds
{
    public static readonly (string Id, string Name)[] Ready = [("", "沒有聲音"), ("ding", "叮"), ("dingdong", "叮咚"), ("drop", "水滴"), ("up", "往上三聲"), ("wood", "敲木頭"), ("soft", "柔和"), ("game", "遊戲過關"), ("alarm", "警報"), ("win", "Windows 預設")];
    public static readonly (string Key, string Name, string Icon)[] Kinds = [("Timer", "計時結束", "\uE916"), ("Remind", "提醒時間到", "\uE823"), ("Warn", "警告（太燙、沒電、血量低）", "\uE7BA"), ("Notice", "Windows 通知", "\uEA8F"), ("Download", "下載完成", "\uE896"), ("Net", "網路斷線和恢復", "\uE774"), ("Blue", "藍牙連線和斷線", "\uE702")];
    const int Rate = 44100; const double Longest = 10; const string Mine = "my:";
    static string Dir => Settings.ReadOnly ? Path.Combine(Path.GetTempPath(), "DynamicIsland", "test-sounds") : Path.Combine(Settings.Dir, "sounds");
    static string At(string name) => Path.Combine(Dir, name + ".wav");
    static bool Safe(string name) => name.Length is > 0 and <= 40 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.Trim('.', ' ') == name;

    public static List<(string Id, string Name)> Own() { try { return Directory.Exists(Dir) ? [.. Directory.GetFiles(Dir, "*.wav").Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.CurrentCulture).Select(n => (Mine + n, n))] : []; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; } }
    public static string NameOf(string id) => Ready.FirstOrDefault(x => x.Id == id).Name ?? (id.StartsWith(Mine) ? id[Mine.Length..] + (Exists(id) ? "" : "（不見了）") : "沒有聲音");
    static bool Exists(string id) => id.StartsWith(Mine) && Safe(id[Mine.Length..]) && File.Exists(At(id[Mine.Length..]));
    public static void Remove(string id) { if (Exists(id)) File.Delete(At(id[Mine.Length..])); }

    // ───────── 播放 ─────────
    [DllImport("winmm", CharSet = CharSet.Unicode)] static extern bool PlaySound(IntPtr data, IntPtr mod, uint flags);
    public static void Play(string id, double volume) => _ = Task.Run(() =>
    {
        try
        {
            if (id == "") return; if (id == "win" || Load(id) is not { } wav) { if (id == "win" || id.StartsWith(Mine)) System.Media.SystemSounds.Exclamation.Play(); return; } // 自己的檔案不見了也要有聲音，提醒才不會漏掉
            Out(Scale(wav, volume));
        }
        catch (Exception e) { Log.Write("播放聲音", e); }
    });
    /// 播完才回來，這段時間記憶體不能被搬走。下一個聲音會直接接手。
    public static bool Out(byte[] wav) { var pin = GCHandle.Alloc(wav, GCHandleType.Pinned); try { return PlaySound(pin.AddrOfPinnedObject(), 0, 0x4 | 0x2); } finally { pin.Free(); } }
    public static byte[]? Load(string id) => id.StartsWith(Mine) ? Exists(id) ? File.ReadAllBytes(At(id[Mine.Length..])) : null : Make(id) is { } s ? Wav(s, 1) : null;
    /// 只改聲音資料那一段，檔頭不動。
    public static byte[] Scale(byte[] wav, double volume)
    {
        var o = (byte[])wav.Clone(); double k = Math.Pow(Math.Clamp(volume, 0, 100) / 100, 1.6); var (_, at, n) = Chunk(o); if (at == 0) return o; // 耳朵聽起來才會是平均變大
        for (int i = at; i + 1 < at + n; i += 2) BitConverter.TryWriteBytes(o.AsSpan(i), (short)(BitConverter.ToInt16(o, i) * k)); return o;
    }

    // ───────── 內建的聲音 ─────────
    static short[]? Make(string id)
    {
        (double At, double Hz, double Long, double Loud, int Shape)[]? notes = id switch
        {
            "ding" => [(0, 1318.5, .9, .5, 0)], "dingdong" => [(0, 987.8, .7, .45, 0), (.28, 784, 1.0, .45, 0)], "drop" => [(0, 700, .16, .55, 2), (.13, 1100, .2, .4, 2)], "up" => [(0, 784, .35, .38, 0), (.12, 987.8, .35, .38, 0), (.24, 1318.5, .8, .42, 0)],
            "wood" => [(0, 520, .09, .7, 1), (.16, 520, .09, .7, 1)], "soft" => [(0, 440, 1.5, .3, 3), (0, 659.3, 1.5, .22, 3)], "game" => [(0, 523.3, .11, .22, 4), (.1, 659.3, .11, .22, 4), (.2, 784, .11, .22, 4), (.3, 1046.5, .35, .24, 4)], "alarm" => [(0, 880, .16, .3, 4), (.2, 660, .16, .3, 4), (.4, 880, .16, .3, 4), (.6, 660, .16, .3, 4)], _ => null
        };
        if (notes == null) return null; var o = new double[(int)((notes.Max(n => n.At + n.Long) + .05) * Rate)];
        foreach (var (start, hz, dur, loud, shape) in notes)
        {
            int from = (int)(start * Rate), n = (int)(dur * Rate); double phase = 0;
            for (int i = 0; i < n && from + i < o.Length; i++)
            {
                double t = (double)i / Rate, p = t / dur, f = shape == 2 ? hz * (1 + p * .9) : hz; phase += 2 * Math.PI * f / Rate; double end = Math.Min(1, (n - i) / (Rate * .006)), on = Math.Min(1, t / (shape == 3 ? .08 : .003));
                double wave = shape switch { 1 => Math.Sin(phase) + .4 * Math.Sin(phase * 2.7), 3 => Math.Sin(phase), 4 => Math.Tanh(3 * Math.Sin(phase)), _ => Math.Sin(phase) + .22 * Math.Sin(phase * 2) + .08 * Math.Sin(phase * 3.01) }, fade = shape == 4 ? 1 : Math.Exp(-p * (shape == 3 ? 3 : 5));
                o[from + i] += wave * fade * on * end * loud;
            }
        }
        return [.. o.Select(v => (short)(Math.Clamp(v, -1, 1) * 32000))];
    }

    // ───────── 自己的音效 ─────────
    /// 任何 Windows 放得出來的聲音檔都可以。太長的只留前十秒，結尾慢慢變小聲。回傳可以拿去用的編號。
    public static async Task<string> Add(string file)
    {
        var name = string.Concat(Path.GetFileNameWithoutExtension(file).Split(Path.GetInvalidFileNameChars())).Trim('.', ' '); if (name.Length > 30) name = name[..30].Trim('.', ' '); if (name == "") name = "音效";
        var tmp = Path.Combine(Path.GetTempPath(), "DynamicIsland"); Directory.CreateDirectory(tmp); var raw = Guid.NewGuid().ToString("N") + ".wav";
        try
        {
            var from = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(file)); var folder = await StorageFolder.GetFolderFromPathAsync(tmp); var to = await folder.CreateFileAsync(raw); var t = new MediaTranscoder { AlwaysReencode = true };
            var length = (await from.Properties.GetMusicPropertiesAsync()).Duration; if (length.TotalSeconds > Longest + 1) t.TrimStopTime = TimeSpan.FromSeconds(Longest);
            var how = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High); how.Audio = AudioEncodingProperties.CreatePcm(Rate, 2, 16); var go = await t.PrepareFileTranscodeAsync(from, to, how); if (!go.CanTranscode) throw new FileToolException("這個檔案不是聲音，或格式不支援"); await go.TranscodeAsync();
            var b = await File.ReadAllBytesAsync(Path.Combine(tmp, raw)); var (ch, at, n) = Chunk(b); if (at == 0 || n < Rate / 20) throw new FileToolException("這個檔案裡沒有聲音");
            int count = Math.Min(n / 2, (int)(Longest * Rate) * ch) / ch * ch; var s = new short[count]; Buffer.BlockCopy(b, at, s, 0, count * 2); int tail = Math.Min(count, Rate / 3 * ch); if (n / 2 >= (int)(Longest * Rate) * ch) for (int i = 0; i < tail; i++) s[count - tail + i] = (short)(s[count - tail + i] * (1 - (double)i / tail));
            Directory.CreateDirectory(Dir); var free = name; for (int i = 2; File.Exists(At(free)); i++) free = $"{name} {i}"; await File.WriteAllBytesAsync(At(free), Wav(s, ch)); return Mine + free;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("加入音效", e); throw new FileToolException("這個檔案打不開，或存不進去"); }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException) { Log.Write("加入音效", e); throw new FileToolException("這個檔案不是聲音，或格式不支援"); }
        finally { try { File.Delete(Path.Combine(tmp, raw)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }
    static byte[] Wav(short[] s, int channels)
    {
        var m = new MemoryStream(44 + s.Length * 2); using var w = new BinaryWriter(m); w.Write("RIFF"u8); w.Write(36 + s.Length * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(Rate); w.Write(Rate * 2 * channels); w.Write((short)(2 * channels)); w.Write((short)16); w.Write("data"u8); w.Write(s.Length * 2); foreach (var v in s) w.Write(v); w.Flush(); return m.ToArray();
    }
    /// 幾個聲道、聲音資料從哪裡開始、有多長。看不懂時開始的位置是 0。
    public static (int Channels, int At, int Length) Chunk(byte[] b)
    {
        int ch = 1; if (b.Length < 44 || !b.AsSpan(0, 4).SequenceEqual("RIFF"u8)) return (1, 0, 0);
        for (long i = 12; i + 8 <= b.Length;) { int p = (int)i, size = BitConverter.ToInt32(b, p + 4); if (size < 0) size = b.Length; if (b.AsSpan(p, 4).SequenceEqual("fmt "u8) && p + 12 <= b.Length) ch = Math.Clamp((int)BitConverter.ToInt16(b, p + 10), 1, 8); else if (b.AsSpan(p, 4).SequenceEqual("data"u8)) return (ch, p + 8, Math.Min(size, b.Length - p - 8)); i += 8 + (long)size + (size & 1); }
        return (ch, 0, 0);
    }
}
