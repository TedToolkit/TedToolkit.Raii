using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using TedToolkit.Raii;

class Verify
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Abandon(RaiiGuard first, AsyncRaiiGuard last, bool enabled, bool batch)
    {
        var tracker = new RaiiTracker(enabled);
        if (batch)
        {
            IRaiiGuard[] children = new IRaiiGuard[65];
            Array.Fill(children, first);
            children[^1] = last;
            tracker.TrackRange(children);
            return;
        }
        for (int j = 0; j < 64; j++) tracker.Track(first);
        tracker.Track(last);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference Orphan(RaiiTracker tracker, bool batch)
    {
        var child = RaiiGuard.Defer(static () => { });
        if (batch) tracker.TrackRange(child); else tracker.Track(child);
        return new WeakReference(child);
    }

    static int Main(string[] args)
    {
        bool batch = args.Contains("--batch");
        int pass = 0, off = 0, weak = 0;
        const int n = 500;
        for (int j = 0; j < 10; j++)
        {
            var values = new int[n / 10];
            var first = new RaiiGuard[values.Length];
            var last = new AsyncRaiiGuard[values.Length];
            var disabled = new RaiiGuard[values.Length];
            var dead = new WeakReference[values.Length];
            var live = new RaiiTracker();
            for (int i = 0; i < values.Length; i++)
            {
                int k = i;
                first[i] = RaiiGuard.Defer(() => values[k] = values[k] * 10 + 1);
                last[i] = AsyncRaiiGuard.Defer(async () => { await Task.Yield(); values[k] = values[k] * 10 + 2; });
                disabled[i] = RaiiGuard.Defer(static () => { });
                dead[i] = Orphan(live, batch);
                Abandon(disabled[i], AsyncRaiiGuard.Defer(static () => default), false, batch);
                Abandon(first[i], last[i], true, batch);
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            for (int i = 0; i < values.Length; i++)
            {
                if (first[i].IsDisposed && last[i].IsDisposed && values[i] == 21) pass++;
                if (!disabled[i].IsDisposed) off++;
                disabled[i].Dispose();
                if (!dead[i].IsAlive) weak++;
            }
            live.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        Console.WriteLine($"{RuntimeInformation.FrameworkDescription} DynamicCode={RuntimeFeature.IsDynamicCodeSupported} enabledLifo={pass}/{n}, disabledSkipped={off}/{n}, orphanCollected={weak}/{n}");
        return pass == n && off == n && weak == n ? 0 : 1;
    }
}
