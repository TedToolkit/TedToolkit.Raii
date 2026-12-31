// -----------------------------------------------------------------------
// <copyright file="RaiiTracker.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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
public sealed class RaiiTracker : AsyncRaiiGuard
{
    private const int INITIAL_COMPACTION_THRESHOLD = 32;

    /// <summary>
    /// Stable lock and handle owner. Only its primary array can be returned to the cache.
    /// </summary>
    private readonly GuardEntries _entries = new();

    private int _count;

    private int _compactionThreshold = INITIAL_COMPACTION_THRESHOLD;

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
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Every tracked guard must still be disposed; exceptions are collected and rethrown.")]
    protected override async ValueTask ExitAsync()
    {
        // Wait for any registration that saw Active. The base guard rejects new ones until this attempt ends.
        int count;
        lock (_entries)
        {
            count = _count;
        }

        List<Exception>? exceptions = null;
        List<int>? failed = null;
        try
        {
            for (var i = count - 1; i >= 0; i--)
            {
                if (_entries.GetTarget(i) is not { IsDisposed: false, } guard)
                {
                    continue;
                }

                if (failed is not null && _entries.Contains(failed, guard))
                {
                    continue;
                }

                try
                {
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
                    (exceptions ??= []).Add(exception);
                    if (!guard.IsDisposed)
                    {
                        (failed ??= []).Add(i);
                    }
                }
            }
        }
        catch
        {
            _count = -1;
            _entries.Dispose();
            throw;
        }

        if (exceptions is null)
        {
            _entries.RecyclePrimary(_count);
            _count = -1;
            _entries.Dispose();
            return;
        }

        if (failed is not null)
        {
            _entries.Compact(ref _count, failed);
        }
        else
        {
            _entries.RecyclePrimary(_count);
            _count = -1;
            _entries.Dispose();
        }

        if (exceptions.Count == 1)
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
        // Native AOT can discard the specialized loop and avoids creating RuntimeType objects.
        processedCount = 0;
        while (!guards.IsEmpty)
        {
            var chunk = guards[..Math.Min(guards.Length, 32)];
            lock (_entries)
            {
                foreach (var guard in chunk)
                {
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));
                    if (guard is not RaiiGuard and not AsyncRaiiGuard)
                    {
                        ThrowUnsupportedGuard(nameof(guards));
                    }

                    if (!TryTrackLocked(guard))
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
    private bool OptimizedRange(ReadOnlySpan<IRaiiGuard> guards, out int processedCount)
    {
        // Keep TrackRange and TryTrackRange on one copy of the profiled loop.
        processedCount = 0;
        while (!guards.IsEmpty)
        {
            var chunk = guards[..Math.Min(guards.Length, 32)];
            lock (_entries)
            {
                // Only exact, validated, non-collectible types survive a callback.
                // Never cache a guard, a getter result or a future element of the span.
                Type? first = null;
                Type? second = null;
                var replaced = false;
                var index = 0;
                while (index < chunk.Length)
                {
                    var guard = chunk[index++];
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));

                    bool skip;
                    if (guard is RaiiGuard.DeferredGuard<Action> sync)
                    {
                        if (State != RaiiGuardState.Active || _count < 0)
                        {
                            return false;
                        }

                        skip = sync.IsDisposed;
                    }
                    else if (guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard)
                    {
                        if (State != RaiiGuardState.Active || _count < 0)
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
                                if (!RemainingLocked(guard, chunk[index..], ref processedCount))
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
                        if (State != RaiiGuardState.Active || _count < 0)
                        {
                            return false;
                        }

                        skip = ReferenceEquals(guard, this) || guard.IsDisposed;
                    }

                    if (!skip)
                    {
                        AppendLiveLocked(guard);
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

            if (!TryTrackLocked(current))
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
    private bool TryTrackLocked(IRaiiGuard guard)
    {
        if (State != RaiiGuardState.Active || _count < 0)
        {
            return false;
        }

        if (ReferenceEquals(guard, this) || guard.IsDisposed)
        {
            return true;
        }

        AppendLiveLocked(guard);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AppendLiveLocked(IRaiiGuard guard)
    {
        // Keep the primary-slot shortcut out of Native AOT.
        if (RuntimeFeature.IsDynamicCodeSupported && _count < _compactionThreshold && _entries.TryReuse(_count, guard))
        {
            _count++;
            return;
        }

        AppendCold(guard);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AppendCold(IRaiiGuard guard)
    {
        if (_count >= _compactionThreshold)
        {
            _entries.Compact(ref _count);
            var doubled = _count <= int.MaxValue / 2 ? _count * 2 : int.MaxValue;
            _compactionThreshold = Math.Max(INITIAL_COMPACTION_THRESHOLD, doubled);
        }

        _entries.Add(_count, guard);
        _count++;
    }

    /// <summary>
    /// Owns one weak handle per registration. Critical finalization keeps handles available to
    /// the tracker or its owner during ordinary finalization. Only the tracker invokes callbacks.
    /// </summary>
    private sealed class GuardEntries : CriticalFinalizerObject, IDisposable
    {
        private const int PRIMARY_CAPACITY = 32;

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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReuse(int index, IRaiiGuard guard)
        {
            var handles = _handles;
            if ((uint)index >= (uint)handles.Length || !handles[index].IsAllocated)
            {
                return false;
            }

#if NET10_0_OR_GREATER
            handles[index].SetTarget(guard);
#else
            handles[index].Target = guard;
#endif

            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Add(int index, IRaiiGuard guard)
        {
            // GrowPrimary may acquire a recycled array. Recheck the slot before allocating.
            var handles = _handles;
            if ((uint)index >= (uint)handles.Length)
            {
                if (index >= PRIMARY_CAPACITY)
                {
                    AddOverflow(index - PRIMARY_CAPACITY, guard);
                    return;
                }

                handles = GrowPrimary(index);
            }

            if (handles[index].IsAllocated)
            {
#if NET10_0_OR_GREATER
                handles[index].SetTarget(guard);
#else
                handles[index].Target = guard;
#endif
            }
            else
            {
#if NET10_0_OR_GREATER
                handles[index] = new(guard, trackResurrection: false);
#else
                handles[index] = GCHandle.Alloc(guard, GCHandleType.Weak);
#endif
            }
        }

#if NET10_0_OR_GREATER
        private WeakGCHandle<IRaiiGuard>[] GrowPrimary(int index)
#else
        private GCHandle[] GrowPrimary(int index)
#endif
        {
            if (index == 0)
            {
                _cache ??= new();
                (_handles, _cache._handles) = (_cache._handles, _handles);
            }

            if (index == _handles.Length)
            {
                Array.Resize(ref _handles, Math.Max(4, index * 2));
            }

            return _handles;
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

        public void Compact(ref int count, List<int>? failed = null)
        {
            // Failures were recorded in descending order. Keep their original handles in registration order.
            var retry = (failed?.Count ?? 0) - 1;
            var kept = 0;
            var read = 0;
            try
            {
                for (; read < count; read++)
                {
                    var keep = failed is null
                        ? GetTarget(read) is { IsDisposed: false, }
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
            }
            finally
            {
                // Preserve the unread suffix even if a custom IsDisposed getter throws.
                for (; read < count; read++)
                {
                    Move(read, kept++);
                }

                count = kept;
                if (kept <= PRIMARY_CAPACITY && _overflow.Length != 0)
                {
                    DropOverflow();
                }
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
            ReleaseHandles();
            GC.SuppressFinalize(this);
        }

        private void AddOverflow(int index, IRaiiGuard guard)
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
            for (var i = 0; i < _overflow.Length && _overflow[i].IsAllocated; i++)
            {
#if NET10_0_OR_GREATER
                _overflow[i].Dispose();
#else
                _overflow[i].Free();
#endif
            }

            DropOverflow();
        }
    }
}