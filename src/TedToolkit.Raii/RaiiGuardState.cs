// -----------------------------------------------------------------------
// <copyright file="RaiiGuardState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace TedToolkit.Raii;

/// <summary>
/// Lock-free internal state machine shared by <see cref="RaiiGuard"/> and <see cref="AsyncRaiiGuard"/>.
/// </summary>
internal struct RaiiGuardState
{
    private const int ACTIVE = 0;

    private const int EXITING = 1;

    private const int DISPOSED = 2;

    private int _value;

    /// <summary>
    /// Gets a value indicating whether disposal has completed.
    /// </summary>
    public bool IsDisposed
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return Volatile.Read(ref _value) == DISPOSED;
        }
    }

    /// <summary>
    /// Atomically transitions from active to exiting if active.
    /// </summary>
    /// <returns><see langword="true"/> if the caller acquired exit ownership; otherwise, <see langword="false"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryBeginExit()
    {
        return Interlocked.CompareExchange(ref _value, EXITING, ACTIVE) == ACTIVE;
    }

    /// <summary>
    /// Marks the state as disposed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CompleteExit()
    {
        Interlocked.Exchange(ref _value, DISPOSED);
    }

    /// <summary>
    /// Rolls the state back to active after an exit failure so disposal can be retried.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RollbackExit()
    {
        Interlocked.Exchange(ref _value, ACTIVE);
    }
}