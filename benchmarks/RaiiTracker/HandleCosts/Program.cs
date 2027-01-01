using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime;

using TedToolkit.Raii;

using static System.Diagnostics.Stopwatch;

class Probe
{
    sealed class Empty : RaiiGuard { protected override void Exit() { } }
    const int N = 4096;
    static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
    static void Write(int r, string name, string phase, long ticks, int n, int gc = 0)
    {
        if (r >= 0) Console.WriteLine(FormattableString.Invariant($"{r},{name},{phase},{ticks * 1e9 / Frequency / n:F4},{gc}"));
    }

    static void Main(string[] args)
    {
        if (GCSettings.IsServerGC != (args[1] == "server")) throw new Exception("Unexpected GC mode");
        if (bool.Parse(args[2]) && OperatingSystem.IsWindows()) Process.GetCurrentProcess().ProcessorAffinity = (nint)16;
        Console.Error.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} ServerGC={GCSettings.IsServerGC} {typeof(RaiiTracker).Module.ModuleVersionId} {Unsafe.SizeOf<GCHandle>()} {Unsafe.SizeOf<WeakGCHandle<IRaiiGuard>>()}");
        Console.WriteLine("round,name,phase,ns,gc");
        var cases = new Action<int>[]
        {
            r => Case<Previous>(r, (t, g) => t.Track(g)),
            r => Case<RaiiTracker>(r, (t, g) => t.Track(g)),
            r => Case<Untyped>(r, (t, g) => t.Track(g)),
            r => Case<Timed>(r, (t, g) => t.Track(g)),
            r => Case<SpanLoop>(r, (t, g) => t.Track(g)),
            r => Case<ReverseLoop>(r, (t, g) => t.Track(g)),
            r => Case<Typed>(r, (t, g) => t.Track(g)),
            r => Case<TypedTimed>(r, (t, g) => t.Track(g)),
            Raw,
        };
        var rng = new Random(int.Parse(args[0]));
        for (int r = -6; r < 40; r++)
        {
            rng.Shuffle(cases);
            foreach (var c in cases) { Collect(); c(r); }
        }
        for (int r = -4; r < 20; r++)
        {
            if (rng.Next(2) == 0) { CycleCurrent(r); CycleTyped(r); } else { CycleTyped(r); CycleCurrent(r); }
        }
    }
    // The first tracker releases every child. The other three only skip children and free handles.
    // Timed variants also measure the release loop inside that first DisposeAsync.
    static void Case<T>(int r, Action<T, RaiiGuard> add) where T : AsyncRaiiGuard, new()
    {
        var name = typeof(T).Name;
        var guards = new RaiiGuard[N];
        for (int i = 0; i < N; i++) guards[i] = new Empty();
        var a = new T(); var b = new T(); var c = new T(); var d = new T();
        foreach (var g in guards) add(a, g);
        foreach (var g in guards) add(b, g);
        foreach (var g in guards) add(c, g);
        foreach (var g in guards) add(d, g);
        Timed.Ticks = TypedTimed.Ticks = 0;
        var gc = GC.CollectionCount(0);
        var start = GetTimestamp();
        a.DisposeAsync().GetAwaiter().GetResult();
        var end = GetTimestamp();
        var freed = Timed.Ticks + TypedTimed.Ticks;
        if ((typeof(T) == typeof(Timed) || typeof(T) == typeof(TypedTimed)) && freed == 0)
            throw new Exception("Missing loop instrumentation");
        var delta = GC.CollectionCount(0) - gc;
        var second = GetTimestamp();
        b.DisposeAsync().GetAwaiter().GetResult();
        c.DisposeAsync().GetAwaiter().GetResult();
        d.DisposeAsync().GetAwaiter().GetResult();
        var done = GetTimestamp();
        Write(r, name, "first", end - start, N, delta);
        Write(r, name, "skip", done - second, N * 3);
        if (freed > 0) { Write(r, name, "free", freed, N); Write(r, name, "rest", end - start - freed, N); }
        if (guards.Any(g => !g.IsDisposed)) throw new Exception();
        GC.KeepAlive(guards);
    }
    // No tracker or child cleanup inside the timed region. Compare the two runtime APIs directly.
    static void Raw(int r)
    {
        var g = new Empty();
        var h = new GCHandle[N];
        var w = new WeakGCHandle<IRaiiGuard>[N];
        for (int i = 0; i < N; i++) h[i] = GCHandle.Alloc(g, GCHandleType.Weak);
        for (int i = 0; i < N; i++) w[i] = new(g);
        var start = GetTimestamp();
        for (int i = 0; i < N; i++) h[i].Free();
        var mid = GetTimestamp();
        for (int i = 0; i < N; i++) w[i].Dispose();
        var end = GetTimestamp();
        Write(r, "GCHandle", "bare", mid - start, N);
        Write(r, "WeakGCHandle", "bare", end - mid, N);
        g.Dispose();
    }

    static void CycleCurrent(int r)
    {
        Collect();
        const int count = 131072;
        var guards = new RaiiGuard[32];
        var gc = GC.CollectionCount(0);
        var start = GetTimestamp();
        for (int i = 0; i < count; i += 32)
        {
            var t = new RaiiTracker();
            for (int k = 0; k < 32; k++) t.Track(guards[k] = new Empty());
            t.DisposeAsync().GetAwaiter().GetResult();
            GC.KeepAlive(guards);
        }
        Write(r, "RaiiTracker", "cycle32", GetTimestamp() - start, count, GC.CollectionCount(0) - gc);
    }

    static void CycleTyped(int r)
    {
        Collect();
        const int count = 131072;
        var guards = new RaiiGuard[32];
        var gc = GC.CollectionCount(0);
        var start = GetTimestamp();
        for (int i = 0; i < count; i += 32)
        {
            var t = new Typed();
            for (int k = 0; k < 32; k++) t.Track(guards[k] = new Empty());
            t.DisposeAsync().GetAwaiter().GetResult();
            GC.KeepAlive(guards);
        }
        Write(r, "Typed", "cycle32", GetTimestamp() - start, count, GC.CollectionCount(0) - gc);
    }
}
