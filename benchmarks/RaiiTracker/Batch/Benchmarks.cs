using BenchmarkDotNet.Attributes;
using TedToolkit.Raii;

// Time the complete lifetime. No array construction for the per-guard loop or direct params calls.
public class Cycles
{
    private const int Count = 16384;
    private readonly RaiiGuard[] roots = new RaiiGuard[4096];
    private readonly IRaiiGuard[] guards = new IRaiiGuard[4096];
    private readonly RaiiGuardEntry[] entries = new RaiiGuardEntry[4096];

    [ParamsAllValues] public Policy Policy { get; set; }
    [Params(8, 32, 256, 4096)] public int Size { get; set; }

    [Benchmark(OperationsPerInvoke = Count)]
    public void Lifetime()
    {
        for (int j = 0; j < Count; j += Size)
        {
            var owner = Inputs.Create(Policy, true);
            if (owner is PreviousTracker old)
            {
                for (int i = 0; i < Size; i++) old.Track(roots[i] = RaiiGuard.Defer(static () => { }));
            }
            else
            {
                var tracker = (RaiiTracker)owner;
                if (Policy == Policy.Single)
                {
                    for (int i = 0; i < Size; i++) tracker.Track(roots[i] = RaiiGuard.Defer(static () => { }));
                }
                else if (Policy < Policy.CAll)
                {
                    for (int i = 0; i < Size; i++) guards[i] = RaiiGuard.Defer(static () => { });
                    if (!tracker.TryTrackRangeCore(guards.AsSpan(0, Size), out _, Inputs.Chunk(Policy))) throw new Exception();
                }
                else
                {
                    for (int i = 0; i < Size; i++) entries[i] = RaiiGuard.Defer(static () => { });
                    if (!tracker.TryTrackEntriesCore(entries.AsSpan(0, Size), out _, Inputs.Chunk(Policy))) throw new Exception();
                }
            }
            owner.DisposeAsync().GetAwaiter().GetResult();
        }
        GC.KeepAlive(this);
    }
}

public class Contention
{
    private const int Count = 16384, Width = 4;
    private readonly Thread[] threads = new Thread[Width];
    private readonly Barrier barrier = new(Width + 1);
    private Inputs input = null!;
    private AsyncRaiiGuard[] owners = null!;
    private bool shared, stop;
    private Exception? failure;
    [ParamsAllValues] public Policy Policy { get; set; }
    [Params(32, 4096)] public int Size { get; set; }

    [GlobalSetup]
    public void Start()
    {
        for (int i = 0; i < Width; i++)
        {
            int id = i;
            threads[i] = new Thread(() => Work(id)) { IsBackground = true };
            threads[i].Start();
        }
    }

    [IterationSetup]
    public void Prepare()
    {
        input = new Inputs(Count, "Sync");
        owners = new AsyncRaiiGuard[Count / Size];
        for (int i = 0; i < owners.Length; i++) owners[i] = Inputs.Create(Policy, true);
    }

    internal bool PinThreads { get; init; }

    private void Work(int id)
    {
        if (PinThreads) Repeat.Pin(2 + id * 2);
        while (true)
        {
            barrier.SignalAndWait();
            if (stop) return;
            try
            {
                var n = shared ? Size / Width : Size;
                int start = id * (Count / Width);
                for (int i = 0; i < Count / Width; i += n)
                    input.Register(owners[shared ? i / n : (start + i) / n], Policy, start + i, n);
            }
            catch (Exception e) { Interlocked.CompareExchange(ref failure, e, null); }
            barrier.SignalAndWait();
        }
    }

    [Benchmark(OperationsPerInvoke = Count)] public void Shared() => Measure(true);
    [Benchmark(OperationsPerInvoke = Count)] public void Independent() => Measure(false);

    private void Measure(bool share)
    {
        shared = share;
        barrier.SignalAndWait();
        barrier.SignalAndWait();
        if (failure != null) throw failure;
    }

    [IterationCleanup]
    public void Cleanup()
    {
        foreach (var owner in owners) owner.DisposeAsync().GetAwaiter().GetResult();
        input.Verify();
    }

    [GlobalCleanup]
    public void Shutdown()
    {
        stop = true;
        barrier.SignalAndWait();
        foreach (var thread in threads) thread.Join();
        barrier.Dispose();
    }
}
