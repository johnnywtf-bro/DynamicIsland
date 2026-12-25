"""把 DI_PART=film 拍下來的一格一格，做成展示短片、GIF 和介紹頁的圖。
用法：python tools/make_film.py 拍圖資料夾 輸出資料夾 [只看圖]
需要 pillow、numpy、opencv-python；影片用 Windows 內建的 H.264 編碼。"""
import bisect, os, subprocess, sys
import cv2, numpy as np
from PIL import Image, ImageDraw, ImageFont

src, out = sys.argv[1], sys.argv[2]; only = len(sys.argv) > 3; os.makedirs(out, exist_ok=True)
W, H, FPS, INTRO, OUTRO = 1920, 1080, 30, 2.2, 3.0
times, names, says, pics, end = [], [], [], [], 0
for line in open(os.path.join(src, 'film.txt'), encoding='utf-8'):
    p = line.rstrip('\n').split('\t')
    if p[0] == 'F': times.append(float(p[1]) / 1000); names.append(p[2])
    elif p[0] == 'S': says.append((float(p[1]) / 1000, p[2], p[3]))
    elif p[0] == 'P': pics.append((float(p[1]) / 1000, p[2]))
    else: end = float(p[1]) / 1000

SHRINK = r'''
$ErrorActionPreference = 'Stop'; Add-Type -AssemblyName System.Runtime.WindowsRuntime
[Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime] > $null; [Windows.Media.Transcoding.MediaTranscoder, Windows.Media.Transcoding, ContentType = WindowsRuntime] > $null; [Windows.Media.MediaProperties.MediaEncodingProfile, Windows.Media.MediaProperties, ContentType = WindowsRuntime] > $null
$ways = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
function Wait-Result($op, $type) { $t = ($ways | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0].MakeGenericMethod($type).Invoke($null, @($op)); $t.Wait(); $t.Result }
$in = Wait-Result ([Windows.Storage.StorageFile]::GetFileFromPathAsync($env:FILM_IN)) ([Windows.Storage.StorageFile]); $dir = Wait-Result ($in.GetParentAsync()) ([Windows.Storage.StorageFolder])
$out = Wait-Result ($dir.CreateFileAsync($env:FILM_OUT, 'ReplaceExisting')) ([Windows.Storage.StorageFile])
$p = [Windows.Media.MediaProperties.MediaEncodingProfile]::CreateMp4('HD1080p'); $p.Video.Bitrate = 3000000; $p.Audio = $null
$job = Wait-Result ((New-Object Windows.Media.Transcoding.MediaTranscoder).PrepareFileTranscodeAsync($in, $out, $p)) ([Windows.Media.Transcoding.PrepareTranscodeResult])
if (-not $job.CanTranscode) { throw $job.FailureReason }
$t = ($ways | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncActionWithProgress`1' })[0].MakeGenericMethod([double]).Invoke($null, @($job.TranscodeAsync())); $t.Wait()
'''
def shrink(big, name):
    """OpenCV 不能指定畫質，出來的檔案很大，再用 Windows 內建的轉檔壓小"""
    subprocess.run(['powershell', '-NoProfile', '-Command', SHRINK], check=True, env={**os.environ, 'FILM_IN': os.path.abspath(big), 'FILM_OUT': name})

def font(size, bold=False): return ImageFont.truetype(r'C:\Windows\Fonts\%s' % ('msjhbd.ttc' if bold else 'msjh.ttc'), size)
def backdrop():
    y, x = np.mgrid[0:H, 0:W].astype(np.float32); x /= W; y /= H; a = np.zeros((H, W, 3), np.float32) + (22, 26, 46)
    for cx, cy, r, c in ((.15, .1, .75, (70, 60, 170)), (.9, .25, .7, (20, 120, 170)), (.6, 1.1, .7, (150, 60, 130))):
        d = np.sqrt((x - cx) ** 2 + ((y - cy) * H / W) ** 2) / r; a += np.clip(1 - d, 0, 1)[..., None] ** 2 * np.array(c, np.float32)
    a += np.random.default_rng(1).normal(0, 1.2, a.shape)  # 一點雜訊，漸層才不會一圈一圈
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8)).convert('RGBA')
BG = backdrop()

def ease(v): v = min(1, max(0, v)); return v * v * (3 - 2 * v)
def text(img, y, s, f, alpha, color=(255, 255, 255)):
    if s and alpha > 0:
        layer = Image.new('RGBA', (W, f.size * 2), (0, 0, 0, 0)); ImageDraw.Draw(layer).text((W / 2, f.size), s, font=f, fill=color + (int(255 * alpha),), anchor='mm'); img.alpha_composite(layer, (0, int(y) - f.size))
seen = {}
def island(t):
    i = max(0, bisect.bisect_right(times, t) - 1); n = names[i]
    if n not in seen: seen.clear(); seen[n] = Image.open(os.path.join(src, n)).convert('RGBA')
    return seen[n]
BIG, SMALL = font(50, True), font(30)
def frame(t):
    """t 是拍攝時間（秒）"""
    img = BG.copy(); p = island(t); img.alpha_composite(p.crop((0, 0, p.width, min(p.height, H))), ((W - p.width) // 2, 0))
    k = max((i for i, s in enumerate(says) if s[0] <= t), default=0); at, big, small = says[k]; till = says[k + 1][0] if k + 1 < len(says) else end
    a = min(ease((t - at) / .3), ease((till - t) / .25)) if big else 0
    text(img, 958 + 14 * (1 - a), big, BIG, a); text(img, 1020 + 14 * (1 - a), small, SMALL, a * .8); return img
def card(t, long, big, small):
    img = BG.copy(); a = min(ease(t / .5), ease((long - t) / .4)); text(img, 480, big, font(120, True), a); text(img, 610, small, font(38), a * .85); return img

# 介紹頁的圖。同一頁拍兩次時留後面那張
for at, name in pics:
    p = island(at - .02); a = np.array(p)[..., 3]; ys = np.where(a.max(1) > 40)[0]; h = min(H, ys.max() + 40); pic = BG.crop(((W - 1160) // 2, 0, (W + 1160) // 2, h)); pic.alpha_composite(p.crop((0, 0, 1160, h))); pic.convert('RGB').save(os.path.join(out, name + '.png'), optimize=True)
if only: sys.exit()

tmp = os.path.join(out, 'film_tmp.mp4'); total = INTRO + end + OUTRO; v = cv2.VideoWriter(tmp, cv2.CAP_MSMF, cv2.VideoWriter_fourcc(*'H264'), FPS, (W, H))
if not v.isOpened(): sys.exit('這台電腦不能編 H.264')
small = []
for i in range(int(total * FPS)):
    t = i / FPS
    f = card(t, INTRO, '動態島', '螢幕上方的小膠囊，Windows 用') if t < INTRO else frame(t - INTRO) if t < INTRO + end else card(t - INTRO - end, OUTRO, '動態島', 'C# + WPF　·　不裝別的東西　·　可以離線使用')
    a = np.array(f.convert('RGB')); v.write(a[..., ::-1])
    if INTRO <= t < INTRO + end and i % 2 == 0: small.append(Image.fromarray(cv2.resize(a, (720, 405), interpolation=cv2.INTER_AREA)))
v.release(); shrink(tmp, 'demo.mp4'); os.remove(tmp)
pal = small[len(small) // 2]; sheet = Image.new('RGB', (720, 405 * 6)); [sheet.paste(small[len(small) * j // 6 + 5], (0, 405 * j)) for j in range(6)]; pal = sheet.quantize(200, method=Image.MEDIANCUT)
q = [s.quantize(palette=pal, dither=Image.NONE) for s in small]; q[0].save(os.path.join(out, 'demo.gif'), save_all=True, append_images=q[1:], duration=70, loop=0, optimize=False)
print(f'{total:.1f} 秒', {n: f'{os.path.getsize(os.path.join(out, n)) / 1e6:.1f} MB' for n in ('demo.mp4', 'demo.gif')})
