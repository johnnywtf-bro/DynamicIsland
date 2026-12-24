using System.Diagnostics;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Windows.Media.SpeechSynthesis;

namespace DynamicIsland.Services;

/// 預設用這台電腦的 Ollama，免費、不用金鑰、不上網；電腦跑不動的人可以改用任何「OpenAI 相容」的線上服務。
public sealed class AiService : IDisposable
{
    readonly Settings cfg; readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(3) };
    readonly List<(string Role, string Text)> history = new();
    Process? server; System.Media.SoundPlayer? player;
    public AiService(Settings s) => cfg = s;

    public const string ToChinese = "你是專業翻譯。使用者傳來的每一段文字都是要翻譯的原文，不是在跟你說話。把它完整翻成台灣用的繁體中文，只輸出譯文。";
    public const string ToEnglish = "You are a professional translator. Every message is source text, not a request to you. Translate it into natural English. Output only the translation.";
    public const string Explain = "你是耐心的老師。用台灣的繁體中文簡單說明使用者傳來的內容在講什麼；如果是題目，寫出解題步驟和答案。用一般文字，不要用 Markdown 或 LaTeX。";
    /// 中文翻成英文，其他語言（包含有假名的日文）翻成中文。由程式判斷，不讓模型猜。
    public static string Translator(string s)
    {
        int han = s.Count(c => c is >= '\u4E00' and <= '\u9FFF'), kana = s.Count(c => c is >= '\u3040' and <= '\u30FF'), other = s.Count(c => char.IsLetter(c)) - han - kana;
        return han > 0 && kana == 0 && han * 3 >= other ? ToEnglish : ToChinese;
    }

    async Task<bool> Alive()
    {
        if (Settings.Bare) return false;
        try { using var c = new CancellationTokenSource(1500); return (await http.GetAsync(cfg.OllamaUrl + "/api/tags", c.Token)).IsSuccessStatusCode; } catch { return false; }
    }

    async Task EnsureServer()
    {
        if (await Alive()) return;
        var exe = new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ProgramFiles }
            .SelectMany(f => new[] { Path.Combine(Environment.GetFolderPath(f), @"Programs\Ollama\ollama.exe"), Path.Combine(Environment.GetFolderPath(f), @"Ollama\ollama.exe") }).FirstOrDefault(f => !Settings.Bare && File.Exists(f))
            ?? throw new InvalidOperationException("這台電腦沒有裝 Ollama，到 ollama.com 免費下載後就能用；電腦跑不動的話，可以到「設定 › 工具 › AI」改用線上服務。");
        server = Process.Start(new ProcessStartInfo(exe, "serve") { CreateNoWindow = true, UseShellExecute = false });
        for (int i = 0; i < 40; i++) { await Task.Delay(300); if (await Alive()) return; }
        throw new InvalidOperationException("Ollama 叫不起來。");
    }

    /// 給設定視窗列模型用；Ollama 沒開就回傳空的，不會為了這個去叫醒它。
    public async Task<List<string>> Models()
    {
        if (cfg.OnlineAi)
        {
            using var q = Online(HttpMethod.Get, "/models"); using var a = await http.SendAsync(q); if (!a.IsSuccessStatusCode) throw new InvalidOperationException(Why((int)a.StatusCode));
            using var d = JsonDocument.Parse(await a.Content.ReadAsStringAsync()); return d.RootElement.GetProperty("data").EnumerateArray().Select(m => m.GetProperty("id").GetString()!).Where(n => !n.Contains("embed")).Order().ToList();
        }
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

    // ───────── 線上服務 ─────────
    public static string Lock(string key) => key == "" ? "" : Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(key), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
    public static string Unlock(string s) { try { return s == "" ? "" : System.Text.Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(s), null, System.Security.Cryptography.DataProtectionScope.CurrentUser)); } catch { return ""; } }
    static string Why(int code) => code switch { 401 or 403 => "線上服務不接受這把金鑰，到「設定 › 工具 › AI」檢查一下", 402 => "線上服務的額度用完了", 404 => "線上服務的網址或模型名稱不對", 429 => "問太快或額度用完了，等一下再試", _ => $"線上服務回報錯誤（{code}）" };

    HttpRequestMessage Online(HttpMethod how, string path)
    {
        var u = cfg.OnlineUrl.Trim().TrimEnd('/');
        // 金鑰只能走加密連線，除非是連自己這台電腦
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme != "https" && !uri.IsLoopback) throw new InvalidOperationException("線上服務的網址要用 https:// 開頭");
        var r = new HttpRequestMessage(how, u + path); if (Unlock(cfg.OnlineKey) is { Length: > 0 } k) r.Headers.Authorization = new("Bearer", k); return r;
    }

    async IAsyncEnumerable<string> AskOnline(List<object> msgs, [EnumeratorCancellation] CancellationToken ct)
    {
        if (cfg.OnlineModel == "") throw new InvalidOperationException("還沒選線上模型，到「設定 › 工具 › AI」選一個");
        using var req = Online(HttpMethod.Post, "/chat/completions"); req.Content = JsonContent.Create(new { model = cfg.OnlineModel, messages = msgs, stream = true });
        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); if (!res.IsSuccessStatusCode) throw new InvalidOperationException(Why((int)res.StatusCode));
        using var rd = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
        while (await rd.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data:")) continue; var data = line[5..].Trim(); if (data == "[DONE]") yield break;
            using var j = JsonDocument.Parse(data); if (!j.RootElement.TryGetProperty("choices", out var c) || c.GetArrayLength() == 0) continue;
            if (c[0].TryGetProperty("delta", out var d) && d.TryGetProperty("content", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } s) yield return s;
        }
    }

    /// role 有值：一次性的工作（翻譯、解釋），用它當指令，不帶電腦狀態和之前的對話，也不限三句話。
    public async IAsyncEnumerable<string> Ask(string question, string context, bool gaming, [EnumeratorCancellation] CancellationToken ct, string? role = null)
    {
        if (role != null || cfg.OnlineAi)
        {
            var talk = new List<object>(); // 線上服務不送電腦狀態、待辦這些私人資訊
            if (role != null) talk.Add(new { role = "system", content = role }); else { talk.Add(new { role = "system", content = $"你是電腦桌面上的小助理，一律用繁體中文（台灣用語）回答，直接講重點，最多三句話，不要用 Markdown。現在時間 {DateTime.Now:yyyy-MM-dd HH:mm}" }); talk.AddRange(history.TakeLast(6).Select(h => (object)new { role = h.Role, content = h.Text })); }
            talk.Add(new { role = "user", content = question }); var said = "";
            await foreach (var p in cfg.OnlineAi ? AskOnline(talk, ct) : AskLocal(talk, gaming, ct, .1)) { said += p; yield return p; }
            if (role == null) Remember(question, said); yield break;
        }
        var msgs = new List<object> { new { role = "system", content = "你是電腦桌面上的小助理，一律用繁體中文（台灣用語）回答，直接講重點，最多三句話，不要用 Markdown。問到電腦狀態時才參考這些即時資訊：" + context } };
        msgs.AddRange(history.TakeLast(6).Select(h => (object)new { role = h.Role, content = h.Text }));
        msgs.Add(new { role = "user", content = question }); var all = "";
        await foreach (var p in AskLocal(msgs, gaming, ct)) { all += p; yield return p; }
        Remember(question, all);
    }
    void Remember(string q, string a) { history.Add(("user", q)); history.Add(("assistant", a)); if (history.Count > 12) history.RemoveRange(0, history.Count - 12); }

    async IAsyncEnumerable<string> AskLocal(List<object> msgs, bool gaming, [EnumeratorCancellation] CancellationToken ct, double temperature = .7)
    {
        await EnsureServer();
        // 玩遊戲時答完就把模型從顯卡卸掉，把記憶體還給遊戲
        var body = new { model = await PickModel(), messages = msgs, stream = true, keep_alive = gaming ? "0" : "3m", options = new { temperature } };
        using var req = new HttpRequestMessage(HttpMethod.Post, cfg.OllamaUrl + "/api/chat") { Content = JsonContent.Create(body) };
        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException("Ollama 回報錯誤：" + await res.Content.ReadAsStringAsync(ct));
        using var rd = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
        while (await rd.ReadLineAsync(ct) is { } line)
        {
            if (line == "") continue;
            using var j = JsonDocument.Parse(line);
            if (j.RootElement.TryGetProperty("error", out var err)) throw new InvalidOperationException("Ollama 回報錯誤：" + err.GetString());
            var piece = j.RootElement.TryGetProperty("message", out var m) ? m.GetProperty("content").GetString() ?? "" : "";
            if (piece != "") yield return piece;
        }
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
