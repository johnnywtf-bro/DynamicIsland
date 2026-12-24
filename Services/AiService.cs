using System.Diagnostics;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Windows.Media.SpeechSynthesis;

namespace DynamicIsland.Services;

/// 用這台電腦的 Ollama 回答，免費、不用金鑰、不上網。
public sealed class AiService : IDisposable
{
    readonly Settings cfg; readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(3) };
    readonly List<(string Role, string Text)> history = new();
    Process? server; System.Media.SoundPlayer? player;
    public AiService(Settings s) => cfg = s;

    async Task<bool> Alive()
    {
        try { using var c = new CancellationTokenSource(1500); return (await http.GetAsync(cfg.OllamaUrl + "/api/tags", c.Token)).IsSuccessStatusCode; } catch { return false; }
    }

    async Task EnsureServer()
    {
        if (await Alive()) return;
        var exe = new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ProgramFiles }
            .SelectMany(f => new[] { Path.Combine(Environment.GetFolderPath(f), @"Programs\Ollama\ollama.exe"), Path.Combine(Environment.GetFolderPath(f), @"Ollama\ollama.exe") }).FirstOrDefault(File.Exists)
            ?? throw new InvalidOperationException("這台電腦沒有裝 Ollama，到 ollama.com 免費下載後就能用。");
        server = Process.Start(new ProcessStartInfo(exe, "serve") { CreateNoWindow = true, UseShellExecute = false });
        for (int i = 0; i < 40; i++) { await Task.Delay(300); if (await Alive()) return; }
        throw new InvalidOperationException("Ollama 叫不起來。");
    }

    /// 給設定視窗列模型用；Ollama 沒開就回傳空的，不會為了這個去叫醒它。
    public async Task<List<string>> Models()
    {
        if (!await Alive()) return [];
        using var doc = JsonDocument.Parse(await http.GetStringAsync(cfg.OllamaUrl + "/api/tags"));
        return doc.RootElement.GetProperty("models").EnumerateArray().Select(m => m.GetProperty("name").GetString()!).Where(n => !n.Contains("embed")).ToList();
    }

    async Task<string> PickModel()
    {
        if (cfg.OllamaModel != "") return cfg.OllamaModel;
        using var doc = JsonDocument.Parse(await http.GetStringAsync(cfg.OllamaUrl + "/api/tags"));
        var names = doc.RootElement.GetProperty("models").EnumerateArray().Select(m => m.GetProperty("name").GetString()!).Where(n => !n.Contains("embed")).ToList();
        return names.FirstOrDefault(n => n.StartsWith("qwen")) ?? names.FirstOrDefault() ?? throw new InvalidOperationException("Ollama 裡還沒有模型，請先執行：ollama pull qwen2.5:7b");
    }

    public async IAsyncEnumerable<string> Ask(string question, string context, bool gaming, [EnumeratorCancellation] CancellationToken ct)
    {
        await EnsureServer();
        var msgs = new List<object> { new { role = "system", content = "你是電腦桌面上的小助理，一律用繁體中文（台灣用語）回答，直接講重點，最多三句話，不要用 Markdown。問到電腦狀態時才參考這些即時資訊：" + context } };
        msgs.AddRange(history.TakeLast(6).Select(h => (object)new { role = h.Role, content = h.Text }));
        msgs.Add(new { role = "user", content = question });
        // 玩遊戲時答完就把模型從顯卡卸掉，把記憶體還給遊戲
        var body = new { model = await PickModel(), messages = msgs, stream = true, keep_alive = gaming ? "0" : "3m" };
        using var req = new HttpRequestMessage(HttpMethod.Post, cfg.OllamaUrl + "/api/chat") { Content = JsonContent.Create(body) };
        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException("Ollama 回報錯誤：" + await res.Content.ReadAsStringAsync(ct));
        using var rd = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
        var all = "";
        while (await rd.ReadLineAsync(ct) is { } line)
        {
            if (line == "") continue;
            using var j = JsonDocument.Parse(line);
            if (j.RootElement.TryGetProperty("error", out var err)) throw new InvalidOperationException("Ollama 回報錯誤：" + err.GetString());
            var piece = j.RootElement.TryGetProperty("message", out var m) ? m.GetProperty("content").GetString() ?? "" : "";
            if (piece != "") { all += piece; yield return piece; }
        }
        history.Add(("user", question)); history.Add(("assistant", all));
        if (history.Count > 12) history.RemoveRange(0, history.Count - 12);
    }

    public async Task Speak(string text)
    {
        try
        {
            Hush();
            using var syn = new SpeechSynthesizer();
            if (SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language == "zh-TW") is { } zh) syn.Voice = zh;
            using var s = await syn.SynthesizeTextToStreamAsync(text);
            var ms = new MemoryStream(); await s.AsStreamForRead().CopyToAsync(ms); ms.Position = 0;
            player = new System.Media.SoundPlayer(ms); player.Play();
        }
        catch (Exception e) { Log.Write("朗讀", e); }
    }
    public void Hush() { player?.Stop(); player?.Dispose(); player = null; }

    public void Dispose()
    {
        Hush(); http.Dispose();
        try { if (server is { HasExited: false }) server.Kill(true); } catch { } // 只關我們自己開的
    }
}
