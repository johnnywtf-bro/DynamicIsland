using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;

namespace DynamicIsland.Services;

public sealed record RecordPlan(Int32Rect Area, bool Gif, int Fps, bool Sound, bool Mic, string Folder);

/// 錄主螢幕。影片用 Windows 內建的擷取和 H.264 編碼（交給顯示卡做），GIF 自己編。不需要安裝別的東西。
public sealed class Recorder
{
    public bool Running { get; private set; }
    public bool Saving { get; private set; }
    public bool Preparing => Running && !Saving && !clock.IsRunning;
    public TimeSpan Elapsed => Running ? clock.Elapsed : TimeSpan.Zero;
    public event Action? Changed;
    /// 第二個是要告訴使用者的事（沒錄到麥克風、自動停止的原因）；檔案是 null 代表失敗。
    public event Action<string?, string>? Done;
    public const int GifSeconds = 60;

    Stopwatch clock = new(); volatile bool stop; Task work = Task.CompletedTask; string why = "";

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) is { Length: > 0 } v ? v : Path.GetTempPath(), "動態島錄影");

    /// 不能開始時回傳原因。
    public string? Start(RecordPlan p)
    {
        if (Running || Saving) return "上一段還沒存好，等一下再錄";
        if (!p.Gif && !GraphicsCaptureSession.IsSupported()) return "這台電腦的 Windows 不支援錄影，可以改錄 GIF";
        string file; try { Directory.CreateDirectory(p.Folder); file = Path.Combine(p.Folder, $"錄影 {DateTime.Now:yyyy-MM-dd HH-mm-ss}{(p.Gif ? ".gif" : ".mp4")}"); } catch (Exception e) { return "存檔的資料夾不能用：" + e.Message; }
        if (Free(p.Folder) < 1_000_000_000) return "硬碟剩不到 1 GB，先清出一點空間再錄";
        stop = false; why = ""; Running = true; clock = new(); Changed?.Invoke();
        work = Task.Run(async () =>
        {
            string? bad = null;
            try { if (p.Gif) Gif(p, file); else await new Video(this, p, file).Run(); if (new FileInfo(file) is not { Exists: true, Length: > 100 }) bad = "沒有錄到畫面"; }
            catch (Exception e) { Log.Write("錄影", e); bad = "錄影失敗：" + e.Message; }
            Running = Saving = false; clock.Stop(); if (bad != null) try { File.Delete(file); } catch { }
            Changed?.Invoke(); Done?.Invoke(bad == null ? file : null, bad ?? why);
        });
        return null;
    }
    public void Stop() { if (!Running || stop) return; stop = true; Saving = true; Changed?.Invoke(); }
    /// 程式要關了：停下來並等檔案寫完，不然影片會打不開。
    public void Finish() { if (work.IsCompleted) return; Stop(); try { work.Wait(8000); } catch { } }

    static long Free(string folder) { try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; } catch { return long.MaxValue; } }
    int checks; bool Full(string folder) { if (++checks % 100 != 0 || Free(folder) > 400_000_000) return false; why = "硬碟快滿了，先幫你停下來"; Stop(); return true; }

    // ───────── GIF ─────────
    void Gif(RecordPlan p, string file)
    {
        var a = p.Area; double k = Math.Min(1, 720.0 / Math.Max(a.Width, a.Height)); int w = Math.Max(2, (int)(a.Width * k)), h = Math.Max(2, (int)(a.Height * k));
        using var gif = new GifWriter(new BufferedStream(File.Create(file), 1 << 16), w, h); clock.Start(); long shownCs = 0;
        for (long n = 0; ; n++)
        {
            var px = Native.Capture(a.X, a.Y, a.Width, a.Height, true); if (px != null) { px = Shrink(px, a.Width, a.Height, w, h); long due = clock.ElapsedMilliseconds / 10 + 10; gif.Add(px, (int)(due - shownCs)); shownCs = due; }
            if (stop) return; if (clock.Elapsed.TotalSeconds >= GifSeconds) { why = $"GIF 最長 {GifSeconds} 秒，已經自動停止"; Stop(); return; } if (Full(p.Folder)) return;
            n = Math.Max(n, clock.ElapsedMilliseconds / 100 - 1); long wait = (n + 1) * 100 - clock.ElapsedMilliseconds; if (wait > 0) Thread.Sleep((int)wait);
        }
    }
    /// 縮小時把蓋到的點平均，字才不會斷掉。
    internal static int[] Shrink(int[] s, int sw, int sh, int w, int h)
    {
        for (int i = 0; i < s.Length; i++) s[i] &= 0xFFFFFF; if (w == sw && h == sh) return s; var o = new int[w * h];
        Parallel.For(0, h, y =>
        {
            int y0 = (int)((long)y * sh / h), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * sh / h));
            for (int x = 0; x < w; x++) { int x0 = (int)((long)x * sw / w), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * sw / w)), r = 0, g = 0, b = 0, n = 0; for (int j = y0; j < y1; j++) for (int i = x0; i < x1; i++) { int c = s[j * sw + i]; r += c >> 16; g += c >> 8 & 255; b += c & 255; n++; } o[y * w + x] = r / n << 16 | g / n << 8 | b / n; }
        }); return o;
    }

    // ───────── 影片 ─────────
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IItemInterop { IntPtr CreateForWindow(IntPtr h, in Guid iid); IntPtr CreateForMonitor(IntPtr m, in Guid iid); }
    [DllImport("d3d11")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, uint flags, IntPtr levels, uint n, uint sdk, out IntPtr dev, out int level, out IntPtr ctx);
    [DllImport("d3d11")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr o);
    [DllImport("d3d11")] static extern int CreateDirect3D11SurfaceFromDXGISurface(IntPtr dxgi, out IntPtr o);
    [StructLayout(LayoutKind.Sequential)] struct TexDesc { public uint W, H, Mips, Array, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public uint L, T, Front, R, B, Back; }

    sealed class Video(Recorder own, RecordPlan p, string file)
    {
        static readonly Guid Texture = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"), DxgiSurface = new("cafcb56c-6ac3-4889-bf47-9e23bbd260ec"), Multithread = new("9B7E4E00-342C-4106-A19F-4F2704F689F0"), Access = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), Session3 = new("F2CDD966-22AE-5EA1-9596-3A289344C3BE");
        IntPtr dev, ctx, latest; volatile bool have; readonly object gate = new(); readonly List<(IntPtr Tex, IDirect3DSurface Surface)> all = new(); readonly Queue<int> free = new();
        readonly int w = Math.Max(2, p.Area.Width / 2 * 2), h = Math.Max(2, p.Area.Height / 2 * 2); long frame = -1, heard; SoundTap? pc, mic; Direct3D11CaptureFramePool? pool; Windows.Graphics.SizeInt32 size;

        static IntPtr Ask(IntPtr o, Guid iid) => Marshal.QueryInterface(o, in iid, out var r) == 0 ? r : 0;
        static unsafe void** Vt(IntPtr o) => *(void***)o;

        public async Task Run()
        {
            GraphicsCaptureSession? session = null;
            try
            {
                // 沒有顯示卡（虛擬機、遠端桌面）就改用 CPU 畫
                if (D3D11CreateDevice(0, 1, 0, 0x820, 0, 0, 7, out dev, out _, out ctx) != 0 && D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out dev, out _, out ctx) != 0) Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 5, 0, 0x20, 0, 0, 7, out dev, out _, out ctx));
                var device = Open(); var item = Monitor0(); size = item.Size; latest = NewTexture();
                pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size); pool.FrameArrived += (s, _) => { try { Arrived(s, device); } catch (Exception e) { Log.Write("錄影畫面", e); } };
                session = pool.CreateCaptureSession(item); NoBorder(session); session.StartCapture();
                for (int i = 0; i < 300 && !have; i++) await Task.Delay(10); if (!have) throw new InvalidOperationException("抓不到螢幕畫面");
                if (p.Sound) pc = new(false, own.clock); if (p.Mic) mic = new(true, own.clock);
                await Encode();
                if (mic is { Error: not "" }) own.why = Add(own.why, "沒有錄到麥克風：" + mic.Error); if (pc is { Error: not "" }) own.why = Add(own.why, "沒有錄到電腦聲音：" + pc.Error);
            }
            finally
            {
                session?.Dispose(); pool?.Dispose(); pc?.Dispose(); mic?.Dispose();
                lock (gate) { have = false; foreach (var (t, s) in all) { s.Dispose(); Marshal.Release(t); } if (latest != 0) Marshal.Release(latest); latest = 0; if (ctx != 0) Marshal.Release(ctx); if (dev != 0) Marshal.Release(dev); ctx = dev = 0; }
            }
        }
        static string Add(string a, string b) => a == "" ? b : a + "。" + b;

        unsafe IDirect3DDevice Open()
        {
            var mt = Ask(ctx, Multithread); if (mt == 0) mt = Ask(dev, Multithread); if (mt != 0) { ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Vt(mt)[5])(mt, 1); Marshal.Release(mt); }
            var dxgi = Ask(dev, DxgiDevice); Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var o)); Marshal.Release(dxgi);
            var d = WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(o); Marshal.Release(o); return d;
        }
        static GraphicsCaptureItem Monitor0()
        {
            var iid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"); var ptr = GraphicsCaptureItem.As<IItemInterop>().CreateForMonitor(Native.MonitorFromPoint(default, 1), iid);
            var i = GraphicsCaptureItem.FromAbi(ptr); Marshal.Release(ptr); return i;
        }
        /// Windows 11 可以關掉錄影時螢幕邊緣的黃框，Windows 10 不行。
        static unsafe void NoBorder(GraphicsCaptureSession s) { var a = ((WinRT.IWinRTObject)s).NativeObject.ThisPtr; var x = Ask(a, Session3); if (x == 0) return; ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)Vt(x)[7])(x, 0); Marshal.Release(x); }

        unsafe IntPtr NewTexture()
        {
            var d = new TexDesc { W = (uint)w, H = (uint)h, Mips = 1, Array = 1, Format = 87, Samples = 1, Bind = 0x28 }; IntPtr t;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, TexDesc*, IntPtr, IntPtr*, int>)Vt(dev)[5])(dev, &d, 0, &t)); return t;
        }
        unsafe void Copy(IntPtr to, IntPtr from, Box* b) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, Box*, void>)Vt(ctx)[46])(ctx, to, 0, 0, 0, 0, from, 0, b);

        unsafe void Arrived(Direct3D11CaptureFramePool from, IDirect3DDevice device)
        {
            using var f = from.TryGetNextFrame(); if (f == null) return; var now = f.ContentSize;
            lock (gate)
            {
                if (latest == 0) return; int cw = Math.Min(now.Width, size.Width), ch = Math.Min(now.Height, size.Height);
                if (p.Area.X < cw && p.Area.Y < ch)
                {
                    var a = Ask(((WinRT.IWinRTObject)f.Surface).NativeObject.ThisPtr, Access); IntPtr tex; var iid = Texture; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Vt(a)[3])(a, &iid, &tex); Marshal.Release(a); Marshal.ThrowExceptionForHR(hr);
                    var b = new Box { L = (uint)p.Area.X, T = (uint)p.Area.Y, R = (uint)Math.Min(p.Area.X + w, cw), B = (uint)Math.Min(p.Area.Y + h, ch), Back = 1 }; Copy(latest, tex, &b); Marshal.Release(tex); have = true;
                }
            }
            if (now.Width != size.Width || now.Height != size.Height) { size = now; from.Recreate(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size); } // 遊戲改了解析度
        }

        async Task Encode()
        {
            var v = new VideoStreamDescriptor(VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)w, (uint)h)); v.EncodingProperties.FrameRate.Numerator = (uint)p.Fps; v.EncodingProperties.FrameRate.Denominator = 1;
            bool sound = pc != null || mic != null; var a = sound ? new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(SoundTap.Rate, 2, 16)) : null;
            var src = a == null ? new MediaStreamSource(v) : new MediaStreamSource(v, a); src.BufferTime = TimeSpan.Zero; src.CanSeek = false; src.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);
            src.SampleRequested += async (_, e) =>
            {
                var r = e.Request; var d = r.GetDeferral(); if (!own.clock.IsRunning) { own.clock.Start(); own.Changed?.Invoke(); } // 編碼器準備好了才開始計時，不然開頭會漏掉、聲音對不上
                try { if (r.StreamDescriptor is VideoStreamDescriptor) await Picture(r); else await Noise(r); } catch (Exception x) { Log.Write("錄影編碼", x); own.Stop(); } finally { d.Complete(); }
            };

            // H.264 最大寬度是 4096，超過就等比例縮小
            double k = Math.Min(1, Math.Min(4096.0 / w, 2304.0 / h)); uint ow = (uint)(w * k) / 2 * 2, oh = (uint)(h * k) / 2 * 2;
            var to = new MediaEncodingProfile { Container = new ContainerEncodingProperties { Subtype = MediaEncodingSubtypes.Mpeg4 }, Video = VideoEncodingProperties.CreateH264() };
            to.Video.Width = ow; to.Video.Height = oh; to.Video.FrameRate.Numerator = (uint)p.Fps; to.Video.FrameRate.Denominator = 1; to.Video.PixelAspectRatio.Numerator = to.Video.PixelAspectRatio.Denominator = 1; to.Video.Bitrate = (uint)Math.Clamp(ow * oh * (double)p.Fps * .13, 1_500_000, 40_000_000);
            to.Audio = sound ? AudioEncodingProperties.CreateAac(SoundTap.Rate, 2, 192000) : null;

            using var disk = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.Read); using var ras = disk.AsRandomAccessStream();
            var job = await new MediaTranscoder { HardwareAccelerationEnabled = true }.PrepareMediaStreamSourceTranscodeAsync(src, ras, to);
            if (!job.CanTranscode) throw new InvalidOperationException("Windows 沒辦法編碼影片（" + job.FailureReason + "）。如果是 Windows N 版，要先安裝「媒體功能套件」");
            await job.TranscodeAsync();
        }

        /// 固定的節奏交出畫面，畫面沒變就重複上一張；編碼跟不上時跳過幾張，聲音才不會越差越多。
        async Task Picture(MediaStreamSourceSampleRequest r)
        {
            frame = Math.Max(frame + 1, (long)(own.clock.Elapsed.TotalSeconds * p.Fps) - 1); var at = TimeSpan.FromSeconds((double)frame / p.Fps); var wait = at - own.clock.Elapsed; if (wait > TimeSpan.Zero) await Task.Delay(wait);
            if (own.stop || own.Full(p.Folder)) return; // 不給畫面＝結束
            int i; while (true) { lock (free) if (free.TryDequeue(out i)) break; else if (all.Count < 12) { var (t, s) = Wrap(); all.Add((t, s)); i = all.Count - 1; break; } await Task.Delay(3); if (own.stop) return; }
            Still(all[i].Tex);
            var m = MediaStreamSample.CreateFromDirect3D11Surface(all[i].Surface, at); m.Duration = TimeSpan.FromSeconds(1.0 / p.Fps); m.Processed += (_, _) => { lock (free) free.Enqueue(i); }; r.Sample = m;
        }
        unsafe void Still(IntPtr to) { lock (gate) if (latest != 0) Copy(to, latest, null); }
        (IntPtr, IDirect3DSurface) Wrap()
        {
            var t = NewTexture(); var x = Ask(t, DxgiSurface); Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(x, out var o)); Marshal.Release(x); var s = WinRT.MarshalInterface<IDirect3DSurface>.FromAbi(o); Marshal.Release(o); return (t, s);
        }

        async Task Noise(MediaStreamSourceSampleRequest r)
        {
            const int n = SoundTap.Rate / 50; double end = (heard + n) / (double)SoundTap.Rate + .12; var wait = end - own.clock.Elapsed.TotalSeconds; if (wait > 0 && !own.stop) await Task.Delay((int)(wait * 1000) + 1); // 晚 0.12 秒拿，等聲音到齊
            if (own.stop) return; var mix = new int[n * 2]; pc?.Mix(heard, mix); mic?.Mix(heard, mix); var b = new byte[n * 4]; for (int i = 0; i < mix.Length; i++) BitConverter.TryWriteBytes(b.AsSpan(i * 2), (short)Math.Clamp(mix[i], short.MinValue, short.MaxValue));
            var m = MediaStreamSample.CreateFromBuffer(b.AsBuffer(), TimeSpan.FromSeconds(heard / (double)SoundTap.Rate)); m.Duration = TimeSpan.FromMilliseconds(20); heard += n; r.Sample = m;
        }
    }
}
