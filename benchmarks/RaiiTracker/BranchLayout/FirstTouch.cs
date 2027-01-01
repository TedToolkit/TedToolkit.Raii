using System.Diagnostics;
using System.Runtime;
using TedToolkit.Raii;

internal static class FirstTouch
{
    public static void Main()
    {
        var guard = RaiiGuard.Defer(static () => { });
        IRaiiGuard[] items = [guard];
        var owner = new PackageTracker(false);
        var start = Stopwatch.GetTimestamp();
        bool ok = owner.TryTrackRange(items, out int count);
        long ticks = Stopwatch.GetTimestamp() - start;
        owner.DisposeAsync().GetAwaiter().GetResult();
        if (!ok || count != 1 || !guard.IsDisposed) throw new InvalidOperationException();
        var samples = new long[15];
        for (int pass = -8; pass < samples.Length; pass++)
        {
            long elapsed = 0;
            for (int i = 0; i < 4096; i++)
            {
                items[0] = RaiiGuard.Defer(static () => { });
                owner = new PackageTracker(false);
                start = Stopwatch.GetTimestamp();
                ok = owner.TryTrackRange(items, out count);
                elapsed += Stopwatch.GetTimestamp() - start;
                owner.DisposeAsync().GetAwaiter().GetResult();
                if (!ok || count != 1 || !items[0].IsDisposed) throw new InvalidOperationException();
            }
            if (pass < 0) Thread.Sleep(5);
            else samples[pass] = elapsed;
        }
        Array.Sort(samples);
#if OBSERVE_JIT
        GC.Collect();
        GC.WaitForPendingFinalizers();
        long heap = GC.GetTotalMemory(true);
        using var current = Process.GetCurrentProcess();
        current.Refresh();
        Console.WriteLine($"{GCSettings.IsServerGC},{heap},{current.WorkingSet64},{current.PrivateMemorySize64}");
#else
        Console.WriteLine($"{GCSettings.IsServerGC},{ticks * 1e6 / Stopwatch.Frequency:F3},{samples[7] * 1e9 / (Stopwatch.Frequency * 4096):F3}");
#endif
    }
}
