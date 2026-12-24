using System.Text;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

public sealed record Note(DateTime At, string Text, string Raw, int Pos);

/// 筆記就是一個普通的文字檔（文件 › 動態島筆記.txt），一則一段，用記事本也能看、能改。新的加在最後面。
public sealed class Notes(string? file = null)
{
    public string FilePath { get; } = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) is { Length: > 0 } d ? d : Settings.Dir, "動態島筆記.txt");
    static readonly Regex Head = new(@"^(\d{4}-\d{2}-\d{2} \d{2}:\d{2})  ", RegexOptions.Multiline);

    string All() { try { return File.Exists(FilePath) ? File.ReadAllText(FilePath) : ""; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new FileToolException("筆記檔打不開，可能正被別的程式使用"); } }
    /// 新的在前面。使用者自己在記事本裡加的字，會算在上面那一則裡。
    public List<Note> Load()
    {
        var t = All(); var m = Head.Matches(t); var o = new List<Note>();
        for (int i = 0; i < m.Count; i++) { int a = m[i].Index, b = i + 1 < m.Count ? m[i + 1].Index : t.Length; var raw = t[a..b]; if (DateTime.TryParse(m[i].Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var at)) o.Add(new(at, Regex.Replace(raw[m[i].Length..], @"\r?\n    ", "\n").Trim(), raw, a)); }
        o.Reverse(); return o;
    }
    public void Add(string text, DateTime now)
    {
        text = text.Trim(); if (text == "") return; var t = All(); var gap = t.Length > 0 && !t.EndsWith('\n') ? "\r\n" : ""; var line = $"{gap}{now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)}  {Regex.Replace(text, @"\r?\n", "\r\n    ")}\r\n"; // 換行的往內縮，才不會被當成新的一則
        try { File.AppendAllText(FilePath, line, t == "" ? new UTF8Encoding(true) : new UTF8Encoding(false)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new FileToolException("存不進筆記檔，可能正被別的程式使用"); }
    }
    /// 只拿掉這一則，其他的字一個都不動。檔案剛被改過而找不到這則時回傳 false。
    public bool Remove(Note n) { var t = All(); int i = Here(t, n.Pos) && string.CompareOrdinal(t, n.Pos, n.Raw, 0, n.Raw.Length) == 0 ? n.Pos : t.LastIndexOf(n.Raw, StringComparison.Ordinal); if (i < 0) return false; Write(t.Remove(i, n.Raw.Length)); return true; }
    static bool Here(string t, int at) => at == t.Length || at < t.Length && Head.Match(t, at) is { Success: true } m && m.Index == at;
    /// 復原剛刪掉的：放回原來的位置；檔案被改過就照時間插回去。
    public void Restore(Note n) { var t = All(); var raw = n.Raw.EndsWith('\n') ? n.Raw : n.Raw + "\r\n"; if (Here(t, n.Pos) && (n.Pos == 0 || t[n.Pos - 1] == '\n')) { Write(t.Insert(n.Pos, n.Pos == t.Length ? n.Raw : raw)); return; } foreach (Match m in Head.Matches(t)) if (DateTime.TryParse(m.Groups[1].Value, out var at) && at > n.At) { Write(t.Insert(m.Index, raw)); return; } Write(t + (t.Length > 0 && !t.EndsWith('\n') ? "\r\n" : "") + raw); }
    void Write(string t) { try { File.WriteAllText(FilePath + ".tmp", t, new UTF8Encoding(true)); File.Move(FilePath + ".tmp", FilePath, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new FileToolException("存不進筆記檔，可能正被別的程式使用"); } }
}
