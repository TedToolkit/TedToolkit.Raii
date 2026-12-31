// -----------------------------------------------------------------------
// <copyright file="RaiiTracker.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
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

#if NET9_0_OR_GREATER
    private readonly Lock _gate = new();
#else
    private readonly object _gate = new();
#endif

    private readonly GuardEntries _entries = new();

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
        lock (_gate)
        {
            count = _entries.Count;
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
            _entries.Dispose();
            throw;
        }

        if (exceptions is null)
        {
            _entries.Dispose();
            return;
        }

        if (failed is not null)
        {
            _entries.Compact(failed);
        }
        else
        {
            _entries.Dispose();
        }

        if (exceptions.Count == 1)
        {
            ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
        }

        throw new AggregateException(exceptions);
    }

    private bool TryTrackCore(IRaiiGuard guard)
    {
        ArgumentNullException.ThrowIfNull(guard);

        lock (_gate)
        {
            if (State != RaiiGuardState.Active || _entries.IsDisposed)
            {
                return false;
            }

            if (ReferenceEquals(guard, this) || guard.IsDisposed)
            {
                return true;
            }

            if (_entries.Count >= _compactionThreshold)
            {
                _entries.Compact();
                var doubled = _entries.Count <= int.MaxValue / 2 ? _entries.Count * 2 : int.MaxValue;
                _compactionThreshold = Math.Max(INITIAL_COMPACTION_THRESHOLD, doubled);
            }

            _entries.Add(guard);
            return true;
        }
    }

    /// <summary>
    /// Owns one weak handle per registration. Critical finalization keeps handles available to
    /// the tracker or its owner during ordinary finalization. Only the tracker invokes callbacks.
    /// </summary>
    private sealed class GuardEntries : CriticalFinalizerObject, IDisposable
    {
        private const int MAX_CACHED_CAPACITY = 32;

        /// <summary>
        /// Each thread owns a separate finalizable holder. Only the array changes hands.
        /// </summary>
        [ThreadStatic]
        private static GuardEntries? _cache;

#if NET10_0_OR_GREATER
        private WeakGCHandle<IRaiiGuard>[] _handles = [];
#else
        private GCHandle[] _handles = [];
#endif

        ~GuardEntries()
        {
            ReleaseHandles();
            Count = -1;
        }

        public int Count { get; private set; }

        public bool IsDisposed
        {
            get
            {
                return Count < 0;
            }
        }

        public void Add(IRaiiGuard guard)
        {
            if (_handles.Length == 0)
            {
                _cache ??= new();
                (_handles, _cache._handles) = (_cache._handles, _handles);
            }

            if (Count == _handles.Length)
            {
                var capacity = (int)Math.Clamp(2L * Count, 4, Array.MaxLength);
                Array.Resize(ref _handles, Math.Max(Count + 1, capacity));
            }

            if (_handles[Count].IsAllocated)
            {
                SetTarget(Count, guard);
            }
            else
            {
#if NET10_0_OR_GREATER
                _handles[Count] = new(guard, trackResurrection: false);
#else
                _handles[Count] = GCHandle.Alloc(guard, GCHandleType.Weak);
#endif
            }

            Count++;
        }

        public IRaiiGuard? GetTarget(int index)
        {
#if NET10_0_OR_GREATER
            _handles[index].TryGetTarget(out var guard);
#else
            var guard = (IRaiiGuard?)_handles[index].Target;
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

        public void Compact(List<int>? failed = null)
        {
            // Failures were recorded in descending order. Keep their original handles in registration order.
            var retry = (failed?.Count ?? 0) - 1;
            var kept = 0;
            var read = 0;
            try
            {
                for (; read < Count; read++)
                {
                    var keep = failed is null
                        ? GetTarget(read) is { IsDisposed: false, }
                        : retry >= 0 && failed[retry] == read;
                    if (keep)
                    {
                        _handles[kept++] = _handles[read];
                        retry--;
                    }
                    else
                    {
                        ReleaseHandle(read);
                    }
                }
            }
            finally
            {
                // Preserve single ownership of every handle even if a custom IsDisposed getter throws.
                if (read < Count)
                {
                    Array.Copy(_handles, read, _handles, kept, Count - read);
                }

                var removed = read - kept;
                Count -= removed;
                Array.Clear(_handles, Count, removed);
            }
        }

        public void Dispose()
        {
            // A continuation can finish on another thread. Only return to an empty local
            // holder, never to the originating thread or to a tracker still in use.
            if (Count > 0 && _handles.Length <= MAX_CACHED_CAPACITY && _cache is { _handles.Length: 0, } cache)
            {
                for (var i = 0; i < Count; i++)
                {
                    SetTarget(i, null);
                }

                (cache._handles, _handles) = (_handles, cache._handles);
            }
            else
            {
                ReleaseHandles();
            }

            Count = -1;
            GC.SuppressFinalize(this);
        }

        private void SetTarget(int index, IRaiiGuard? guard)
        {
#if NET10_0_OR_GREATER
            _handles[index].SetTarget(guard!);
#else
            _handles[index].Target = guard;
#endif
        }

        private void ReleaseHandle(int index)
        {
#if NET10_0_OR_GREATER
            // WeakGCHandle.Dispose requires exclusive access. Compaction holds the registration
            // gate or runs during the single disposal attempt, which excludes new registrations.
            _handles[index].Dispose();
#else
            _handles[index].Free();
#endif
        }

        private void ReleaseHandles()
        {
            var i = 0;
            for (; i < Count; i++)
            {
                ReleaseHandle(i);
            }

            // A shorter batch may leave allocated, cleared slots beyond Count.
            var limit = Math.Min(MAX_CACHED_CAPACITY, _handles.Length);
            for (; i < limit; i++)
            {
                if (_handles[i].IsAllocated)
                {
                    ReleaseHandle(i);
                }
            }

#if NET10_0_OR_GREATER
            _handles = Array.Empty<WeakGCHandle<IRaiiGuard>>();
#else
            _handles = Array.Empty<GCHandle>();
#endif
        }
    }
}