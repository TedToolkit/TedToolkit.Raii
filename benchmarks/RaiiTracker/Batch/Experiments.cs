using System.Diagnostics;
using System.Runtime.CompilerServices;
using TedToolkit.Raii;

internal static class Experiments
{
    internal static void Run(string stage, string folder)
    {
        if (stage == "Repeat") { Repeat.Run(folder); return; }
        if (stage == "Check") { Check.Run(folder); return; }
        if (stage != "Pairs") throw new ArgumentException(nameof(stage));
        using var file = new StreamWriter(Path.Combine(folder, "Pairs.csv"));
        file.WriteLine("scenario,size,finalizer,policy,round,ns,bytes");
        var policies = Enum.GetValues<Policy>();
        foreach (bool enabled in new[] { true, false })
        foreach (string kind in new[] { "Sync", "Mixed", "Async", "Custom", "Churn", "Params" })
        {
            int[] sizes = kind switch
            {
                "Sync" => [1, 2, 3, 4, 8, 16, 31, 32, 33, 64, 128, 256, 4096],
                "Params" => [4],
                _ => [32, 33, 256, 4096]
            };
            foreach (int size in sizes)
            {
                // A complete rotation balances position in the round, including GC effects.
                for (int round = -3; round < 12; round++)
                for (int k = 0; k < policies.Length; k++)
                {
                    Policy policy = policies[(k + round + policies.Length) % policies.Length];
                    if (kind == "Params" && policy is not (Policy.Before or Policy.Single or Policy.B32 or Policy.C32))
                        continue;
                    var (ns, bytes) = Sample(kind, size, enabled, policy);
                    if (round >= 0)
                        file.WriteLine($"{kind},{size},{(enabled ? "on" : "off")},{policy},{round},{ns:F5},{bytes:F5}");
                }
                file.Flush();
            }
        }
    }

    // Separate the cost of registration from guard construction and release. Dispose each
    // group before the next measurement to exercise the per-thread handle cache.
    private static (double, double) Sample(string kind, int size, bool enabled, Policy policy)
    {
        int groups = Math.Max(1, 2048 / size);
        var data = new Inputs(size * groups, kind);
        long ticks = 0, bytes = 0;
        for (int i = 0; i < data.Guards.Length; i += size)
        {
            var owner = Inputs.Create(policy, enabled);
            long before = GC.GetAllocatedBytesForCurrentThread();
            long t = Stopwatch.GetTimestamp();
            if (kind == "Params") Direct(owner, policy, data.Sync, i);
            else data.Register(owner, policy, i, size);
            ticks += Stopwatch.GetTimestamp() - t;
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            owner.DisposeAsync().GetAwaiter().GetResult();
        }
        data.Verify();
        return (ticks * 1e9 / Stopwatch.Frequency / data.Guards.Length, (double)bytes / data.Guards.Length);
    }

    // Keep params construction inside the timed call and compare it to straight-line Track.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Direct(AsyncRaiiGuard owner, Policy p, RaiiGuard[] items, int i)
    {
        var a = items[i]; var b = items[i + 1]; var c = items[i + 2]; var d = items[i + 3];
        if (owner is PreviousTracker old)
        {
            old.Track(a); old.Track(b); old.Track(c); old.Track(d);
            return;
        }
        var tracker = (RaiiTracker)owner;
        if (p == Policy.B32) tracker.TrackRange(a, b, c, d);
        else if (p == Policy.C32) tracker.TrackEntries(a, b, c, d);
        else { tracker.Track(a); tracker.Track(b); tracker.Track(c); tracker.Track(d); }
    }
}
