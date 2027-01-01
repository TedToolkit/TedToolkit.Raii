using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
using TedToolkit.Raii;

var variant = args[0];
if (GCSettings.IsServerGC != (args[1] == "server")) throw new Exception("Wrong GC");
Console.WriteLine($"{variant} {RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} " +
                  $"MVID={typeof(RaiiTracker).Module.ModuleVersionId} ServerGC={GCSettings.IsServerGC}");
using var timeout = new Timer(_ => Environment.FailFast("Tracker stress timed out"), null, 90000, Timeout.Infinite);
var threshold = typeof(RaiiTracker).GetField("_compactionThreshold", BindingFlags.NonPublic | BindingFlags.Instance)!;
int Gate(RaiiTracker tracker) => (int)threshold.GetValue(tracker)!;
void Require(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(variant + " " + message);
}

foreach (bool enabled in new[] { true, false })
{
    // A user-defined state getter can call back into the tracker or throw. Neither
    // case may reopen the gate behind the outer frame or strand the next writer.
    var tracker = new RaiiTracker(enabled);
    var order = new List<int>();
    using var inner = RaiiGuard.Defer(() => order.Add(1));
    using var outer = new StateGuard(() => order.Add(2));
    outer.Read = () =>
    {
        outer.Read = null;
        tracker.Track(inner);
        Require(variant == "Current" || Gate(tracker) < 0, "nested call reopened gate");
    };
    tracker.Track(outer);
    Require(Gate(tracker) == 32, "false promotion on reentry");
    using var throwing = new StateGuard(() => order.Add(-1)) { Read = () => throw new FormatException() };
    try { tracker.Track(throwing); throw new Exception("missing getter failure"); }
    catch (FormatException) { }
    Require(Gate(tracker) == 32, "gate stranded by exception");
    await tracker.DisposeAsync();
    Require(order.SequenceEqual(new[] { 2, 1 }), "unexpected reentrant LIFO");

    // Hold the monitor in user code, then force a second thread to wait for it.
    // Observe the wait rather than assuming a sleep duration means contention.
    tracker = new RaiiTracker(enabled);
    using var inside = new ManualResetEventSlim();
    using var release = new ManualResetEventSlim();
    using var blocked = new StateGuard(() => { }) { Read = () => { inside.Set(); release.Wait(); } };
    using var waiting = RaiiGuard.Defer(static () => { });
    var first = new Thread(() => tracker.Track(blocked));
    var second = new Thread(() => tracker.Track(waiting));
    first.Start();
    Require(inside.Wait(5000), "missing state callback");
    second.Start();
    bool waited = SpinWait.SpinUntil(() => (second.ThreadState & ThreadState.WaitSleepJoin) != 0, 5000);
    release.Set();
    first.Join();
    second.Join();
    Require(waited, "second writer never waited");
    blocked.Read = null;
    Require(Gate(tracker) == (variant == "D4" ? -32 : 32), "incorrect promotion");
    int attempts = 0;
    using var fail = RaiiGuard.Defer(() =>
    {
        if (++attempts == 1) throw new FormatException();
    });
    for (int i = 0; i < 129; i++) tracker.Track(fail);
    Require(Gate(tracker) == (variant == "D4" ? -256 : 256), "incorrect encoded threshold");
    try { await tracker.DisposeAsync(); throw new Exception("missing failure"); }
    catch (FormatException) { }
    Require(attempts == 1 && tracker.TryTrack(inner), "failed rollback");
    using var last = RaiiGuard.Defer(static () => { });
    tracker.Track(last);
    await tracker.DisposeAsync();
    Require(attempts == 2 && blocked.IsDisposed && waiting.IsDisposed && last.IsDisposed, "retry lost a child");

    // Four simultaneous writers race an async disposal. Verify identity, at-most-once
    // cleanup and each individual writer's order, even when other writers interleave.
    for (int round = 0; round < 160; round++)
    {
        var owner = new RaiiTracker(enabled);
        const int width = 4, n = 128;
        var items = new RaiiGuard[width * n];
        var accepted = new bool[items.Length];
        var trace = new List<int>();
        for (int i = 0; i < items.Length; i++) items[i] = RaiiGuard.Defer(i, id => trace.Add(id));
        using var start = new ManualResetEventSlim();
        var writers = Enumerable.Range(0, width).Select(id => Task.Run(() =>
        {
            start.Wait();
            for (int j = 0; j < n; j++)
            {
                var key = id * n + j;
                accepted[key] = owner.TryTrack(items[key]);
            }
        })).ToArray();
        start.Set();
        if (round % 3 != 0)
        {
            Thread.SpinWait(round * 7);
            await owner.DisposeAsync();
        }
        await Task.WhenAll(writers);
        await owner.DisposeAsync();
        Require(trace.Count == accepted.Count(x => x) && trace.Distinct().Count() == trace.Count, "duplicate/missing exit");
        for (int id = 0; id < width; id++)
            Require(trace.Where(i => i / n == id).SequenceEqual(
                Enumerable.Range(id * n, n).Where(i => accepted[i]).Reverse()), "writer LIFO");
        for (int i = 0; i < items.Length; i++)
        {
            Require(items[i].IsDisposed == accepted[i], "acceptance mismatch");
            items[i].Dispose();
        }
    }
    Console.WriteLine($"finalizer={enabled} reentry, throw, promotion, growth, retry, writers=160/160 passed");
}

sealed class StateGuard(Action exit) : RaiiGuard, IRaiiGuard
{
    public Action? Read { get; set; }
    bool IRaiiGuard.IsDisposed { get { Read?.Invoke(); return IsDisposed; } }
    protected override void Exit() => exit();
}
