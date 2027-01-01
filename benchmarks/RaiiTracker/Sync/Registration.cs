using System.Runtime.CompilerServices;

namespace TedToolkit.Raii;

// Applied only to the four sealed factory implementations in the experimental build.
// No marker fields, per-type caches, thread statics or separate lock objects.
internal interface ITrackerLeaf;

public sealed partial class RaiiTracker
{
    // +N: idle threshold. 0: one CAS owner, threshold held on its stack.
    // -N: Monitor owns the threshold. D4 can keep this mode permanently.
    // A positive threshold is published only after the final access to shared storage.
    private bool TryTrackCore(IRaiiGuard guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        var observed = Volatile.Read(ref _compactionThreshold);
        if (guard is ITrackerLeaf)
        {
#if CAS_C
            // Competing leaf writers serialize by CAS. Never spin on a callback.
            var spinner = new SpinWait();
            while (observed >= 0)
            {
                if (observed > 0 && Interlocked.CompareExchange(ref _compactionThreshold, 0, observed) == observed)
                {
                    try
                    {
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (guard.IsDisposed) return true;
                        // Compaction can inspect arbitrary guards, so hand off before it starts.
                        if (_count >= observed) break;
                        _entries.Add(_count, guard);
                        _count++;
                        return true;
                    }
                    finally
                    {
                        Volatile.Write(ref _compactionThreshold, observed);
                    }
                }
                spinner.SpinOnce();
                observed = Volatile.Read(ref _compactionThreshold);
            }
#else
            // D4 attempts exactly once. The first slot, growth and cold slots use the monitor.
            if (observed == INITIAL_COMPACTION_THRESHOLD)
            {
                observed = Interlocked.CompareExchange(ref _compactionThreshold, 0, INITIAL_COMPACTION_THRESHOLD);
                if (observed == INITIAL_COMPACTION_THRESHOLD)
                {
                    try
                    {
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (guard.IsDisposed) return true;
                        if (_count > 0 && _entries.IsWarm(_count))
                        {
                            _entries.Add(_count, guard);
                            _count++;
                            return true;
                        }
                    }
                    finally
                    {
                        Volatile.Write(ref _compactionThreshold, INITIAL_COMPACTION_THRESHOLD);
                    }
                }
            }
#endif
        }
        return TrackUnderMonitor(guard, observed <= 0);
    }

    // Called only under the stable per-tracker monitor. A negative value here means
    // re-entry or permanent promotion. Never reopen a gate owned by an outer frame.
    private bool CloseGate(bool contention)
    {
        var spinner = new SpinWait();
        while (true)
        {
            var threshold = Volatile.Read(ref _compactionThreshold);
            if (threshold < 0) return false;
            if (threshold > 0 &&
                Interlocked.CompareExchange(ref _compactionThreshold, -threshold, threshold) == threshold)
            {
#if D4
                return !contention;
#else
                return true;
#endif
            }
            contention = true;
            spinner.SpinOnce();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TrackUnderMonitor(IRaiiGuard guard, bool contention)
    {
        var taken = false;
        try
        {
#if D4
            Monitor.TryEnter(_entries, ref taken);
            if (!taken)
            {
                contention = true;
                Monitor.Enter(_entries, ref taken);
            }
#else
            Monitor.Enter(_entries, ref taken);
#endif
            var reopen = CloseGate(contention);
            try
            {
                if (State != RaiiGuardState.Active || _count < 0) return false;
                if (ReferenceEquals(guard, this) || guard.IsDisposed) return true;
                if (_count >= -_compactionThreshold)
                {
                    _entries.Compact(ref _count);
                    var doubled = _count <= int.MaxValue / 2 ? _count * 2 : int.MaxValue;
                    _compactionThreshold = -Math.Max(INITIAL_COMPACTION_THRESHOLD, doubled);
                }
                _entries.Add(_count, guard);
                _count++;
                return true;
            }
            finally
            {
                if (reopen) Volatile.Write(ref _compactionThreshold, -_compactionThreshold);
            }
        }
        finally
        {
            if (taken) Monitor.Exit(_entries);
        }
    }

    private int SnapshotCount()
    {
        lock (_entries)
        {
            // The base guard publishes Disposing before entering this fence. On rollback
            // it publishes Active only after compacting all failures.
            var reopen = CloseGate(false);
            var count = _count;
            if (reopen) Volatile.Write(ref _compactionThreshold, -_compactionThreshold);
            return count;
        }
    }
}
