// -----------------------------------------------------------------------
// <copyright file="AsyncRaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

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
    /// <summary>
    /// Publishes the completed exit task to all callers. A failed exit clears the field to allow a retry.
    /// </summary>
    private ExitAttempt? _exitAttempt;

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
            var completion = Volatile.Read(ref _exitAttempt)?.Completion.Task;
            return completion is { IsCompletedSuccessfully: true, } && completion.Result.IsCompletedSuccessfully;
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
    public async ValueTask DisposeAsync()
    {
        var attempt = Volatile.Read(ref _exitAttempt);
        if (attempt is null)
        {
            var newAttempt = new ExitAttempt();
            attempt = Interlocked.CompareExchange(ref _exitAttempt, newAttempt, null) ?? newAttempt;
            if (attempt == newAttempt)
            {
                var exit = attempt.RunAsync(this);
                try
                {
                    await exit.ConfigureAwait(false);
                    GC.SuppressFinalize(this);
                }
                finally
                {
                    // Reset before publishing failure so a caller can retry as soon as it observes the exception.
                    if (!exit.IsCompletedSuccessfully)
                    {
                        Volatile.Write(ref _exitAttempt, null);
                    }

                    attempt.Completion.SetResult(exit);
                }

                return;
            }
        }

        var completion = attempt.Completion.Task;
        if (!completion.IsCompleted && attempt.IsExecutingInCurrentContext)
        {
            return;
        }

        var completedExit = await completion.ConfigureAwait(false);
        await completedExit.ConfigureAwait(false);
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

    private sealed class ExitAttempt
    {
        /// <summary>
        /// Identifies re-entry across awaits. The attempt-specific key also survives nested disposal of other guards.
        /// </summary>
        private readonly AsyncLocal<bool> _isExecuting = new();

        public bool IsExecutingInCurrentContext
        {
            get
            {
                return _isExecuting.Value;
            }
        }

        public TaskCompletionSource<Task> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunAsync(AsyncRaiiGuard guard)
        {
            _isExecuting.Value = true;
            await guard.ExitAsync().ConfigureAwait(false);
        }
    }
}