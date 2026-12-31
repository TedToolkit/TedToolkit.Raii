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

#if NET9_0_OR_GREATER
    private readonly Lock _gate = new();
#else
    private readonly object _gate = new();
#endif

    private IEntries? _entries;

    private int _compactionThreshold = INITIAL_COMPACTION_THRESHOLD;

    /// <summary>
    /// Initializes a new instance of the <see cref="RaiiTracker"/> class with finalizer fallback enabled.
    /// </summary>
    public RaiiTracker()
        : this(enableFinalizer: true)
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
        _entries = CreateEntries(enableFinalizer);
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
        IEntries? snapshot;
        lock (_gate)
        {
            snapshot = _entries;
            _entries = null;
        }

        if (snapshot is null)
        {
            return;
        }

        using var handles = snapshot as LocalEntries;
        List<Exception>? exceptions = null;
        IEntries? failed = null;
        for (var i = snapshot.Count - 1; i >= 0; i--)
        {
            if (snapshot.GetTarget(i) is not { IsDisposed: false, } guard)
            {
                continue;
            }

            if (failed is not null && ContainsGuard(failed, guard))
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
                    failed ??= CreateEntries(snapshot is SharedEntries);
                    failed.Add(guard);
                }
            }
        }

        if (failed is not null)
        {
            failed.Reverse();
            lock (_gate)
            {
                _entries = failed;
            }
        }

        ThrowIfAny(exceptions);
    }

    private static IEntries CreateEntries(bool enableFinalizer)
    {
        return enableFinalizer ? new SharedEntries() : new LocalEntries();
    }

    private static bool ContainsGuard(IEntries entries, IRaiiGuard guard)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (ReferenceEquals(entries.GetTarget(i), guard))
            {
                return true;
            }
        }

        return false;
    }

    private void CompactUnderLock(IEntries entries)
    {
        entries.Compact();

        var doubled = entries.Count <= int.MaxValue / 2 ? entries.Count * 2 : int.MaxValue;
        _compactionThreshold = Math.Max(INITIAL_COMPACTION_THRESHOLD, doubled);
    }

    private static void ThrowIfAny(List<Exception>? exceptions)
    {
        if (exceptions is null || exceptions.Count == 0)
        {
            return;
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
            if (State != RaiiGuardState.Active || _entries is null)
            {
                return false;
            }

            if (ReferenceEquals(guard, this) || guard.IsDisposed)
            {
                return true;
            }

            if (_entries.Count >= _compactionThreshold)
            {
                CompactUnderLock(_entries);
            }

            _entries.Add(guard);
            return true;
        }
    }

    /// <summary>
    /// Stores weak guard references in registration order.
    /// </summary>
    private interface IEntries
    {
        /// <summary>
        /// Gets the number of registered entries, including expired ones.
        /// </summary>
        int Count { get; }

        /// <summary>
        /// Appends a weak reference.
        /// </summary>
        /// <param name="guard">The guard to track.</param>
        void Add(IRaiiGuard guard);

        /// <summary>
        /// Looks up a registration.
        /// </summary>
        /// <param name="index">The zero-based registration index.</param>
        /// <returns>The surviving guard, or <see langword="null"/>.</returns>
        IRaiiGuard? GetTarget(int index);

        /// <summary>
        /// Removes expired and disposed guards without changing survivor order.
        /// </summary>
        void Compact();

        /// <summary>
        /// Restores registration order for retries collected during reverse traversal.
        /// </summary>
        void Reverse();
    }

    private sealed class SharedEntries : List<WeakReference<IRaiiGuard>>, IEntries
    {
        /// <summary>
        /// Keep the weak reference usable during tracker finalization while its target is reachable.
        /// </summary>
        private static readonly ConditionalWeakTable<IRaiiGuard, WeakReference<IRaiiGuard>> _references = [];

        public void Add(IRaiiGuard guard)
        {
            Add(_references.GetValue(guard, static target => new(target)));
        }

        public IRaiiGuard? GetTarget(int index)
        {
            return this[index].TryGetTarget(out var target) ? target : null;
        }

        public void Compact()
        {
            RemoveAll(static entry => !entry.TryGetTarget(out var target) || target.IsDisposed);
        }
    }

    /// <summary>
    /// A finalizable owner may call DisposeAsync on a tracker whose own fallback is off.
    /// Keep the weak handles valid through ordinary finalization. Only free handles here,
    /// never run guard callbacks. The tracker lock or the detached snapshot owns all mutations.
    /// </summary>
    private sealed class LocalEntries : CriticalFinalizerObject, IEntries, IDisposable
    {
        private GCHandle[] _handles = [];

        ~LocalEntries()
        {
            ReleaseHandles();
        }

        public int Count { get; private set; }

        public void Add(IRaiiGuard guard)
        {
            if (Count == _handles.Length)
            {
                var capacity = (int)Math.Clamp(2L * Count, 4, Array.MaxLength);
                Array.Resize(ref _handles, Math.Max(Count + 1, capacity));
            }

            _handles[Count] = GCHandle.Alloc(guard, GCHandleType.Weak);
            Count++;
        }

        public IRaiiGuard? GetTarget(int index)
        {
            var guard = (IRaiiGuard?)_handles[index].Target;
            GC.KeepAlive(this);
            return guard;
        }

        public void Compact()
        {
            var kept = 0;
            var read = 0;
            try
            {
                for (; read < Count; read++)
                {
                    if (GetTarget(read) is { IsDisposed: false, })
                    {
                        _handles[kept++] = _handles[read];
                    }
                    else
                    {
                        _handles[read].Free();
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

        public void Reverse()
        {
            Array.Reverse(_handles, 0, Count);
        }

        public void Dispose()
        {
            ReleaseHandles();
            GC.SuppressFinalize(this);
        }

        private void ReleaseHandles()
        {
            for (var i = 0; i < Count; i++)
            {
                _handles[i].Free();
            }

            Count = 0;
        }
    }
}