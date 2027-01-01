using BenchmarkDotNet.Attributes;
using TedToolkit.Raii;

// Same number of children and same total registrations. Share one tracker per group or
// give each worker its own. Construction and disposal are outside the timed interval.
public class Workers
{
    private const int Count = 16384;
    private const int Width = 4;
    private readonly Thread[] threads = new Thread[Width];
    private readonly RaiiGuard[] guards = new RaiiGuard[Count];
    private readonly Barrier barrier = new(Width + 1);
    private RaiiTracker[] trackers = [];
    internal static string? ContentionFile;
    private long before;
    private bool shared, stop;
    private Exception? failure;

    [Params(32, 4096)] public int Size { get; set; }
    [Params(true, false)] public bool Finalizer { get; set; }

    [GlobalSetup]
    public void Start()
    {
        for (var i = 0; i < Width; i++)
        {
            var id = i;
            threads[i] = new Thread(() => Worker(id)) { IsBackground = true };
            threads[i].Start();
        }
    }

    private void Worker(int id)
    {
        while (true)
        {
            barrier.SignalAndWait();
            if (stop) return;
            try
            {
                int size = Size;
                int start = id * (Count / Width);
                for (int j = 0; j < Count / Width; j++)
                {
                    var slot = shared ? j / (size / Width) : (start + j) / size;
                    trackers[slot].Track(guards[start + j]);
                }
            }
            catch (Exception e) { Interlocked.CompareExchange(ref failure, e, null); }
            barrier.SignalAndWait();
        }
    }

    [IterationSetup]
    public void Prepare()
    {
        trackers = new RaiiTracker[Count / Size];
        for (var i = 0; i < trackers.Length; i++) trackers[i] = new(Finalizer);
        for (var i = 0; i < Count; i++) guards[i] = RaiiGuard.Defer(static () => { });
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public void Shared() => Register(true);

    [Benchmark(OperationsPerInvoke = Count)]
    public void Independent() => Register(false);

    private void Register(bool share)
    {
        // This process-wide counter includes the harness. Compare with Independent.
        before = Monitor.LockContentionCount;
        shared = share;
        barrier.SignalAndWait();
        barrier.SignalAndWait();
        if (failure != null) throw new InvalidOperationException("Worker failed", failure);
    }

    [IterationCleanup]
    public void Verify()
    {
        var delta = Monitor.LockContentionCount - before;
        if (ContentionFile is not null)
            File.AppendAllText(ContentionFile, $"{(shared ? "Shared" : "Independent")},{Size},{Finalizer},{delta}" + Environment.NewLine);
        foreach (var tracker in trackers) tracker.DisposeAsync().GetAwaiter().GetResult();
        if (guards.Any(g => !g.IsDisposed)) throw new InvalidOperationException("Lost registration");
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

