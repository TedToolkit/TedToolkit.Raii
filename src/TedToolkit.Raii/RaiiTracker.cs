// -----------------------------------------------------------------------
// <copyright file="RaiiTracker.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ConstrainedExecution;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace TedToolkit.Raii;

/// <summary>
/// Composable asynchronous RAII tracker that keeps weak references to tracked <see cref="RaiiGuard"/> and
/// <see cref="AsyncRaiiGuard"/> instances and disposes any surviving active guards in LIFO order upon disposal.
/// </summary>
/// <remarks>
/// Keep a strong reference to each guard until cleanup completes. A registration does not extend
/// the guard's lifetime. If cleanup fails, calling <see cref="AsyncRaiiGuard.DisposeAsync"/> again
/// retries the surviving guards that failed, in reverse registration order.
/// </remarks>
public sealed class RaiiTracker : AsyncRaiiGuard
{
    /// <summary>
    /// Bounds each registration chunk and its initial reservation. The first scan runs
    /// at this boundary so dead or disposed guards can make room before overflow.
    /// </summary>
    private const int PRIMARY_CAPACITY = 32;

    /// <summary>
    /// Stable lock and handle owner. Only its primary array can be returned to the cache.
    /// </summary>
    private readonly GuardEntries _entries = new();

    private int _count;

    private int _compactionThreshold = PRIMARY_CAPACITY;

    /// <summary>
    /// Initializes a new instance of the <see cref="RaiiTracker"/> class with finalizer fallback enabled.
    /// </summary>
    public RaiiTracker()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RaiiTracker"/> class with configurable finalizer fallback.
    /// </summary>
    /// <param name="enableFinalizer">Allow this tracker to attempt cleanup during finalization.
    /// Only guards still reachable at cleanup can be disposed. Each guard retains its own finalizer setting.</param>
    public RaiiTracker(bool enableFinalizer)
        : base(enableFinalizer)
    {
    }

    /// <summary>
    /// Tracks an existing <see cref="RaiiGuard"/> using a weak reference so it is disposed with this tracker if still alive and active.
    /// </summary>
    /// <param name="guard">The synchronous RAII guard to weakly track; the caller retains primary ownership.</param>
    /// <exception cref="ArgumentNullException"><paramref name="guard"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">This tracker is currently disposing or has already been disposed.</exception>
    public void Track(RaiiGuard guard)
    {
        ObjectDisposedException.ThrowIf(!TryTrackCore(guard), this);
    }

    /// <summary>
    /// Tracks an existing <see cref="AsyncRaiiGuard"/> using a weak reference so it is asynchronously disposed with this tracker if still alive and active.
    /// </summary>
    /// <param name="guard">The asynchronous RAII guard to weakly track; the caller retains primary ownership.</param>
    /// <exception cref="ArgumentNullException"><paramref name="guard"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">This tracker is currently disposing or has already been disposed.</exception>
    public void Track(AsyncRaiiGuard guard)
    {
        ObjectDisposedException.ThrowIf(!TryTrackCore(guard), this);
    }

    /// <summary>
    /// Attempts to track an existing <see cref="RaiiGuard"/> using a weak reference if this tracker is still active.
    /// </summary>
    /// <param name="guard">The synchronous RAII guard to weakly track; the caller retains primary ownership.</param>
    /// <returns><see langword="true"/> if the tracker is active and accepted the guard (or the guard is already disposed); <see langword="false"/> if the tracker is disposing or has already been disposed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="guard"/> is <see langword="null"/>.</exception>
    public bool TryTrack(RaiiGuard guard)
    {
        return TryTrackCore(guard);
    }

    /// <summary>
    /// Attempts to track an existing <see cref="AsyncRaiiGuard"/> using a weak reference if this tracker is still active.
    /// </summary>
    /// <param name="guard">The asynchronous RAII guard to weakly track; the caller retains primary ownership.</param>
    /// <returns><see langword="true"/> if the tracker is active and accepted the guard (or the guard is already disposed); <see langword="false"/> if the tracker is disposing or has already been disposed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="guard"/> is <see langword="null"/>.</exception>
    public bool TryTrack(AsyncRaiiGuard guard)
    {
        return TryTrackCore(guard);
    }

    /// <summary>
    /// Disposes all surviving active tracked guards in LIFO order.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous cleanup operation.</returns>
    /// <exception cref="AggregateException">More than one tracked guard threw an exception during disposal.</exception>
    protected override ValueTask ExitAsync()
    {
        int count;
        lock (_entries)
        {
            // A getter may re-enter this monitor. Close the write side before any
            // child can suspend cleanup, including during a compaction scan.
            count = _count;
            _count = -1;
            _compactionThreshold = PRIMARY_CAPACITY;
        }

        if (count == 0)
        {
            _entries.Dispose();
            return default;
        }

        return ReleaseAsync(count);
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Each failed child is retained once for retry while cleanup continues.")]
    [TedToolkit.Annotations.Lifetime.Release]
    private async ValueTask ReleaseAsync(int count)
    {
        List<Exception>? exceptions = null;
        List<int>? failed = null;
        for (var i = count - 1; i >= 0; i--)
        {
            var guard = _entries.GetTarget(i);
            if (guard is null || (failed is not null && _entries.Contains(failed, guard)))
            {
                continue;
            }

            try
            {
                if (guard.IsDisposed)
                {
                    continue;
                }

                if (guard is IAsyncDisposable asyncDisposable)
                {
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                }
                else if (guard is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
            catch (Exception exception)
            {
                // Reading the getter here could throw again and mask the original error.
                (exceptions ??= []).Add(exception);
                (failed ??= []).Add(i);
            }
        }

        if (failed is null)
        {
            _entries.RecyclePrimary(count);
            _entries.Dispose();
            return;
        }

        // Publish only after the weak retry list is complete. The base resets
        // State to Active when this attempt propagates its exception.
        Volatile.Write(ref _count, _entries.Compact(count, failed));
        if (exceptions!.Count == 1)
        {
            ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
        }

        throw new AggregateException(exceptions);
    }

    /// <summary>
    /// Weakly tracks synchronous and asynchronous guards in input order. Keep the guards alive
    /// for deterministic cleanup. An empty range does nothing. Earlier registrations survive
    /// any error, and concurrent writers can interleave between chunks.
    /// </summary>
    /// <remarks>
    /// Pass guards directly or supply an existing array or span. Each lock covers up to 32 inputs.
    /// Self references and guards already reporting disposal are skipped. Keep the input stable
    /// for the duration of the call.
    /// </remarks>
    /// <param name="guards">Instances of <see cref="RaiiGuard"/> or <see cref="AsyncRaiiGuard"/>.</param>
    /// <exception cref="ArgumentNullException">An element is null.</exception>
    /// <exception cref="ArgumentException">An element is not a supported guard.</exception>
    /// <exception cref="ObjectDisposedException">This tracker stopped accepting registrations.</exception>
#pragma warning disable RCS1231 // Span parameters are sliced by value. params also requires a by-value argument.
    public void TrackRange(params ReadOnlySpan<IRaiiGuard> guards)
    {
        ObjectDisposedException.ThrowIf(!TryTrackRange(guards, out _), this);
    }

    /// <summary>
    /// Processes guards in order until this tracker stops accepting registrations. An empty range
    /// succeeds. Earlier registrations survive any error. Concurrent writers may interleave.
    /// </summary>
    /// <remarks>
    /// The processed prefix counts inputs, including skipped entries. A rejected element is excluded.
    /// Invalid elements still throw when reached. Keep the input stable for the duration of the call.
    /// </remarks>
    /// <param name="guards">Instances of <see cref="RaiiGuard"/> or <see cref="AsyncRaiiGuard"/>.</param>
    /// <param name="processedCount">Length of the accepted prefix, including self and already disposed guards.</param>
    /// <returns>True if every element was processed. False if disposal prevented further registration.</returns>
    /// <exception cref="ArgumentNullException">An element is null.</exception>
    /// <exception cref="ArgumentException">An element is not a supported guard.</exception>
    public bool TryTrackRange(ReadOnlySpan<IRaiiGuard> guards, out int processedCount)
    {
        return RuntimeFeature.IsDynamicCodeSupported
            ? OptimizedRange(guards, out processedCount)
            : GenericRange(guards, out processedCount);
    }

    private bool GenericRange(ReadOnlySpan<IRaiiGuard> guards, out int processedCount)
    {
        // Native AOT can discard OptimizedRange and avoids creating RuntimeType objects.
        processedCount = 0;
        while (!guards.IsEmpty)
        {
            var chunk = guards[..Math.Min(guards.Length, PRIMARY_CAPACITY)];
            lock (_entries)
            {
                for (var i = 0; i < chunk.Length; i++, processedCount++)
                {
                    var guard = chunk[i];
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));
                    bool skip;
                    if (guard is RaiiGuard.DeferredGuard<Action> sync)
                    {
                        if (State != RaiiGuardState.Active)
                        {
                            return false;
                        }

                        skip = sync.IsDisposed;
                    }
                    else if (guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard)
                    {
                        if (State != RaiiGuardState.Active)
                        {
                            return false;
                        }

                        skip = asyncGuard.IsDisposed;
                    }
                    else
                    {
                        // Only an asynchronous guard can be this tracker.
                        if (guard is not RaiiGuard)
                        {
                            if (guard is not AsyncRaiiGuard)
                            {
                                ThrowUnsupportedGuard(nameof(guards));
                            }

                            if (ReferenceEquals(guard, this))
                            {
                                if (State != RaiiGuardState.Active)
                                {
                                    return false;
                                }

                                continue;
                            }
                        }

                        if (State != RaiiGuardState.Active)
                        {
                            return false;
                        }

                        skip = guard.IsDisposed;
                    }

                    if (!skip && !TryAppendLocked(guard, chunk.Length, i))
                    {
                        return false;
                    }
                }
            }

            guards = guards[chunk.Length..];
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool AppendMiss(int index, IRaiiGuard guard, int remaining)
    {
        if ((uint)index >= (uint)_compactionThreshold)
        {
            if (index < 0 || !CompactLocked())
            {
                return false;
            }

            index = _count;
        }

        // Keep the holder local across the AOT cache lookup and write. A scan can
        // replace its arrays, so only the holder is stable. The JIT can also enter
        // AddPrimary directly and therefore takes the cache inside that writer.
        var entries = _entries;
        if (index >= PRIMARY_CAPACITY)
        {
            entries.AddOverflow(index - PRIMARY_CAPACITY, guard);
        }
        else if (RuntimeFeature.IsDynamicCodeSupported || index != 0 || !entries.TryFirst(guard))
        {
            entries.AddPrimary(index, guard, remaining);
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool OptimizedRange(ReadOnlySpan<IRaiiGuard> guards, out int processedCount)
    {
        // Keep TrackRange and TryTrackRange on one copy of the profiled loop.
        processedCount = 0;
        while (!guards.IsEmpty)
        {
            var chunk = guards[..Math.Min(guards.Length, PRIMARY_CAPACITY)];
            lock (_entries)
            {
                // Only exact, validated, non-collectible types survive a callback.
                // Never cache a guard, a getter result or a future element of the span.
                Type? first = null;
                Type? second = null;
                var replaced = false;
                for (var index = 0; index < chunk.Length; index++)
                {
                    var guard = chunk[index];
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));

                    bool skip;
                    if (guard is RaiiGuard.DeferredGuard<Action> sync)
                    {
                        if (State != RaiiGuardState.Active)
                        {
                            return false;
                        }

                        skip = sync.IsDisposed;
                    }
                    else if (guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard)
                    {
                        if (State != RaiiGuardState.Active)
                        {
                            return false;
                        }

                        skip = asyncGuard.IsDisposed;
                    }
                    else
                    {
                        var key = guard.GetType();
                        if (!ReferenceEquals(key, first) && !ReferenceEquals(key, second))
                        {
                            // After the one replacement, the suffix owns validation
                            // of this miss. It never adds a type to either slot.
                            if (replaced)
                            {
                                if (!RemainingLocked(guard, chunk[(index + 1)..], ref processedCount))
                                {
                                    return false;
                                }

                                break;
                            }

                            if (guard is not RaiiGuard and not AsyncRaiiGuard)
                            {
                                ThrowUnsupportedGuard(nameof(guards));
                            }

                            if (!key.IsCollectible)
                            {
                                if (first is null)
                                {
                                    first = key;
                                }
                                else if (second is null)
                                {
                                    second = key;
                                }
                                else
                                {
                                    // Keep A when A, B, A settles into an A, C pair.
                                    second = key;
                                    replaced = true;
                                }
                            }
                        }

                        // Disposal publishes its state before it waits for this monitor.
                        if (State != RaiiGuardState.Active)
                        {
                            return false;
                        }

                        skip = ReferenceEquals(guard, this) || guard.IsDisposed;
                    }

                    if (!skip && !TryAppendLocked(guard, chunk.Length, index))
                    {
                        return false;
                    }

                    processedCount++;
                }
            }

            guards = guards[chunk.Length..];
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool RemainingLocked(IRaiiGuard current, ReadOnlySpan<IRaiiGuard> guards, ref int processedCount)
    {
        // Validate the current item and the rest in one loop.
        var index = 0;
        while (true)
        {
            if (current is not RaiiGuard and not AsyncRaiiGuard)
            {
                ThrowUnsupportedGuard(nameof(guards));
            }

            // The suffix excludes the first item, which is already in current.
            if (!TryTrackLocked(current, guards.Length + 1, index))
            {
                return false;
            }

            processedCount++;
            if ((uint)index >= (uint)guards.Length)
            {
                return true;
            }

            current = guards[index++];
            ArgumentNullException.ThrowIfNull(current, nameof(guards));
        }
    }

#pragma warning restore RCS1231

    [DoesNotReturn]
    private static void ThrowUnsupportedGuard(string paramName)
    {
        throw new ArgumentException("Each element must derive from RaiiGuard or AsyncRaiiGuard.", paramName);
    }

    private bool TryTrackCore(IRaiiGuard guard)
    {
        ArgumentNullException.ThrowIfNull(guard);

        lock (_entries)
        {
            return TryTrackLocked(guard);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryTrackLocked(IRaiiGuard guard, int length = 1, int position = 0)
    {
        if (State != RaiiGuardState.Active)
        {
            return false;
        }

        if (ReferenceEquals(guard, this) || guard.IsDisposed)
        {
            return true;
        }

        return TryAppendLocked(guard, length, position);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryAppendLocked(IRaiiGuard guard, int length, int position)
    {
        // Snapshot after the getter. A failed asynchronous release can publish a
        // retry count outside the monitor. Only a successful scan can reload it.
        var index = Volatile.Read(ref _count);
        if (!_entries.ReuseAt(index, guard))
        {
            // Primary slots are below every scan threshold. Bypass the extra
            // call on cold JIT registrations and keep the AOT loop compact.
            if (RuntimeFeature.IsDynamicCodeSupported && (uint)index < PRIMARY_CAPACITY)
            {
                _entries.AddPrimary(index, guard, length - position);
            }
            else if (!AppendMiss(index, guard, length - position))
            {
                return false;
            }
        }

        _count++;
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool CompactLocked()
    {
        // Nested registrations can append, but must not start another scan.
        // Keep the handles dense until the last user getter has returned.
        var count = _count;
        var nextThreshold = _compactionThreshold;
        _compactionThreshold = int.MaxValue;
        try
        {
            var holes = false;
            if (RuntimeFeature.IsDynamicCodeSupported)
            {
                // Keep the profiled JIT scan in one loop.
                for (var i = 0; i < count; i++)
                {
                    var guard = _entries.GetTarget(i);
                    if (guard is null)
                    {
                        holes = true;
                        continue;
                    }

                    var disposed = guard.IsDisposed;
                    if (Volatile.Read(ref _compactionThreshold) != int.MaxValue)
                    {
                        // A reentrant disposal took ownership, even if it later failed.
                        return false;
                    }

                    if (disposed)
                    {
                        _entries.Clear(i);
                        holes = true;
                    }
                }
            }
            else if (!_entries.Scan(count, ref _compactionThreshold, ref holes))
            {
                return false;
            }

            if (holes)
            {
                _count = _entries.Compact(_count);
            }

            var doubled = _count <= int.MaxValue / 2 ? _count * 2 : int.MaxValue;
            nextThreshold = Math.Max(PRIMARY_CAPACITY, doubled);
            return true;
        }
        finally
        {
            if (_compactionThreshold == int.MaxValue)
            {
                _compactionThreshold = nextThreshold;
            }
        }
    }

    /// <summary>
    /// Owns one weak handle per registration. Critical finalization keeps handles available to
    /// the tracker or its owner during ordinary finalization. Only the tracker invokes callbacks.
    /// </summary>
    private sealed class GuardEntries : CriticalFinalizerObject, IDisposable
    {
        private const int MINIMUM_PRIMARY_CAPACITY = 4;

        private const int INITIAL_OVERFLOW_CAPACITY = 4;

        /// <summary>
        /// Each thread owns a separate finalizable holder. Only the primary array changes hands.
        /// </summary>
        [ThreadStatic]
        private static GuardEntries? _cache;

#if NET10_0_OR_GREATER
        private WeakGCHandle<IRaiiGuard>[] _handles = [];
        private WeakGCHandle<IRaiiGuard>[] _overflow = [];
#else
        private GCHandle[] _handles = [];
        private GCHandle[] _overflow = [];
#endif

        ~GuardEntries()
        {
            ReleaseHandles();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void AddPrimary(int index, IRaiiGuard guard, int remaining)
        {
            if (RuntimeFeature.IsDynamicCodeSupported && index == 0 && TryFirst(guard))
            {
                return;
            }

            if (index == _handles.Length)
            {
                // Only the first live append on a cache miss uses the chunk length.
                // A later getter can change any remaining input, so never inspect it here.
                var capacity = index == 0 ? PrimarySize(remaining) : index * 2;
                Array.Resize(ref _handles, capacity);
            }

#if NET10_0_OR_GREATER
            _handles[index] = new(guard, trackResurrection: false);
#else
            _handles[index] = GCHandle.Alloc(guard, GCHandleType.Weak);
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryFirst(IRaiiGuard guard)
        {
#pragma warning disable RCS1208 // Early return adds 12 bytes to the inlined Native AOT miss path.
            if (_handles.Length == 0)
            {
                _cache ??= new();
                (_handles, _cache._handles) = (_cache._handles, _handles);
                if (ReuseAt(0, guard))
                {
                    return true;
                }
            }

            return false;
#pragma warning restore RCS1208
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ReuseAt(int index, IRaiiGuard guard)
        {
#if NET10_0_OR_GREATER
            var handles = _handles;
            if ((uint)index >= (uint)handles.Length)
            {
                return false;
            }

            // A local copy lets Native AOT use the same handle for the check and
            // target update. Ownership and disposal stay with the array slot.
            var handle = handles[index];
            if (!handle.IsAllocated)
            {
                return false;
            }

            handle.SetTarget(guard);
            return true;
#else
            var handles = _handles;
            if ((uint)index >= (uint)handles.Length || !handles[index].IsAllocated)
            {
                return false;
            }

            handles[index].Target = guard;
            return true;
#endif
        }

        public bool Scan(int count, ref int threshold, ref bool holes)
        {
            // Native AOT shares one loop for both arrays. Preserve the original scan limit.
            return ScanPart(ref _handles, Math.Min(count, PRIMARY_CAPACITY), ref threshold, ref holes)
                && (count <= PRIMARY_CAPACITY || ScanPart(ref _overflow, count - PRIMARY_CAPACITY, ref threshold, ref holes));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
#if NET10_0_OR_GREATER
        private bool ScanPart(ref WeakGCHandle<IRaiiGuard>[] slots, int length, ref int threshold, ref bool holes)
#else
        private bool ScanPart(ref GCHandle[] slots, int length, ref int threshold, ref bool holes)
#endif
        {
            // A getter can replace the overflow array. Keep a reference to the field
            // and reacquire the slot after each callback.
            for (var i = 0; i < length; i++)
            {
#if NET10_0_OR_GREATER
                slots[i].TryGetTarget(out var guard);
#else
                var guard = (IRaiiGuard?)slots[i].Target;
#endif
                GC.KeepAlive(this);
                if (guard is null)
                {
                    holes = true;
                    continue;
                }

                // Check each slot independently. A run of custom guards can be followed
                // by ordinary Defer guards in the same array. Only these sealed types
                // have a known getter. Call a custom getter once, then recheck ownership.
#pragma warning disable RCS1238 // Preserve the measured Native AOT scan layout. See ScanDispatch.
                var disposed = guard is RaiiGuard.DeferredGuard<Action> sync
                    ? sync.IsDisposed
                    : guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard
                        ? asyncGuard.HasCompletedExit()
                        : guard.IsDisposed;
#pragma warning restore RCS1238
                if (Volatile.Read(ref threshold) != int.MaxValue)
                {
                    return false;
                }

                if (disposed)
                {
#if NET10_0_OR_GREATER
                    slots[i].SetTarget(null!);
#else
                    slots[i].Target = null;
#endif
                    holes = true;
                }
            }

            return true;
        }

        public void Clear(int index)
        {
#if NET10_0_OR_GREATER
            Slot(index).SetTarget(null!);
#else
            Slot(index).Target = null;
#endif
        }

        public IRaiiGuard? GetTarget(int index)
        {
#if NET10_0_OR_GREATER
            Slot(index).TryGetTarget(out var guard);
#else
            var guard = (IRaiiGuard?)Slot(index).Target;
#endif
            GC.KeepAlive(this);
            return guard;
        }

        public bool Contains(List<int> indices, IRaiiGuard guard)
        {
            foreach (var i in indices)
            {
                if (ReferenceEquals(GetTarget(i), guard))
                {
                    return true;
                }
            }

            return false;
        }

        public int Compact(int count, List<int>? failed = null)
        {
            // No callbacks while moving or freeing handles. Failed indices
            // are in descending order, so walk that list backwards.
            var retry = (failed?.Count ?? 0) - 1;
            var kept = 0;
            for (var read = 0; read < count; read++)
            {
                var keep = failed is null
                    ? GetTarget(read) is not null
                    : retry >= 0 && failed[retry] == read;
                if (keep)
                {
                    Move(read, kept++);
                    retry--;
                }
                else
                {
#if NET10_0_OR_GREATER
                    Slot(read).Dispose();
#else
                    Slot(read).Free();
#endif
                }
            }

            if (kept <= PRIMARY_CAPACITY && _overflow.Length != 0)
            {
                DropOverflow();
            }

            return kept;
        }

        private static int PrimarySize(int count)
        {
            return (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(MINIMUM_PRIMARY_CAPACITY, count));
        }

        private bool TryTrimPrimary(int used)
        {
            // Compaction can leave a hole before a cached, still allocated slot.
            var size = PrimarySize(used);
            for (var i = size; i < _handles.Length; i++)
            {
                if (_handles[i].IsAllocated)
                {
                    return false;
                }
            }

            try
            {
                Array.Resize(ref _handles, size);
                return true;
            }
            catch (OutOfMemoryException)
            {
                // Caching is optional. Dispose will release the original array's handles.
                return false;
            }
        }

        public void RecyclePrimary(int count)
        {
            // A continuation may finish on another thread. Never reach back into the originating thread.
            if (count <= 0 || _cache is not { _handles.Length: 0, } cache)
            {
                return;
            }

            var handles = _handles;
            var used = Math.Min(count, handles.Length);

            // Retain only the useful prefix of a speculative first allocation.
            var half = handles.Length / 2;
            if (handles.Length > MINIMUM_PRIMARY_CAPACITY && used <= half && !handles[half].IsAllocated)
            {
                if (!TryTrimPrimary(used))
                {
                    return;
                }

                handles = _handles;
            }

            for (var i = 0; i < used; i++)
            {
#if NET10_0_OR_GREATER
                handles[i].SetTarget(null!);
#else
                handles[i].Target = null;
#endif
            }

            (cache._handles, _handles) = (_handles, cache._handles);
        }

        public void Dispose()
        {
            if (_handles.Length != 0 || _overflow.Length != 0)
            {
                ReleaseHandles();
            }

            GC.SuppressFinalize(this);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void AddOverflow(int index, IRaiiGuard guard)
        {
            if (index == _overflow.Length)
            {
                // Allow a short spill before growing total capacity to 64, 128, 256, ...
                var capacity = index switch
                {
                    0 => INITIAL_OVERFLOW_CAPACITY,
                    < PRIMARY_CAPACITY => PRIMARY_CAPACITY,
                    _ => (int)Math.Min((2L * index) + PRIMARY_CAPACITY, int.MaxValue - PRIMARY_CAPACITY),
                };
                Array.Resize(ref _overflow, capacity);
            }

#if NET10_0_OR_GREATER
            _overflow[index] = new(guard, trackResurrection: false);
#else
            _overflow[index] = GCHandle.Alloc(guard, GCHandleType.Weak);
#endif
        }

#if NET10_0_OR_GREATER
        private ref WeakGCHandle<IRaiiGuard> Slot(int index)
#else
        private ref GCHandle Slot(int index)
#endif
        {
            return ref index < PRIMARY_CAPACITY ? ref _handles[index] : ref _overflow[index - PRIMARY_CAPACITY];
        }

        private void Move(int source, int destination)
        {
            if (source == destination)
            {
                return;
            }

            // The destination was released or moved out earlier in this forward pass.
            Slot(destination) = Slot(source);
            Slot(source) = default;
        }

        private void DropOverflow()
        {
#if NET10_0_OR_GREATER
            _overflow = Array.Empty<WeakGCHandle<IRaiiGuard>>();
#else
            _overflow = Array.Empty<GCHandle>();
#endif
        }

        private void ReleaseHandles()
        {
            // The critical finalizer must work independently of the tracker and its count.
            // The primary array can include unused slots from a previous, longer batch.
            for (var i = 0; i < _handles.Length; i++)
            {
                if (_handles[i].IsAllocated)
                {
#if NET10_0_OR_GREATER
                    _handles[i].Dispose();
#else
                    _handles[i].Free();
#endif
                }
            }

#if NET10_0_OR_GREATER
            _handles = Array.Empty<WeakGCHandle<IRaiiGuard>>();
#else
            _handles = Array.Empty<GCHandle>();
#endif
            if (_overflow.Length == 0)
            {
                return;
            }

            // Overflow is never pooled and its allocated slots always form a dense prefix.
            var overflow = _overflow;
            for (var i = 0; i < overflow.Length && overflow[i].IsAllocated; i++)
            {
#if NET10_0_OR_GREATER
                overflow[i].Dispose();
#else
                overflow[i].Free();
#endif
            }

            DropOverflow();
        }
    }
}