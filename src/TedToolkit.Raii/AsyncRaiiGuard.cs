// -----------------------------------------------------------------------
// <copyright file="AsyncRaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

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
    private static readonly Task _disposedTask = Task.CompletedTask;

    /// <summary>
    /// Holds <see langword="null"/> when disposal can start, the shared completion task while cleanup runs,
    /// or <see cref="_disposedTask"/> after successful cleanup.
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
            return Volatile.Read(ref _exitTask) == _disposedTask;
        }
    }

    /// <summary>
    /// Releases the guarded resource asynchronously.
    /// </summary>
    /// <remarks>
    /// Concurrent callers await the same <see cref="ExitAsync"/> attempt and observe its result.
    /// Re-entrant calls in the execution context flowing from <see cref="ExitAsync"/> complete immediately
    /// to avoid awaiting their own cleanup. A successful exit completes disposal. If the exit throws,
    /// <see cref="IsDisposed"/> remains <see langword="false"/> and a later call can retry.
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
            var isExecuting = new AsyncLocal<bool>();
            var completion = new TaskCompletionSource(isExecuting, TaskCreationOptions.RunContinuationsAsynchronously);
            exitTask = Interlocked.CompareExchange(ref _exitTask, completion.Task, null);
            if (exitTask is null)
            {
                try
                {
                    await RunExitAsync(isExecuting).ConfigureAwait(false);
                    GC.SuppressFinalize(this);
                    Volatile.Write(ref _exitTask, _disposedTask);
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    // Clear the attempt before waking callers. Forward the original exception so each
                    // caller's async ValueTask preserves cancellation.
                    Volatile.Write(ref _exitTask, null);
                    completion.SetException(exception);
                }

                exitTask = completion.Task;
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
    protected abstract ValueTask ExitAsync();

    /// <summary>
    /// Throws an <see cref="ObjectDisposedException"/> if this guard has already been disposed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
    }

    private async ValueTask RunExitAsync(AsyncLocal<bool> isExecuting)
    {
        // Scope the re-entry marker to cleanup so it flows across awaits without marking the caller.
        isExecuting.Value = true;
        await ExitAsync().ConfigureAwait(false);
    }
}