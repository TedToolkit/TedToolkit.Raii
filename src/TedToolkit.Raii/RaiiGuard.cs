// -----------------------------------------------------------------------
// <copyright file="RaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace TedToolkit.Raii;

/// <summary>
/// Base class for synchronous RAII guards that guarantees thread-safe, at-most-once cleanup.
/// </summary>
/// <remarks>
/// Derived types should acquire the resource in a <see langword="static"/> factory method before constructing
/// the guard, keep the constructor non-public, and implement <see cref="Exit"/> to release the resource.
/// </remarks>
[SuppressMessage(
    "Design",
    "CA1063:Implement IDisposable Correctly",
    Justification = "RaiiGuard enforces at-most-once cleanup through the Exit() template method rather than Dispose(bool).")]
public abstract class RaiiGuard : IRaiiGuard, IDisposable
{
#if NET9_0_OR_GREATER
    private readonly Lock _locker = new();
#else
    private readonly object _locker = new();
#endif

    private int _state;

    /// <summary>
    /// Initializes a new instance of the <see cref="RaiiGuard"/> class.
    /// </summary>
    /// <remarks>
    /// Keep derived constructors non-public and acquire resources in a <see langword="static"/> factory method before constructing the guard.
    /// </remarks>
    protected RaiiGuard()
    {
    }

    /// <summary>
    /// Finalizes an instance of the <see cref="RaiiGuard"/> class.
    /// </summary>
    ~RaiiGuard()
    {
        Dispose();
    }

    /// <inheritdoc />
    public bool IsDisposed
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return State == RaiiGuardState.Disposed;
        }
    }

    /// <summary>
    /// Gets the current lifecycle state of this guard.
    /// </summary>
    /// <remarks>
    /// The returned value is a point-in-time snapshot. If <see cref="Exit"/> throws, the state reverts
    /// from <see cref="RaiiGuardState.Disposing"/> back to <see cref="RaiiGuardState.Active"/> so disposal can be retried.
    /// </remarks>
    protected RaiiGuardState State
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return (RaiiGuardState)Volatile.Read(ref _state);
        }
    }

    /// <summary>
    /// Releases the guarded resource at most once.
    /// </summary>
    /// <remarks>
    /// Concurrent callers wait for cleanup. Re-entrant calls on the cleanup thread return immediately so
    /// <see cref="Exit"/> can finish. If <see cref="Exit"/> throws, a waiting or later caller can retry disposal.
    /// </remarks>
    public void Dispose()
    {
        // A re-entrant caller already owns the lock and can let the running Exit finish.
#if NET9_0_OR_GREATER
        if (IsDisposed || _locker.IsHeldByCurrentThread)
#else
        if (IsDisposed || Monitor.IsEntered(_locker))
#endif
        {
            return;
        }

        lock (_locker)
        {
            if (_state == (int)RaiiGuardState.Disposed)
            {
                return;
            }

            Volatile.Write(ref _state, (int)RaiiGuardState.Disposing);
            try
            {
                Exit();
            }
            catch
            {
                Volatile.Write(ref _state, (int)RaiiGuardState.Active);
                throw;
            }

            GC.SuppressFinalize(this);
            Volatile.Write(ref _state, (int)RaiiGuardState.Disposed);
        }
    }

    /// <summary>
    /// Releases the guarded resource.
    /// </summary>
    /// <remarks>
    /// Any work this method waits for on another thread must finish independently of a concurrent <see cref="Dispose"/> call.
    /// </remarks>
    protected abstract void Exit();

    /// <summary>
    /// Throws an <see cref="ObjectDisposedException"/> if this guard has already been disposed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
    }

    /// <summary>
    /// Throws an <see cref="ObjectDisposedException"/> if this guard is currently disposing or has already been disposed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void ThrowIfDisposingOrDisposed()
    {
        ObjectDisposedException.ThrowIf(State != RaiiGuardState.Active, this);
    }
}