// -----------------------------------------------------------------------
// <copyright file="RaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace TedToolkit.Raii;

/// <summary>
/// Base class for synchronous RAII guards that guarantees thread-safe, at-most-once cleanup.
/// </summary>
/// <remarks>
/// Derived types should acquire the resource in a <see langword="static"/> factory method before constructing
/// the guard, keep the constructor non-public, and implement <see cref="Exit"/> to release the resource.
/// </remarks>
public abstract class RaiiGuard : IRaiiGuard, IDisposable
{
    /// <summary>
    /// Must remain non-readonly to avoid defensive copies when calling <see cref="Interlocked"/> operations.
    /// </summary>
    private RaiiGuardState _state;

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
        Dispose(false);
    }

    /// <inheritdoc />
    public bool IsDisposed
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return _state.IsDisposed;
        }
    }

    /// <summary>
    /// Releases the guarded resource at most once.
    /// </summary>
    /// <remarks>
    /// Calling <see cref="Dispose()"/> multiple times, concurrently, or re-entrantly from inside <see cref="Exit"/>
    /// is safe and never runs <see cref="Exit"/> concurrently or after a successful exit.
    /// If <see cref="Exit"/> throws an exception, <see cref="IsDisposed"/> remains <see langword="false"/> so disposal
    /// can be retried.
    /// </remarks>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the guarded resource.
    /// </summary>
    protected abstract void Exit();

    /// <summary>
    /// Releases the guarded resource at most once.
    /// </summary>
    /// <param name="disposing"><see langword="true"/> when called from <see cref="Dispose()"/>; <see langword="false"/> when called from the finalizer.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!_state.TryBeginExit())
        {
            return;
        }

        try
        {
            Exit();
        }
        catch
        {
            _state.RollbackExit();
            throw;
        }

        _state.CompleteExit();
    }

    /// <summary>
    /// Throws an <see cref="ObjectDisposedException"/> if this guard has already been disposed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
    }
}