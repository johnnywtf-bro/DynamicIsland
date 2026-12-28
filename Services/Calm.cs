namespace DynamicIsland.Services;

/// 鎖定電腦或用電池時，背景的檢查做慢一點。解鎖或接上電源會馬上恢復，不用等慢的那一輪跑完。
public static class Calm
{
    static volatile bool locked, battery; static volatile TaskCompletionSource woke = New();
    static TaskCompletionSource New() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static bool Locked { get => locked; set { if (locked == value) return; locked = value; if (!value) Wake(); } }
    public static bool Battery { get => battery; set { if (battery == value) return; battery = value; if (!value) Wake(); } }
    static void Wake() { var w = woke; woke = New(); w.TrySetResult(); }
    public static int Of(int normal, int onBattery, int whenLocked) => locked ? whenLocked : battery ? onBattery : normal;
    /// 等這麼多毫秒。要結束時丟 OperationCanceledException。
    public static async Task Rest(int normal, int onBattery, int whenLocked, CancellationToken ct) { var w = woke.Task; await Task.WhenAny(Task.Delay(Of(normal, onBattery, whenLocked), ct), w); ct.ThrowIfCancellationRequested(); }
}
