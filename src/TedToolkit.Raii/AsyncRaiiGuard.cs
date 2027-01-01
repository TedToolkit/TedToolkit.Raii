// -----------------------------------------------------------------------
// <copyright file="AsyncRaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using TedToolkit.Annotations.Lifetime;

namespace TedToolkit.Raii;

/// <summary>
/// Base class for asynchronous RAII guards that serializes cleanup attempts until one succeeds.
/// </summary>
/// <remarks>
/// Derived types should acquire the resource in a <see langword="static"/> asynchronous factory method before
/// constructing the guard, keep the constructor non-public, and implement <see cref="ExitAsync"/> to release the resource.
/// </remarks>
public abstract class AsyncRaiiGuard : IRaiiGuard, IAsyncDisposable
{
    /// <summary>
    /// Holds the shared disposal task. A missing task allows a new attempt, and a successful task marks disposal complete.
    /// </summary>
    private Task? _exitTask;

    /// <summary>
    /// Initializes a new instance of the <see cref="AsyncRaiiGuard"/> class with finalizer fallback enabled.
    /// </summary>
    /// <remarks>
    /// Keep derived constructors non-public and acquire resources in a <see langword="static"/> asynchronous factory method before constructing the guard.
    /// </remarks>
    protected AsyncRaiiGuard()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AsyncRaiiGuard"/> class with configurable finalizer fallback.
    /// </summary>
    /// <param name="enableFinalizer">Allow fallback cleanup if disposal is never attempted.
    /// Passing <see langword="false"/> suppresses finalization for the entire instance, including any derived finalizer.</param>
    [SuppressMessage(
        "Usage",
        "CA1816:Call GC.SuppressFinalize correctly",
        Justification = "The derived type explicitly opts out of finalization for this instance at construction.")]
    protected AsyncRaiiGuard(bool enableFinalizer)
    {
        if (enableFinalizer)
        {
            return;
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Finalizes an instance of the <see cref="AsyncRaiiGuard"/> class.
    /// </summary>
    /// <remarks>
    /// Runs as a last-resort fallback when enabled and <see cref="DisposeAsync"/> was never attempted and suppresses any cleanup exception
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
    ~AsyncRaiiGuard()
    {
        try
        {
            DisposeAsync().AsTask().GetAwaiter().GetResult();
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
    /// The returned value is a point-in-time snapshot. If <see cref="ExitAsync"/> throws, the state reverts
    /// from <see cref="RaiiGuardState.Disposing"/> back to <see cref="RaiiGuardState.Active"/> so disposal can be retried.
    /// </remarks>
    protected RaiiGuardState State
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return Volatile.Read(ref _exitTask) switch
            {
                null => RaiiGuardState.Active,
                { IsCompletedSuccessfully: true, } => RaiiGuardState.Disposed,
                _ => RaiiGuardState.Disposing,
            };
        }
    }

    /// <summary>
    /// Creates an <see cref="AsyncRaiiGuard{T}"/> taking ownership of <paramref name="disposable"/> with finalizer fallback enabled.
    /// </summary>
    /// <remarks>
    /// Both reference types and value types are supported. The wrapped resource is accessible via <see cref="AsyncRaiiGuard{T}.Value"/> while active
    /// and reset to <see langword="default"/> upon successful disposal. When <typeparamref name="T"/> is a value type,
    /// the guard stores and asynchronously disposes its own copy at most once; callers should not dispose the original value after transferring ownership.
    /// </remarks>
    /// <typeparam name="T">The asynchronously disposable type guarded by the returned <see cref="AsyncRaiiGuard{T}"/>.</typeparam>
    /// <param name="disposable">The asynchronously disposable value whose ownership is transferred to the returned guard.</param>
    /// <returns>An <see cref="AsyncRaiiGuard{T}"/> that asynchronously disposes <paramref name="disposable"/> at most once upon completion.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="disposable"/> is <see langword="null"/> for a reference type.</exception>
    public static AsyncRaiiGuard<T> From<T>([Owned] T disposable)
        where T : IAsyncDisposable
    {
        return From(disposable, enableFinalizer: true);
    }

    /// <summary>
    /// Takes ownership of <paramref name="disposable"/> with configurable finalizer fallback.
    /// </summary>
    /// <typeparam name="T">The asynchronously disposable type guarded by the returned guard.</typeparam>
    /// <param name="disposable">The value whose ownership is transferred to the returned guard.</param>
    /// <param name="enableFinalizer">Allow the guard to await disposal on the finalizer thread if disposal was never attempted.</param>
    /// <returns>A guard that exposes the value until disposal begins.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="disposable"/> is <see langword="null"/> for a reference type.</exception>
    public static AsyncRaiiGuard<T> From<T>([Owned] T disposable, bool enableFinalizer)
        where T : IAsyncDisposable
    {
        // Skip the null check for value types so JIT eliminates it without boxing.
        if (!typeof(T).IsValueType)
        {
            ArgumentNullException.ThrowIfNull(disposable);
        }

        return new(disposable, enableFinalizer);
    }

    /// <summary>
    /// Defers <paramref name="action"/> until <see cref="DisposeAsync"/> is called.
    /// </summary>
    /// <param name="action">The callback to await on disposal. A failed callback can be retried.</param>
    /// <param name="enableFinalizer">Allow this guard's finalizer to run the callback if disposal was never attempted.
    /// Disabled by default. The finalizer thread blocks until the callback completes.</param>
    /// <returns>A guard for the deferred callback.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    public static AsyncRaiiGuard Defer(Func<ValueTask> action, bool enableFinalizer = false)
    {
        ArgumentNullException.ThrowIfNull(action);
        return Defer(action, static callback => callback(), enableFinalizer);
    }

    /// <summary>
    /// Defers <paramref name="action"/> with explicit state. Pass a static lambda to avoid a closure.
    /// </summary>
    /// <typeparam name="TState">The type of state passed to the callback.</typeparam>
    /// <param name="state">The value or reference to store until successful disposal.</param>
    /// <param name="action">The callback to await on disposal. A failed callback can be retried.</param>
    /// <param name="enableFinalizer">Allow this guard's finalizer to run the callback if disposal was never attempted.
    /// Disabled by default. The finalizer thread blocks until the callback completes.</param>
    /// <returns>A guard for the deferred callback.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    public static AsyncRaiiGuard Defer<TState>(TState state, Func<TState, ValueTask> action, bool enableFinalizer = false)
    {
        ArgumentNullException.ThrowIfNull(action);
        return new DeferredGuard<TState>(state, action, enableFinalizer);
    }

    /// <summary>
    /// Releases the guarded resource asynchronously.
    /// </summary>
    /// <remarks>
    /// Concurrent callers await the same <see cref="ExitAsync"/> attempt and observe its result.
    /// Re-entrant calls in the execution context flowing from <see cref="ExitAsync"/> complete immediately
    /// to avoid awaiting their own cleanup. Attempting disposal suppresses finalization even if <see cref="ExitAsync"/> throws,
    /// while <see cref="IsDisposed"/> remains <see langword="false"/> so a later call can retry.
    /// </remarks>
    /// <returns>A <see cref="ValueTask"/> that completes when the exit attempt finishes or immediately on re-entry.</returns>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Every cleanup exception is propagated through the shared task.")]
    public async ValueTask DisposeAsync()
    {
        var exitTask = Volatile.Read(ref _exitTask);
        if (exitTask is null)
        {
            var inExitContext = new AsyncLocal<bool>();
            var completion = new TaskCompletionSource(inExitContext, TaskCreationOptions.RunContinuationsAsynchronously);
            var existingTask = Interlocked.CompareExchange(ref _exitTask, completion.Task, null);
            exitTask = existingTask ?? completion.Task;
            if (existingTask is null)
            {
                GC.SuppressFinalize(this);
                try
                {
                    // Flow the marker through cleanup so a re-entrant call can skip its own task.
                    inExitContext.Value = true;
                    await ExitAsync().ConfigureAwait(false);
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    // Clear the attempt before waking callers. Forward the original exception so each
                    // caller's async ValueTask preserves cancellation.
                    Volatile.Write(ref _exitTask, null);
                    completion.SetException(exception);
                }
            }
        }

        if (!exitTask.IsCompleted && exitTask.AsyncState is AsyncLocal<bool> { Value: true, })
        {
            return;
        }

        await exitTask.ConfigureAwait(false);
    }

    /// <summary>
    /// Releases the guarded resource asynchronously.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous release operation.</returns>
    [Release]
    protected abstract ValueTask ExitAsync();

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
    internal sealed class DeferredGuard<TState> : AsyncRaiiGuard
    {
        private TState _callbackState;

        private Func<TState, ValueTask> _action;

        /// <summary>
        /// Initializes a new instance of the <see cref="DeferredGuard{TState}"/> class.
        /// </summary>
        /// <param name="state">State passed to the callback.</param>
        /// <param name="action">Callback invoked on exit.</param>
        /// <param name="enableFinalizer">Whether to run the callback during finalization.</param>
        internal DeferredGuard(TState state, Func<TState, ValueTask> action, bool enableFinalizer)
            : base(enableFinalizer)
        {
            _callbackState = state;
            _action = action;
        }

        /// <summary>
        /// Checks the disposed case of <see cref="AsyncRaiiGuard.State"/> with a single
        /// volatile read for the Native AOT tracker scan.
        /// </summary>
        /// <remarks>
        /// Keep this condition in sync with <see cref="AsyncRaiiGuard.IsDisposed"/>.
        /// A pending attempt may still fail. The tracker must retain its weak registration
        /// so a later cleanup can retry the callback.
        /// </remarks>
        /// <returns>True only after successful asynchronous cleanup.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool HasCompletedExit()
        {
            return Volatile.Read(ref _exitTask) is { IsCompletedSuccessfully: true, };
        }

        /// <inheritdoc/>
        protected override async ValueTask ExitAsync()
        {
            await _action(_callbackState).ConfigureAwait(false);
            _callbackState = default!;
            _action = null!;
        }
    }
}