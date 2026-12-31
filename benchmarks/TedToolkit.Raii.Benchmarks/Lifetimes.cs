using BenchmarkDotNet.Attributes;
using TedToolkit.Raii;

public class Lifetimes
{
    private const int Count = 32768;
    private readonly IRaiiGuard[] roots = new IRaiiGuard[4096];
    private sealed class Custom : RaiiGuard { protected override void Exit() { } }

    [Params(1, 8, 32, 33, 64, 4096)] public int Size { get; set; }
    [Params(true, false)] public bool Finalizer { get; set; }

    private readonly struct EmptyResource : IDisposable { public void Dispose() { } }

    [Benchmark(OperationsPerInvoke = Count)]
    public void FromCycle() => Run(3);

    // Normalize by exactly Count registrations, including a possible short final group.
    [Benchmark(OperationsPerInvoke = Count)]
    public void DeferCycle() => Run(0);

    [Benchmark(OperationsPerInvoke = Count)]
    public void CustomCycle() => Run(1);

    [Benchmark(OperationsPerInvoke = Count)]
    public void AsyncTryCycle() => Run(2);

    private void Run(int kind)
    {
        for (var offset = 0; offset < Count; offset += Size)
        {
            var tracker = new RaiiTracker(Finalizer);
            var n = Math.Min(Size, Count - offset);
            for (var i = 0; i < n; i++)
            {
                if (kind == 2)
                {
                    var guard = AsyncRaiiGuard.Defer(static () => default);
                    roots[i] = guard;
                    if (!tracker.TryTrack(guard)) throw new InvalidOperationException();
                }
                else
                {
                    RaiiGuard guard = kind switch
                    {
                        0 => RaiiGuard.Defer(static () => { }),
                        3 => RaiiGuard.From(new EmptyResource()),
                        _ => new Custom(),
                    };
                    roots[i] = guard;
                    tracker.Track(guard);
                }
            }
            tracker.DisposeAsync().GetAwaiter().GetResult();
        }
        GC.KeepAlive(roots);
    }
}

// Isolate the primitive before interpreting end-to-end numbers. No callback or handle here.
public class Primitives
{
    private const int Count = 262144;
    private int value, gate;
    private readonly object monitor = new();
    private SpinLock spin = new(false);
#if NET9_0_OR_GREATER
    private readonly Lock mutex = new();
    [Benchmark(OperationsPerInvoke = Count)]
    public int DedicatedLock()
    {
        for (var i = 0; i < Count; i++) lock (mutex) value++;
        return value;
    }
#endif

    [Benchmark(OperationsPerInvoke = Count)]
    public int MonitorLock()
    {
        for (var i = 0; i < Count; i++) lock (monitor) value++;
        return value;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int Spin()
    {
        for (var i = 0; i < Count; i++)
        {
            var taken = false;
            try { spin.Enter(ref taken); value++; }
            finally { if (taken) spin.Exit(); }
        }
        return value;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int CompareExchange()
    {
        for (var i = 0; i < Count; i++)
        {
            if (Interlocked.CompareExchange(ref gate, 1, 0) != 0) throw new InvalidOperationException();
            try { value++; }
            finally { Volatile.Write(ref gate, 0); }
        }
        return value;
    }
}
