using TedToolkit.Raii;

// Use only public package APIs, including in the trimmed native executable.
internal static class RecoveryChecks
{
    internal static async Task Run()
    {
        await RetryPendingExit(32);
        await RetryPendingExit(64);
        foreach(int start in new[]{0, 30, 31, 32, 64, 4095})
            await ScanTransition(start);
        foreach (int threshold in new[] { 32, 64, 128, 256, 4096 })
            await RetryScan(threshold);
        foreach (int n in new[] { 1, 4, 5, 32, 33, 64, 65, 1 })
            await PrimaryAfterSkips(n);
        await GrowDuringScan();
        await Reenter(false);
        await Reenter(true);
        await ScanAndAppend(32);
        await ScanAndAppend(64);
        await FillBeforeScan(32);
        await FillBeforeScan(64);
        foreach (int n in new[] { 8, 0, 31, 32, 33, 1, 63, 64, 65, 129 })
            await Mixed(n);
        foreach (int threshold in new[] { 64, 128 })
        foreach (int kept in new[] { 0, 1, 31, 32, 33, 36, 37, 64, 65, 128 })
            if (kept <= threshold)
            {
                await Refill(threshold, kept);
                await Refill(threshold, kept, scalarFirst: true);
            }
        foreach (var n in new[] { 0, 1, 2, 15, 31, 32, 33, 63 })
            await DeferredPrefix(n);
        using var first = new Probe();
        using var bad = new Probe();
        await Retry(first, bad);
    }

    private static async Task RetryPendingExit(int threshold)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        var pending = AsyncRaiiGuard.Defer(() => ++attempts == 1 ? new ValueTask(gate.Task) : default);
        using var filler = NewGuard();
        await using (var owner = new RaiiTracker(false))
        {
            for (int i = 1; i < threshold; i++)
                owner.Track(filler);
            owner.Track(pending);
            var exit = pending.DisposeAsync();
            // The next append scans the pending guard in the last primary or overflow slot.
            try
            {
                owner.Track(filler);
            }
            finally
            {
                gate.SetException(new FormatException());
            }
            try
            {
                await exit;
                throw new Exception("Expected the first cleanup to fail");
            }
            catch (FormatException) { }
        }

        if (attempts != 2 || !pending.IsDisposed)
            throw new Exception("Compaction dropped a pending asynchronous cleanup");
    }

    private static async Task RetryScan(int threshold)
    {
        using var probe = new Probe();
        await using var owner = new RaiiTracker(false);
        var items = new IRaiiGuard[threshold + 1];
        for (int i = 0; i < items.Length; i++)
            items[i] = i == threshold - 1 ? probe : i % 2 == 0 ? NewGuard() : NewAsyncGuard();
        owner.TrackRange(items.AsSpan(0, threshold));
        ((RaiiGuard)items[threshold / 2]).Dispose();
        var fault = new ScanFault();
        probe.OnRead = fault.Read;
        int count = -1;
        try
        {
            owner.TryTrackRange(items.AsSpan(threshold), out count);
            throw new Exception("Custom getter bypassed during scan");
        }
        catch (FormatException) when (count == 0) { }
        if (!owner.TryTrackRange(items.AsSpan(threshold), out count) || count != 1 || fault.Reads != 2)
            throw new Exception("Scan retry lost progress");
        probe.OnRead = null;
        GC.KeepAlive(items);
    }

    private static async Task ScanTransition(int start)
    {
        int n = start < 128 ? 128 : 8192;
        var first = new Probe();
        using var second = new Probe();
        var items = new IRaiiGuard[n+1];
        for(int i=0; i<=n; i++)
            items[i] = i==start ? first : i==start+1 ? second : i%2==0 ? NewGuard() : NewAsyncGuard();
        await using(var owner = new RaiiTracker(false))
        {
            owner.TrackRange(items.AsSpan(0,n));
            int visits=0;
            first.OnRead=()=>visits=10*visits+1;
            second.OnRead=()=>visits=10*visits+2;
            first.Dispose();
            await ((AsyncRaiiGuard)items[n-1]).DisposeAsync();
            if(!owner.TryTrackRange(items.AsSpan(n),out int count) || count!=1 || visits!=12)
                throw new Exception("Repeated or skipped getter across scan transition");
            second.OnRead=null;
        }
        foreach(var item in items) if(!item.IsDisposed) throw new Exception("Lost item after transition");
    }

    private sealed class ScanFault
    {
        public int Reads { get; private set; }
        public void Read()
        {
            if (++Reads == 1) throw new FormatException();
        }
    }

    private static AsyncRaiiGuard NewAsyncGuard() => AsyncRaiiGuard.Defer(static () => default);

    private static async Task PrimaryAfterSkips(int count)
    {
        var skipped = NewGuard();
        skipped.Dispose();
        using var sibling = NewGuard();
        var input = new IRaiiGuard[count + 4];
        input[1] = skipped;
        for (int i = 0; i < count; i++) input[i + 2] = NewGuard();
        input[^1] = sibling;
        await using (var other = new RaiiTracker(false))
        {
            await using (var owner = new RaiiTracker(false))
            {
                input[0] = owner;
                int processed = -1;
                try
                {
                    owner.TryTrackRange(input, out processed);
                    throw new Exception("Missing invalid tail");
                }
                catch (ArgumentNullException ex) when (ex.ParamName == "guards" && processed == count + 2) { }
                other.Track(sibling);
            }
            for (int i = 0; i < count; i++)
                if (!input[i + 2].IsDisposed) throw new Exception("Lost a primary or overflow slot");
            if (sibling.IsDisposed) throw new Exception("Overlapping owners shared a slot");
        }
        if (!sibling.IsDisposed) throw new Exception("Lost sibling registration");
        GC.KeepAlive(input);
    }

    private static RaiiGuard NewGuard() => RaiiGuard.Defer(static () => { });

    private static async Task GrowDuringScan()
    {
        using var probe = new Probe();
        var items = Enumerable.Range(0, 161)
            .Select(i => i == 32 ? (IRaiiGuard)probe : RaiiGuard.Defer(static () => { })).ToArray();
        await using (var owner = new RaiiTracker(false))
        {
            owner.TrackRange(items.AsSpan(0, 64));
            for (int i = 0; i < 32; i++) ((RaiiGuard)items[i]).Dispose();
            probe.OnRead = () =>
            {
                probe.OnRead = null;
                owner.TrackRange(items.AsSpan(64, 96));
            };
            if (!owner.TryTrackRange(items.AsSpan(160), out int count) || count != 1)
                throw new Exception("Wrong progress after overflow growth during a scan");
        }
        if (items.Any(g => !g.IsDisposed)) throw new Exception("Lost a guard during overflow growth");
    }

    private static async Task Mixed(int n)
    {
        var items = new IRaiiGuard[n];
        int next = n;
        void Take(int index)
        {
            if (--next != index) throw new Exception("Mixed registration order");
        }
        for (int i = 0; i < n; i++)
            items[i] = (i & 1) == 0 ? RaiiGuard.Defer(i, Take) :
                AsyncRaiiGuard.Defer(i, j => { Take(j); return default; });
        await using (var owner = new RaiiTracker(false))
        {
            if (!owner.TryTrackRange(items, out int count) || count != n ||
                !owner.TryTrackRange([owner], out _)) throw new Exception("Mixed registration progress");
        }
        if (next != 0) throw new Exception("Mixed registration lost a guard");
        GC.KeepAlive(items);
    }

    private static async Task Refill(int threshold, int kept, bool scalarFirst = false)
    {
        int next = threshold + 65;
        var items = new IRaiiGuard[next];
        for (int i = 0; i < items.Length; i++)
            items[i] = i < threshold - kept ? RaiiGuard.Defer(static () => { }) :
                RaiiGuard.Defer(i, index =>
                {
                    if (--next != index) throw new Exception("Wrong order after compaction");
                });
        await using (var owner = new RaiiTracker(false))
        {
            owner.TrackRange(items.AsSpan(0, threshold));
            for (int i = 0; i < threshold - kept; i++) ((RaiiGuard)items[i]).Dispose();
            if (scalarFirst && !owner.TryTrack((RaiiGuard)items[threshold]))
                throw new Exception("Rejected scalar append during compaction");
            int start = threshold + (scalarFirst ? 1 : 0);
            if (!owner.TryTrackRange(items.AsSpan(start), out int count) || count != items.Length - start)
                throw new Exception("Wrong progress after refilling primary slots");
        }
        if (next != threshold - kept) throw new Exception("Lost a live handle");
        GC.KeepAlive(items);
    }

    private static async Task FillBeforeScan(int threshold)
    {
        using var probe = new Probe();
        using var nested = new Probe();
        await using var last = AsyncRaiiGuard.Defer(static () => default);
        var prefix = Enumerable.Range(1, threshold - 1).Select(_ => RaiiGuard.Defer(static () => { })).ToArray();
        await using (var owner = new RaiiTracker(false))
        {
            owner.TrackRange(prefix);
            probe.OnRead = () =>
            {
                probe.OnRead = null;
                owner.TrackRange(nested);
            };
            if (!owner.TryTrackRange([owner, probe, last], out int count) || count != 3)
                throw new Exception("Wrong progress after nested registration");
        }
        if (!nested.IsDisposed || !probe.IsDisposed || !last.IsDisposed || prefix.Any(g => !g.IsDisposed))
            throw new Exception("A nested registration was overwritten");
    }

    private static async Task ScanAndAppend(int threshold)
    {
        using var probe = new Probe();
        using var nested = new Probe();
        using var outer = RaiiGuard.Defer(static () => { });
        await using var last = AsyncRaiiGuard.Defer(static () => default);
        var items = new IRaiiGuard[threshold];
        for (int i = 0; i < items.Length - 1; i++) items[i] = RaiiGuard.Defer(static () => { });
        items[^1] = probe;
        await using (var owner = new RaiiTracker(false))
        {
            owner.TrackRange(items);
            ((RaiiGuard)items[0]).Dispose();
            probe.OnRead = () =>
            {
                probe.OnRead = null;
                owner.TrackRange(nested);
            };
            if (!owner.TryTrackRange([owner, items[0], outer, last], out int count) || count != 4)
                throw new Exception("Wrong progress after compaction");
        }
        if (!nested.IsDisposed || !outer.IsDisposed || !last.IsDisposed || items.Any(g => !g.IsDisposed))
            throw new Exception("Compaction lost a registration");
    }

    private static async Task DeferredPrefix(int n)
    {
        await using var owner = new RaiiTracker(false);
        using var probe = new Probe();
        using var replacement = new Probe();
        var input = new IRaiiGuard[n + 3];
        int released = 0, reads = 0;
        for (int i = 0; i < n; i++)
            input[i] = i % 2 == 0 ? RaiiGuard.Defer(() => released++) :
                AsyncRaiiGuard.Defer(() => { released++; return default; });
        input[n] = probe;
        probe.OnRead = () => { reads++; input[n + 1] = replacement; };
        int count = 0;
        try
        {
            owner.TryTrackRange(input, out count);
            throw new Exception("Missing null failure");
        }
        // At 32 and 64 entries, compaction reads the probe a second time.
        catch (ArgumentNullException ex) when (ex.ParamName == "guards" && count == n + 2 && reads == (n is 31 or 63 ? 2 : 1)) { }
        probe.OnRead = null;
        await owner.DisposeAsync();
        if (!replacement.IsDisposed || released != n) throw new Exception("Lost accepted prefix");
        GC.KeepAlive(input);
    }

    private static async Task Reenter(bool pending)
    {
        await using var owner = new RaiiTracker(false);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var blocker = AsyncRaiiGuard.Defer(() => new ValueTask(gate.Task));
        if (pending) owner.Track(blocker);
        using var child = new Probe();
        Task? cleanup = null;
        child.OnRead = () => cleanup = owner.DisposeAsync().AsTask();
        try
        {
            if (owner.TryTrackRange([child], out int n) || n != 0)
                throw new Exception("Accepted a guard after reentrant disposal");
            if (owner.TryTrackRange([owner], out int self) || self != 0)
                throw new Exception("Counted self after reentrant disposal");
        }
        catch { gate.TrySetResult(); throw; }
        gate.SetResult();
        await cleanup!;
        if (child.IsDisposed || !owner.IsDisposed) throw new Exception("Reentrant ownership");
    }

    private static async Task Retry(Probe first, Probe bad)
    {
        var retry = new RaiiTracker(false);
        retry.TrackRange(first, bad, bad);
        int reads = 0;
        bad.OnRead = () => { reads++; throw new FormatException(); };
        try
        {
            await retry.DisposeAsync();
            throw new Exception("Lost getter failure");
        }
        catch (FormatException) { }
        if (!first.IsDisposed || bad.IsDisposed || reads != 1) throw new Exception("Invalid retry set");
        bad.OnRead = null;
        // This is an explicit retry after the first release threw.
#pragma warning disable TAL001
        await retry.DisposeAsync();
#pragma warning restore TAL001
        if (!bad.IsDisposed) throw new Exception("Missed failed guard");
    }

    private sealed class Probe : RaiiGuard, IRaiiGuard
    {
        public Action? OnRead { get; set; }
        bool IRaiiGuard.IsDisposed { get { OnRead?.Invoke(); return IsDisposed; } }
        protected override void Exit() { }
    }
}
