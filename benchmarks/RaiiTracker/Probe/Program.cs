using System.Diagnostics;
using System.Runtime.CompilerServices;

using TedToolkit.Raii;

// Only the typed delegates cross the load context boundary. Resolve and check the target before timing.
public static class Probe
{
    public static Guid Target => typeof(RaiiTracker).Module.ModuleVersionId;
    readonly struct EmptyResource : IDisposable { public void Dispose() { } }
    sealed class Empty : RaiiGuard { protected override void Exit() { } }
    sealed class AsyncEmpty : AsyncRaiiGuard { protected override ValueTask ExitAsync() => default; }
    sealed class Retry : RaiiGuard { public int Calls; protected override void Exit() { if (++Calls == 1) throw new InvalidOperationException(); } }
    [ThreadStatic] static RaiiGuard[]? batch;
    [ThreadStatic] static AsyncRaiiGuard[]? asyncBatch;
    static void Finish(RaiiTracker t) => t.DisposeAsync().GetAwaiter().GetResult();
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Worker(int n, int count, bool flag)
    {
        if (batch == null || batch.Length != n) batch = new RaiiGuard[n];
        var guards = batch;
        for (int j = 0; j < count; j++)
        {
            var t = new RaiiTracker(flag);
            for (int i = 0; i < n; i++) t.Track(guards[i] = new Empty());
            Finish(t);
        }
        GC.KeepAlive(guards);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Abandon(RaiiGuard[] roots, bool flag, int n)
    {
        for (int j = 0; j < roots.Length; j += n)
        {
            var t = new RaiiTracker(flag);
            for (int k = j; k < j + n; k++) t.Track(roots[k] = RaiiGuard.Defer(static () => { }));
        }
    }

    public static (long, long, long, long, long, long) Measure(string mode, int n, int count, bool flag)
    {
        if (batch == null || batch.Length != n) batch = new RaiiGuard[n];
        if (asyncBatch == null || asyncBatch.Length != n) asyncBatch = new AsyncRaiiGuard[n];
        var guards = batch; var a = asyncBatch;
        long reg = 0, release = 0, rb = 0, db = 0;
        long m0 = GC.GetAllocatedBytesForCurrentThread(), t0 = Stopwatch.GetTimestamp();
        switch (mode)
        {
            case "cycle": Worker(n, count, flag); break;
            case "deferCycle":
            case "fromCycle":
            case "asyncTryCycle":
                bool asynchronous = mode == "asyncTryCycle", from = mode == "fromCycle";
                for (int j = 0; j < count; j++)
                {
                    var owner = new RaiiTracker(flag);
                    for (int i = 0; i < n; i++)
                    {
                        if (asynchronous)
                        {
                            a[i] = AsyncRaiiGuard.Defer(static () => default);
                            if (!owner.TryTrack(a[i])) throw new InvalidOperationException();
                        }
                        else
                        {
                            guards[i] = from ? RaiiGuard.From(new EmptyResource()) : RaiiGuard.Defer(static () => { });
                            owner.Track(guards[i]);
                        }
                    }
                    Finish(owner);
                }
                break;
            // Both phase rows share the same Gen0 counter. The guards are rooted and created before Track timing.
            case "leaf":
            case "phase":
                for (int j = 0; j < count; j++)
                {
                    var t = new RaiiTracker(flag);
                    for (int i = 0; i < n; i++)
                        guards[i] = mode == "leaf" ? RaiiGuard.Defer(static () => { }) : new Empty();
                    long m = GC.GetAllocatedBytesForCurrentThread(), ts = Stopwatch.GetTimestamp();
                    foreach (var g in guards) t.Track(g);
                    reg += Stopwatch.GetTimestamp() - ts;
                    long mm = GC.GetAllocatedBytesForCurrentThread();
                    rb += mm - m; ts = Stopwatch.GetTimestamp();
                    Finish(t);
                    release += Stopwatch.GetTimestamp() - ts;
                    db += GC.GetAllocatedBytesForCurrentThread() - mm;
                }
                break;
            case "async":
                for (int j = 0; j < count; j++)
                {
                    var t = new RaiiTracker(flag);
                    for (int i = 0; i < n; i++) t.Track(a[i] = new AsyncEmpty());
                    Finish(t);
                }
                break;
            // Register the same live children four times. Only the first tracker should perform cleanup.
            case "share4":
                var trackers = new RaiiTracker[4];
                for (int j = 0; j < count; j++)
                {
                    for (int i = 0; i < n; i++) guards[i] = new Empty();
                    for (int k = 0; k < 4; k++)
                    {
                        var t = trackers[k] = new RaiiTracker(flag);
                        foreach (var g in guards) t.Track(g);
                    }
                    foreach (var t in trackers) Finish(t);
                }
                break;
            case "churn":
                var active = new RaiiTracker(flag);
                for (int k = 0; k < count * n; k++) { using var item = new Empty(); active.Track(item); }
                Finish(active); break;
            // One duplicate thrower per group. Deduplication must leave exactly one retry.
            case "retry":
                for (int j = 0; j < count; j++)
                {
                    var t = new RaiiTracker(flag);
                    using var retry = new Retry();
                    t.Track(retry);
                    for (int k = 1; k < n - 1; k++) t.Track(guards[k] = new Empty());
                    t.Track(retry);
                    try { Finish(t); } catch (InvalidOperationException) { }
                    Finish(t);
                    if (!retry.IsDisposed || retry.Calls != 2) throw new Exception("retry");
                }
                break;
            // Keep children alive, drop only the tracker. Includes forced collection and the finalizer wait.
            case "fallback":
                var roots = new RaiiGuard[count * n];
                Abandon(roots, flag, n); GC.Collect(); GC.WaitForPendingFinalizers();
                foreach (var g in roots) if (g.IsDisposed != flag) throw new Exception("fallback");
                GC.KeepAlive(roots); break;
            default: throw new ArgumentOutOfRangeException(nameof(mode));
        }
        long total = Stopwatch.GetTimestamp() - t0, bytes = GC.GetAllocatedBytesForCurrentThread() - m0;
        if (mode is "phase" or "cycle" or "leaf" or "deferCycle" or "fromCycle") foreach (var g in guards) if (!g.IsDisposed) throw new Exception("missing");
        if (mode == "asyncTryCycle") foreach (var g in a) if (!g.IsDisposed) throw new Exception("missing");
        return (total, bytes, reg, rb, release, db);
    }
}
