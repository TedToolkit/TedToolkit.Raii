// -----------------------------------------------------------------------
// <copyright file="AsyncRaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using TedToolkit.Annotations.Ownership;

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
    /// <remarks>
    /// Runs as a last-resort fallback when <see cref="DisposeAsync"/> was never attempted and suppresses any cleanup exception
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
    /// Creates an <see cref="AsyncRaiiGuard{T}"/> taking ownership of <paramref name="disposable"/>.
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
    [return: Ownership(OwnershipKind.TRANSFERRED)]
    public static AsyncRaiiGuard<T> From<T>([Ownership(OwnershipKind.TRANSFERRED)] T disposable)
        where T : IAsyncDisposable
    {
        // Skip the null check for value types so JIT eliminates it without boxing.
        if (!typeof(T).IsValueType)
        {
            ArgumentNullException.ThrowIfNull(disposable);
        }

        return new(disposable);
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
    [ReleaseMethod]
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
}