// -----------------------------------------------------------------------
// <copyright file="RaiiTracker.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace TedToolkit.Raii;

/// <summary>
/// Composable asynchronous RAII tracker that keeps weak references to tracked <see cref="RaiiGuard"/> and
/// <see cref="AsyncRaiiGuard"/> instances and disposes any surviving active guards in LIFO order upon disposal.
/// </summary>
public sealed class RaiiTracker : AsyncRaiiGuard
{
    private const int INITIAL_COMPACTION_THRESHOLD = 32;

    /// <summary>
    /// A weak reference held only by a finalizing tracker can lose its handle before ExitAsync.
    /// Share it for as long as the guard is reachable, without rooting the guard itself.
    /// </summary>
    private static readonly ConditionalWeakTable<IRaiiGuard, WeakReference<IRaiiGuard>> _references = [];

#if NET9_0_OR_GREATER
    private readonly Lock _gate = new();
#else
    private readonly object _gate = new();
#endif

    private List<WeakReference<IRaiiGuard>>? _entries = [];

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
        List<WeakReference<IRaiiGuard>>? snapshot;
        lock (_gate)
        {
            snapshot = _entries;
            _entries = null;
        }

        if (snapshot is null || snapshot.Count == 0)
        {
            return;
        }

        List<Exception>? exceptions = null;
        List<WeakReference<IRaiiGuard>>? failed = null;
        for (var i = snapshot.Count - 1; i >= 0; i--)
        {
            var entry = snapshot[i];
            if (!entry.TryGetTarget(out var guard) || guard.IsDisposed)
            {
                continue;
            }

            if (failed is not null && failed.Exists(e => e.TryGetTarget(out var existing) && ReferenceEquals(existing, guard)))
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
                    (failed ??= []).Add(entry);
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

    private void CompactUnderLock(List<WeakReference<IRaiiGuard>> entries)
    {
        entries.RemoveAll(static entry => !entry.TryGetTarget(out var target) || target.IsDisposed);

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

            _entries.Add(_references.GetValue(guard, static target => new(target)));
            return true;
        }
    }
}