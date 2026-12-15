// -----------------------------------------------------------------------
// <copyright file="RaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using TedToolkit.Annotations.Ownership;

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

    private volatile RaiiGuardState _state;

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
    /// <remarks>
    /// Runs as a last-resort fallback when <see cref="Dispose"/> was never attempted and suppresses any cleanup exception
    /// so finalization never terminates the process.
    /// </remarks>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Exceptions must not escape the finalizer thread and terminate the process.")]
    [SuppressMessage(
        "Roslynator",
        "RCS1075:Avoid empty catch clause that catches System.Exception",
        Justification = "Exceptions must be suppressed on the finalizer thread so they never terminate the process.")]
    ~RaiiGuard()
    {
        try
        {
            Dispose();
        }
        catch
        {
            // Suppress cleanup exceptions on the finalizer thread so they never terminate the process.
        }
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
            return _state;
        }
    }

    /// <summary>
    /// Creates a <see cref="RaiiGuard{T}"/> taking ownership of <paramref name="disposable"/>.
    /// </summary>
    /// <remarks>
    /// Both reference types and value types are supported. The wrapped resource is accessible via <see cref="RaiiGuard{T}.Value"/> while active
    /// and reset to <see langword="default"/> upon successful disposal. When <typeparamref name="T"/> is a value type,
    /// the guard stores and disposes its own copy at most once; callers should not dispose the original value after transferring ownership.
    /// </remarks>
    /// <typeparam name="T">The disposable type guarded by the returned <see cref="RaiiGuard{T}"/>.</typeparam>
    /// <param name="disposable">The disposable value whose ownership is transferred to the returned guard.</param>
    /// <returns>A <see cref="RaiiGuard{T}"/> that disposes <paramref name="disposable"/> at most once upon completion.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="disposable"/> is <see langword="null"/> for a reference type.</exception>
    [return: Ownership(OwnershipKind.TRANSFERRED)]
    public static RaiiGuard<T> From<T>([Ownership(OwnershipKind.TRANSFERRED)] T disposable)
        where T : IDisposable
    {
        // Skip the null check for value types so JIT eliminates it without boxing.
        if (!typeof(T).IsValueType)
        {
            ArgumentNullException.ThrowIfNull(disposable);
        }

        return new(disposable);
    }

    /// <summary>
    /// Releases the guarded resource at most once.
    /// </summary>
    /// <remarks>
    /// Concurrent callers wait for cleanup. Re-entrant calls on the cleanup thread return immediately so
    /// <see cref="Exit"/> can finish. Attempting disposal suppresses finalization even if <see cref="Exit"/> throws,
    /// while still allowing a waiting or later caller to retry disposal.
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
            if (_state == RaiiGuardState.Disposed)
            {
                return;
            }

            GC.SuppressFinalize(this);
            _state = RaiiGuardState.Disposing;
            try
            {
                Exit();
            }
            catch
            {
                _state = RaiiGuardState.Active;
                throw;
            }

            _state = RaiiGuardState.Disposed;
        }
    }

    /// <summary>
    /// Releases the guarded resource.
    /// </summary>
    /// <remarks>
    /// Any work this method waits for on another thread must finish independently of a concurrent <see cref="Dispose"/> call.
    /// </remarks>
    [ReleaseMethod]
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