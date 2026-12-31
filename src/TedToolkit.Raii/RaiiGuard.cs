// -----------------------------------------------------------------------
// <copyright file="RaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using TedToolkit.Annotations.Lifetime;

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
    /// Initializes a new instance of the <see cref="RaiiGuard"/> class with finalizer fallback enabled.
    /// </summary>
    /// <remarks>
    /// Keep derived constructors non-public and acquire resources in a <see langword="static"/> factory method before constructing the guard.
    /// </remarks>
    protected RaiiGuard()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RaiiGuard"/> class with configurable finalizer fallback.
    /// </summary>
    /// <param name="enableFinalizer">Allow fallback cleanup if disposal is never attempted.
    /// Passing <see langword="false"/> suppresses finalization for the entire instance, including any derived finalizer.</param>
    [SuppressMessage(
        "Usage",
        "CA1816:Call GC.SuppressFinalize correctly",
        Justification = "The derived type explicitly opts out of finalization for this instance at construction.")]
    protected RaiiGuard(bool enableFinalizer)
    {
        if (enableFinalizer)
        {
            return;
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Finalizes an instance of the <see cref="RaiiGuard"/> class.
    /// </summary>
    /// <remarks>
    /// Runs as a last-resort fallback when enabled and <see cref="Dispose"/> was never attempted and suppresses any cleanup exception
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
    /// Creates a <see cref="RaiiGuard{T}"/> taking ownership of <paramref name="disposable"/> with finalizer fallback enabled.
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
    public static RaiiGuard<T> From<T>([Owned] T disposable)
        where T : IDisposable
    {
        return From(disposable, enableFinalizer: true);
    }

    /// <summary>
    /// Takes ownership of <paramref name="disposable"/> with configurable finalizer fallback.
    /// </summary>
    /// <typeparam name="T">The disposable type guarded by the returned guard.</typeparam>
    /// <param name="disposable">The value whose ownership is transferred to the returned guard.</param>
    /// <param name="enableFinalizer">Allow the guard to dispose the value during finalization if disposal was never attempted.</param>
    /// <returns>A guard that exposes the value until disposal begins.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="disposable"/> is <see langword="null"/> for a reference type.</exception>
    public static RaiiGuard<T> From<T>([Owned] T disposable, bool enableFinalizer)
        where T : IDisposable
    {
        // Skip the null check for value types so JIT eliminates it without boxing.
        if (!typeof(T).IsValueType)
        {
            ArgumentNullException.ThrowIfNull(disposable);
        }

        return new(disposable, enableFinalizer);
    }

    /// <summary>
    /// Defers <paramref name="action"/> until <see cref="Dispose"/> is called.
    /// </summary>
    /// <param name="action">The callback to invoke on disposal. A failed callback can be retried.</param>
    /// <param name="enableFinalizer">Allow this guard's finalizer to run the callback if disposal was never attempted.
    /// Disabled by default. Only enable this for short callbacks that are safe on the finalizer thread.</param>
    /// <returns>A guard for the deferred callback.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    public static RaiiGuard Defer(Action action, bool enableFinalizer = false)
    {
        ArgumentNullException.ThrowIfNull(action);
        return Defer(action, static callback => callback(), enableFinalizer);
    }

    /// <summary>
    /// Defers <paramref name="action"/> with explicit state. Pass a static lambda to avoid a closure.
    /// </summary>
    /// <typeparam name="TState">The type of state passed to the callback.</typeparam>
    /// <param name="state">The value or reference to store until successful disposal.</param>
    /// <param name="action">The callback to invoke on disposal. A failed callback can be retried.</param>
    /// <param name="enableFinalizer">Allow this guard's finalizer to run the callback if disposal was never attempted.
    /// Disabled by default. Only enable this for short callbacks that are safe on the finalizer thread.</param>
    /// <returns>A guard for the deferred callback.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    public static RaiiGuard Defer<TState>(TState state, Action<TState> action, bool enableFinalizer = false)
    {
        ArgumentNullException.ThrowIfNull(action);
        return new DeferredGuard<TState>(state, action, enableFinalizer);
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
    [Release]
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

    /// <summary>
    /// Sealed callback guard with a non-overridable disposal check.
    /// </summary>
    /// <typeparam name="TState">The callback state.</typeparam>
    internal sealed class DeferredGuard<TState> : RaiiGuard
    {
        private TState _callbackState;

        private Action<TState> _action;

        /// <summary>
        /// Initializes a new instance of the <see cref="DeferredGuard{TState}"/> class.
        /// </summary>
        /// <param name="state">State passed to the callback.</param>
        /// <param name="action">Callback invoked on exit.</param>
        /// <param name="enableFinalizer">Whether to run the callback during finalization.</param>
        internal DeferredGuard(TState state, Action<TState> action, bool enableFinalizer)
            : base(enableFinalizer)
        {
            _callbackState = state;
            _action = action;
        }

        /// <inheritdoc/>
        protected override void Exit()
        {
            _action(_callbackState);
            _callbackState = default!;
            _action = null!;
        }
    }
}