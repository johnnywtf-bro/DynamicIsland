namespace DynamicIsland.Services;

/// 一種情境。空的（null、false）代表那一項不要動。
public sealed class Scene
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8]; public string Name { get; set; } = "新情境"; public string Icon { get; set; } = "\uE735";
    public double? Volume { get; set; } public bool Mute { get; set; } public bool MicOff { get; set; } public double? Light { get; set; } public bool Quiet { get; set; }
}
/// Volume、Light 小於 0＝這台電腦沒有；MicMuted null＝沒有麥克風。
public sealed record Levels(double Volume, bool Muted, bool? MicMuted, double Light);
/// 正在用的情境，還有切換前的樣子。會存檔，重新開機後一樣關得掉、還原得回去。
public sealed class SceneOn { public string Id { get; set; } = ""; public Levels Before { get; set; } = new(-1, false, null, -1); public Levels Set { get; set; } = new(-1, false, null, -1); }

public static class Scenes
{
    public static List<Scene> Defaults() => [new() { Id = "class", Name = "上課", Icon = "\uE7BE", Mute = true, Quiet = true }, new() { Id = "game", Name = "遊戲", Icon = "\uE7FC", Light = 100, Quiet = true }, new() { Id = "sleep", Name = "睡覺", Icon = "\uE708", Volume = 15, Light = 10, Quiet = true }];

    /// 離開後應該是什麼樣子：還停在情境設的值就還原，使用者中途自己調過的就尊重他。
    public static Levels Leave(SceneOn? on, Levels now) => on == null ? now : new(
        Near(now.Volume, on.Set.Volume, 1.5) ? on.Before.Volume : now.Volume, now.Muted == on.Set.Muted ? on.Before.Muted : now.Muted, now.MicMuted == on.Set.MicMuted ? on.Before.MicMuted : now.MicMuted, Near(now.Light, on.Set.Light, 8) ? on.Before.Light : now.Light); // 有些螢幕只有幾段亮度，讀回來會差一點
    static bool Near(double a, double b, double gap) => Math.Abs(a - b) <= gap;

    public static Levels Enter(Scene s, Levels was) => new(
        !s.Mute && s.Volume is { } v && was.Volume >= 0 ? v : was.Volume, s.Mute || s.Volume == null && was.Muted, s.MicOff && was.MicMuted != null ? true : was.MicMuted, s.Light is { } l && was.Light >= 0 ? Math.Max(5, l) : was.Light);

    public static Levels Read() => new(Audio.Volume, Audio.Muted, Audio.MicMuted, Brightness.Get());
    /// 只寫有變的。要打開聲音時先調好音量再打開，才不會突然很大聲。
    public static void Write(Levels from, Levels to)
    {
        if (to.Muted && !from.Muted) Audio.Muted = true; if (to.Volume >= 0 && to.Volume != from.Volume) Audio.Volume = to.Volume; if (!to.Muted && from.Muted) Audio.Muted = false;
        if (to.MicMuted is { } m && from.MicMuted is { } was && m != was) Audio.MicMuted = m; if (to.Light >= 0 && from.Light >= 0 && to.Light != from.Light) Brightness.Set(to.Light);
    }
    public static string Tell(Scene s) => string.Join("  ·  ", new[] { s.Mute ? "靜音" : s.Volume is { } v ? $"音量 {v:0}%" : "", s.Light is { } l ? $"亮度 {l:0}%" : "", s.MicOff ? "麥克風關掉" : "", s.Quiet ? "通知先收著" : "" }.Where(x => x != ""));
}
