using System.Diagnostics;
using TedToolkit.Raii;

// The existing suite measures TrackRange. This probe isolates the original Track API,
// including construction, collection of overflow handles and successful cleanup.
internal static class Lifetime
{
    private sealed class Plain : RaiiGuard
    {
        protected override void Exit() { }
    }

    private static readonly (string Name, Func<AsyncRaiiGuard> New, Action<AsyncRaiiGuard, Plain[], int, int> Add)[] Cases =
    [
        ("Development", static () => new DevelopmentTracker(), static (t, a, start, end) =>
        {
            var tracker = (DevelopmentTracker)t;
            for (int i = start; i < end; i++) tracker.Track(a[i]);
        }),
        ("Duo", static () => new DuoTracker(), static (t, a, start, end) =>
        {
            var tracker = (DuoTracker)t;
            for (int i = start; i < end; i++) tracker.Track(a[i]);
        }),
        ("Prior", static () => new PriorTracker(), static (t, a, start, end) =>
        {
            var tracker = (PriorTracker)t;
            for (int i = start; i < end; i++) tracker.Track(a[i]);
        }),
        ("Eager", static () => new EagerTracker(), static (t, a, start, end) =>
        {
            var tracker = (EagerTracker)t;
            for (int i = start; i < end; i++) tracker.Track(a[i]);
        }),
        ("Split", static () => new SplitTracker(), static (t, a, start, end) =>
        {
            var tracker = (SplitTracker)t;
            for (int i = start; i < end; i++) tracker.Track(a[i]);
        }),
        ("Package", static () => new PackageTracker(), static (t, a, start, end) =>
        {
            var tracker = (PackageTracker)t;
            for (int i = start; i < end; i++) tracker.Track(a[i]);
        }),
    ];

    public static void Run(string dir)
    {
        using var file = File.CreateText(Path.Combine(dir, "cycle.csv"));
        file.WriteLine("size,policy,round,ns,track,dispose,bytes");
        foreach (int n in new[] { 0, 1, 4, 32, 33, 128, 4096 })
        {
            int groups = Math.Clamp(8192 / Math.Max(n, 1), 2, 4096);
            var children = new Plain[groups * n];
            for (int round = -8; round < 24; round++)
            for (int j = 0; j < Cases.Length; j++)
            {
                int k = (j + round + 8) % Cases.Length;
                var c = Cases[(round & 1) == 0 ? k : Cases.Length - 1 - k];
                for (int i = 0; i < children.Length; i++) children[i] = new Plain();
                long track = 0, dispose = 0;
                long allocation = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < groups; i++)
                {
                    var owner = c.New();
                    long before = Stopwatch.GetTimestamp();
                    if (n != 0) c.Add(owner, children, i * n, (i + 1) * n);
                    long middle = Stopwatch.GetTimestamp();
                    owner.DisposeAsync().GetAwaiter().GetResult();
                    long after = Stopwatch.GetTimestamp();
                    track += middle - before;
                    dispose += after - middle;
                }
                long ticks = Stopwatch.GetTimestamp() - start;
                long bytes = GC.GetAllocatedBytesForCurrentThread() - allocation;
                foreach (var child in children)
                    if (!child.IsDisposed) throw new Exception("Missing cleanup");
                if (round < 0) continue;
                double scale = 1e9 / Stopwatch.Frequency / groups;
                file.WriteLine($"{n},{c.Name},{round},{ticks*scale:F3},{track*scale:F3},{dispose*scale:F3},{(double)bytes/groups:F3}");
            }
        }
    }
}
