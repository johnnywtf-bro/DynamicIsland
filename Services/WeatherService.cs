using System.Text.Json;

namespace DynamicIsland.Services;

public sealed record Weather(string Place, double Temp, int Code, double High, double Low, int Rain)
{
    public string Icon => Code switch { 0 => "☀", 1 or 2 => "⛅", 3 => "☁", 45 or 48 => "🌫", >= 71 and <= 77 or 85 or 86 => "❄", >= 95 => "⛈", _ => "🌧" };
    public string Color => Code switch { <= 1 => "#FFD60A", 2 or 3 or 45 or 48 => "#C7C7CC", _ => "#5AC8FA" };
    public string Text => Code switch
    {
        0 => "晴天", 1 => "大致晴朗", 2 => "多雲時晴", 3 => "陰天", 45 or 48 => "起霧", >= 51 and <= 57 => "毛毛雨", 61 or 66 => "小雨", 63 => "下雨", 65 or 67 => "大雨",
        >= 71 and <= 77 or 85 or 86 => "下雪", 80 => "短暫陣雨", 81 or 82 => "強陣雨", >= 95 => "雷雨", _ => "—"
    };
}

/// Open-Meteo：免費、不用金鑰。只有在設定裡填了城市才會連線，送出去的只有城市名稱和它的座標。
public sealed class WeatherService(Settings cfg)
{
    public Weather? Now { get; internal set; }
    public string Status { get; private set; } = "";
    public event Action? Changed;
    // 查地名的服務對台灣地名很不準（「臺北市」查無此地、「台南」變成中國的村子），所以縣市直接內建
    static readonly Dictionary<string, (double, double)> Taiwan = new()
    {
        ["台北"] = (25.04, 121.56), ["新北"] = (25.01, 121.46), ["基隆"] = (25.13, 121.74), ["桃園"] = (24.99, 121.30), ["新竹"] = (24.81, 120.97), ["苗栗"] = (24.56, 120.82), ["台中"] = (24.15, 120.67),
        ["彰化"] = (24.08, 120.54), ["南投"] = (23.91, 120.69), ["雲林"] = (23.71, 120.54), ["嘉義"] = (23.48, 120.45), ["台南"] = (22.99, 120.21), ["高雄"] = (22.63, 120.30), ["屏東"] = (22.67, 120.49),
        ["宜蘭"] = (24.76, 121.75), ["花蓮"] = (23.98, 121.60), ["台東"] = (22.76, 121.14), ["澎湖"] = (23.57, 119.58), ["金門"] = (24.43, 118.32), ["連江"] = (26.16, 119.95), ["馬祖"] = (26.16, 119.95)
    };
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(12) };
    string city = ""; double lat, lon; string place = ""; DateTime next; readonly SemaphoreSlim gate = new(1, 1);

    public void Start(CancellationToken ct) => _ = Task.Run(async () =>
    {
        while (!ct.IsCancellationRequested) { await Update(); try { await Task.Delay(5000, ct); } catch { return; } }
    });

    public async Task Update()
    {
        await gate.WaitAsync();
        try
        {
            var want = cfg.City.Trim();
            if (want == "") { city = ""; if (Now != null || Status != "") { Now = null; Status = ""; Changed?.Invoke(); } return; }
            if (want == city && DateTime.UtcNow < next) return;
            next = DateTime.UtcNow.AddMinutes(5); // 失敗時五分鐘後再試，成功會改成半小時
            if (want != city)
            {
                city = want; Now = null; place = "";
                if (Taiwan.TryGetValue(want.Replace('臺', '台').TrimEnd('市', '縣'), out var tw)) (lat, lon, place) = (tw.Item1, tw.Item2, want);
                else
                {
                using var g = JsonDocument.Parse(await http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&language=zh&name=" + Uri.EscapeDataString(want)));
                if (!g.RootElement.TryGetProperty("results", out var r) || r.GetArrayLength() == 0) { Status = $"找不到「{want}」，換個寫法或用英文試試"; Changed?.Invoke(); return; }
                var p = r[0]; lat = p.GetProperty("latitude").GetDouble(); lon = p.GetProperty("longitude").GetDouble(); place = p.GetProperty("name").GetString() ?? want;
                }
            }
            if (place == "") return; // 城市找不到，等使用者改
            using var w = JsonDocument.Parse(await http.GetStringAsync(FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,weather_code&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max&forecast_days=1&timezone=auto")));
            var c = w.RootElement.GetProperty("current"); var d = w.RootElement.GetProperty("daily");
            double Day(string k) => d.GetProperty(k)[0] is { ValueKind: JsonValueKind.Number } n ? n.GetDouble() : 0;
            Now = new(place, c.GetProperty("temperature_2m").GetDouble(), c.GetProperty("weather_code").GetInt32(), Day("temperature_2m_max"), Day("temperature_2m_min"), (int)Day("precipitation_probability_max"));
            Status = ""; next = DateTime.UtcNow.AddMinutes(30); Changed?.Invoke();
        }
        catch (Exception e) { if (place == "") city = ""; Status = "暫時抓不到天氣"; Log.Write("天氣", e); if (Now == null) Changed?.Invoke(); }
        finally { gate.Release(); }
    }
}
