using TedToolkit.Raii;

// Use one representation for all workloads. Construct both input buffers outside registration timing.
public enum Policy { Before, Single, BAll, B16, B32, B64, B128, CAll, C16, C32, C64, C128 }

internal sealed class Inputs
{
    internal readonly IRaiiGuard[] Guards;
    internal readonly RaiiGuardEntry[] Entries;
    internal readonly RaiiGuard[] Sync;
    internal readonly bool Mixed;

    internal Inputs(int n, string kind)
    {
        Guards = new IRaiiGuard[n];
        Entries = new RaiiGuardEntry[n];
        Sync = new RaiiGuard[n];
        Mixed = kind is "Mixed" or "Async";
        for (int i = 0; i < n; i++)
        {
            if (kind == "Async" || kind == "Mixed" && i % 2 == 1)
            {
                var g = AsyncRaiiGuard.Defer(static () => default);
                Guards[i] = g;
                Entries[i] = g;
            }
            else
            {
                var g = kind == "Custom" ? new Custom() : RaiiGuard.Defer(static () => { });
                Guards[i] = Sync[i] = g;
                Entries[i] = g;
                if (kind == "Churn" && i % 4 != 0) g.Dispose();
            }
        }
    }

    private sealed class Custom : RaiiGuard { protected override void Exit() { } }

    internal static int Chunk(Policy policy) => policy switch
    {
        Policy.BAll or Policy.CAll => int.MaxValue,
        Policy.B16 or Policy.C16 => 16,
        Policy.B32 or Policy.C32 => 32,
        Policy.B64 or Policy.C64 => 64,
        Policy.B128 or Policy.C128 => 128,
        _ => 1
    };

    internal static AsyncRaiiGuard Create(Policy policy, bool finalizer) =>
        policy == Policy.Before ? new PreviousTracker(finalizer) : new RaiiTracker(finalizer);

    internal void Register(AsyncRaiiGuard owner, Policy policy, int offset, int count)
    {
        if (policy == Policy.Before)
        {
            var old = (PreviousTracker)owner;
            if (!Mixed)
                foreach (var child in Sync.AsSpan(offset, count)) old.Track(child);
            else
                foreach (var child in Guards.AsSpan(offset, count))
                    if (child is RaiiGuard sync) old.Track(sync); else old.Track((AsyncRaiiGuard)child);
            return;
        }
        var tracker = (RaiiTracker)owner;
        if (policy == Policy.Single)
        {
            if (!Mixed)
                foreach (var child in Sync.AsSpan(offset, count)) tracker.Track(child);
            else
                foreach (var child in Guards.AsSpan(offset, count))
                    if (child is RaiiGuard sync) tracker.Track(sync); else tracker.Track((AsyncRaiiGuard)child);
            return;
        }
        var ok = policy < Policy.CAll
            ? tracker.TryTrackRangeCore(Guards.AsSpan(offset, count), out int done, Chunk(policy))
            : tracker.TryTrackEntriesCore(Entries.AsSpan(offset, count), out done, Chunk(policy));
        if (!ok || done != count) throw new InvalidOperationException("Lost registration");
    }

    internal void Verify()
    {
        foreach (var guard in Guards)
            if (!guard.IsDisposed) throw new InvalidOperationException("Lost child");
    }
}
