// -----------------------------------------------------------------------
// <copyright file="AsyncRaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace TedToolkit.Raii;

/// <summary>
/// Base class for asynchronous RAII guards that guarantees thread-safe, at-most-once asynchronous cleanup.
/// </summary>
/// <remarks>
/// Derived types should acquire the resource in a <see langword="static"/> asynchronous factory method before
/// constructing the guard, keep the constructor non-public, and implement <see cref="ExitAsync"/> to release the resource.
/// </remarks>
public abstract class AsyncRaiiGuard : IRaiiGuard, IAsyncDisposable
{
    /// <summary>
    /// Must remain non-readonly to avoid defensive copies when calling <see cref="Interlocked"/> operations.
    /// </summary>
    private RaiiGuardState _state;

    /// <summary>
    /// Initializes a new instance of the <see cref="AsyncRaiiGuard"/> class.
    /// </summary>
    /// <remarks>
    /// Keep derived constructors non-public and acquire resources in a <see langword="static"/> asynchronous factory method before constructing the guard.
    /// </remarks>
    protected AsyncRaiiGuard()
    {
    }

    /// <summary>
    /// Finalizes an instance of the <see cref="AsyncRaiiGuard"/> class.
    /// </summary>
    ~AsyncRaiiGuard()
    {
        var task = DisposeAsync();
        if (task.IsCompleted)
        {
            task.GetAwaiter().GetResult();
        }
        else
        {
            task.AsTask().GetAwaiter().GetResult();
        }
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
    /// Releases the guarded resource asynchronously at most once.
    /// </summary>
    /// <remarks>
    /// Calling <see cref="DisposeAsync"/> multiple times, concurrently, or re-entrantly from inside
    /// <see cref="ExitAsync"/> is safe and never runs <see cref="ExitAsync"/> concurrently or after a successful exit.
    /// If <see cref="ExitAsync"/> throws an exception, <see cref="IsDisposed"/> remains <see langword="false"/> so
    /// disposal can be retried.
    /// </remarks>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous disposal operation.</returns>
    public async ValueTask DisposeAsync()
    {
        if (!_state.TryBeginExit())
        {
            return;
        }

        try
        {
            await ExitAsync().ConfigureAwait(false);
        }
        catch
        {
            _state.RollbackExit();
            throw;
        }

        _state.CompleteExit();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the guarded resource asynchronously.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous release operation.</returns>
    protected abstract ValueTask ExitAsync();

    /// <summary>
    /// Throws an <see cref="ObjectDisposedException"/> if this guard has already been disposed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
    }
}