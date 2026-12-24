namespace DynamicIsland.Services;

public enum Act { Open, Volume, Mute, Unmute, MicOff, MicOn, Light, Timer, StopTimer, Scene, SceneOff, Music, NextSong, Page, Style, Copy, Shot, Record, Lock, Wait }
public enum Need { None, Number, Text, File, Scene, Page, Style }
/// Value 一律是文字：數字、路徑、情境編號、頁面名稱，看是哪一種動作。
public sealed class Step { public Act Do { get; set; } public string Value { get; set; } = ""; }
public sealed record StepKind(Act Do, string Name, Need Need = Need.None, double Start = 0, double Min = 0, double Max = 0, string Unit = "");

/// 自訂按鈕：按一下照順序做好幾件事。
public sealed class Macro
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8]; public string Name { get; set; } = "新按鈕"; public string Icon { get; set; } = "\uE945"; public List<Step> Steps { get; set; } = [];

    public static readonly StepKind[] Kinds =
    [
        new(Act.Open, "打開", Need.File), new(Act.Copy, "複製文字", Need.Text), new(Act.Volume, "音量", Need.Number, 30, 0, 100, "%"), new(Act.Mute, "靜音"), new(Act.Unmute, "取消靜音"), new(Act.MicOff, "關麥克風"), new(Act.MicOn, "開麥克風"), new(Act.Light, "亮度", Need.Number, 60, 5, 100, "%"),
        new(Act.Timer, "開始計時", Need.Number, 25, .5, 600, "分"), new(Act.StopTimer, "停止計時"), new(Act.Scene, "切換情境", Need.Scene), new(Act.SceneOff, "關掉情境"), new(Act.Music, "播放或暫停"), new(Act.NextSong, "下一首"),
        new(Act.Page, "打開頁面", Need.Page), new(Act.Style, "換風格", Need.Style), new(Act.Shot, "截圖標註"), new(Act.Record, "開始或停止錄影"), new(Act.Lock, "鎖定電腦"), new(Act.Wait, "等一下", Need.Number, 2, .5, 60, "秒")
    ];
    public static StepKind Kind(Act a) => Kinds.FirstOrDefault(k => k.Do == a) ?? Kinds[0];
    public static double Number(Step s) { var k = Kind(s.Do); return double.TryParse(s.Value, out var v) && double.IsFinite(v) ? Math.Clamp(v, k.Min, k.Max) : k.Start; }
}
