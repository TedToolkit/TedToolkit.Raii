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
    private const int ACTIVE = 0;

    private const int EXITING = 1;

    private const int DISPOSED = 2;

    /// <summary>
    /// Tracks disposal. Its default value is <see cref="ACTIVE"/>.
    /// </summary>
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
            return Volatile.Read(ref _state) == DISPOSED;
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
        if (Interlocked.CompareExchange(ref _state, EXITING, ACTIVE) != ACTIVE)
        {
            return;
        }

        try
        {
            Exit();
        }
        catch
        {
            Interlocked.Exchange(ref _state, ACTIVE);
            throw;
        }

        Interlocked.Exchange(ref _state, DISPOSED);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the guarded resource.
    /// </summary>
    protected abstract void Exit();

    /// <summary>
    /// Throws an <see cref="ObjectDisposedException"/> if this guard has already been disposed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
    }
}