// -----------------------------------------------------------------------
// <copyright file="AsyncRaiiGuardTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace TedToolkit.Raii.Tests;

/// <summary>
/// Tests for <see cref="AsyncRaiiGuard"/>.
/// </summary>
public sealed class AsyncRaiiGuardTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Verifies that entering via a static async factory and disposing runs ExitAsync once and marks IsDisposed via IRaiiGuard.
    /// </summary>
    [Test]
    public async Task EnterAsync_And_DisposeAsync_Runs_ExitAsync_Once()
    {
        var log = new List<string>();
        SimpleAsyncGuard guard;
        await using (guard = await SimpleAsyncGuard.EnterAsync(log))
        {
            IRaiiGuard raiiGuard = guard;
            await Assert.That(raiiGuard.IsDisposed).IsFalse();
            await Assert.That(log).IsEquivalentTo(["enter",]);
        }

        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(log).IsEquivalentTo(["enter", "exit",]);
    }

    /// <summary>
    /// Verifies that a synchronous-completing ExitAsync runs once and marks IsDisposed.
    /// </summary>
    [Test]
    public async Task Synchronous_ExitAsync_FastPath_Runs_Once()
    {
        var guard = SyncExitAsyncGuard.Enter();
        await guard.DisposeAsync();
        await guard.DisposeAsync();

        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(guard.ExitCount).IsEqualTo(1);
    }

    /// <summary>
    /// Verifies that concurrent DisposeAsync calls wait for a single successful exit.
    /// </summary>
    [Test]
    public async Task Concurrent_DisposeAsync_Waits_For_The_Running_ExitAsync()
    {
        var control = new SlowExitControl();
        var guard = await SlowExitAsyncGuard.EnterAsync(control);

        var firstDispose = guard.DisposeAsync().AsTask();
        await control.ExitStarted.Task.WaitAsync(_timeout);

        var secondDispose = guard.DisposeAsync().AsTask();
        var secondCompletedBeforeExit = secondDispose.IsCompleted;
        var disposedBeforeExit = guard.IsDisposed;

        control.ReleaseExit.SetResult(null);
        await Task.WhenAll(firstDispose, secondDispose).WaitAsync(_timeout);

        await Assert.That(secondCompletedBeforeExit).IsFalse();
        await Assert.That(disposedBeforeExit).IsFalse();
        await Assert.That(control.ExitCount).IsEqualTo(1);
        await Assert.That(guard.IsDisposed).IsTrue();
    }

    /// <summary>
    /// Verifies that all waiting callers observe the original failure or cancellation and disposal can be retried.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Concurrent_DisposeAsync_Shares_Failure_Or_Cancellation_And_Allows_Retry(bool canceled)
    {
        var control = new SlowExitControl();
        var guard = await SlowExitAsyncGuard.EnterAsync(control);
        Exception expected = canceled
            ? new OperationCanceledException(new CancellationToken(canceled: true))
            : new InvalidOperationException("Exit failed.");

        var firstDispose = guard.DisposeAsync().AsTask();
        await control.ExitStarted.Task.WaitAsync(_timeout);
        var secondDispose = guard.DisposeAsync().AsTask();
        control.ReleaseExit.SetResult(expected);

        var firstFailure = await Assert.That(async () => await firstDispose.WaitAsync(_timeout)).ThrowsException();
        var secondFailure = await Assert.That(async () => await secondDispose.WaitAsync(_timeout)).ThrowsException();
        await Assert.That(firstFailure).IsSameReferenceAs(expected);
        await Assert.That(secondFailure).IsSameReferenceAs(expected);
        await Assert.That(firstDispose.IsCanceled).IsEqualTo(canceled);
        await Assert.That(secondDispose.IsCanceled).IsEqualTo(canceled);
        await Assert.That(guard.IsDisposed).IsFalse();
        await Assert.That(control.ExitCount).IsEqualTo(1);

        await guard.DisposeAsync().AsTask().WaitAsync(_timeout);
        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(control.ExitCount).IsEqualTo(2);
    }

    /// <summary>
    /// Verifies that re-entrant DisposeAsync inside ExitAsync does not recurse or invoke ExitAsync twice.
    /// </summary>
    [Test]
    public async Task Reentrant_DisposeAsync_Inside_ExitAsync_Does_Not_Recurse()
    {
        var guard = ReentrantExitAsyncGuard.Enter();
        await guard.DisposeAsync().AsTask().WaitAsync(_timeout);

        await Assert.That(guard.ExitCount).IsEqualTo(1);
        await Assert.That(guard.IsDisposed).IsTrue();
    }

    /// <summary>
    /// Verifies that when ExitAsync fails, IsDisposed remains false and disposal can be retried until it succeeds.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ExitAsync_Failure_Leaves_NotDisposed_And_Allows_Retry(bool throwSynchronously)
    {
        var guard = RetryableExitAsyncGuard.Enter(failNext: true, throwSynchronously);

        await Assert.That(async () => await guard.DisposeAsync()).Throws<InvalidOperationException>();
        await Assert.That(guard.IsDisposed).IsFalse();
        await Assert.That(guard.Attempts).IsEqualTo(1);

        guard.FailNext = false;
        await guard.DisposeAsync();

        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(guard.Attempts).IsEqualTo(2);

        await guard.DisposeAsync();
        await Assert.That(guard.Attempts).IsEqualTo(2);
    }

    /// <summary>
    /// Verifies that ThrowIfDisposed throws ObjectDisposedException only after async disposal succeeds.
    /// </summary>
    [Test]
    public async Task ThrowIfDisposed_Throws_After_DisposeAsync()
    {
        var guard = SyncExitAsyncGuard.Enter();
        guard.EnsureNotDisposed();
        await guard.DisposeAsync();

        await Assert.That(() => guard.EnsureNotDisposed()).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies that the finalizer invokes ExitAsync when DisposeAsync is forgotten.
    /// </summary>
    [Test]
    public async Task Finalizer_Invokes_ExitAsync_When_DisposeAsync_Is_Forgotten()
    {
        var tracker = new FinalizerTracker();
        CreateUnreferencedAsyncGuard(tracker);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        await Assert.That(tracker.ExitCount).IsEqualTo(1);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CreateUnreferencedAsyncGuard(FinalizerTracker tracker)
    {
#pragma warning disable CA2000
        _ = FinalizerAsyncGuard.Enter(tracker);
#pragma warning restore CA2000
    }

    private sealed class FinalizerTracker
    {
        private int _exitCount;

        public int ExitCount
        {
            get
            {
                return Volatile.Read(ref _exitCount);
            }
        }

        public void Increment()
        {
            Interlocked.Increment(ref _exitCount);
        }
    }

    private sealed class FinalizerAsyncGuard : AsyncRaiiGuard
    {
        private readonly FinalizerTracker _tracker;

        private FinalizerAsyncGuard(FinalizerTracker tracker)
        {
            _tracker = tracker;
        }

        public static FinalizerAsyncGuard Enter(FinalizerTracker tracker)
        {
            return new(tracker);
        }

        protected override async ValueTask ExitAsync()
        {
            await Task.Yield();
            _tracker.Increment();
        }
    }

    private sealed class SimpleAsyncGuard : AsyncRaiiGuard
    {
        private readonly List<string> _log;

        private SimpleAsyncGuard(List<string> log)
        {
            _log = log;
        }

        public static async ValueTask<SimpleAsyncGuard> EnterAsync(List<string> log, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            log.Add("enter");
            return new(log);
        }

        protected override async ValueTask ExitAsync()
        {
            await Task.Yield();
            _log.Add("exit");
        }
    }

    private sealed class SyncExitAsyncGuard : AsyncRaiiGuard
    {
        private int _exitCount;

        private SyncExitAsyncGuard()
        {
        }

        public int ExitCount
        {
            get
            {
                return Volatile.Read(ref _exitCount);
            }
        }

        public static SyncExitAsyncGuard Enter()
        {
            return new();
        }

        public void EnsureNotDisposed()
        {
            ThrowIfDisposed();
        }

        protected override ValueTask ExitAsync()
        {
            Interlocked.Increment(ref _exitCount);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ReentrantExitAsyncGuard : AsyncRaiiGuard
    {
        private int _exitCount;

        private ReentrantExitAsyncGuard()
        {
        }

        public int ExitCount
        {
            get
            {
                return Volatile.Read(ref _exitCount);
            }
        }

        public static ReentrantExitAsyncGuard Enter()
        {
            return new();
        }

        protected override async ValueTask ExitAsync()
        {
            Interlocked.Increment(ref _exitCount);
            await DisposeAsync();
            await Task.Yield();
            await DisposeAsync();
        }
    }

    private sealed class SlowExitControl
    {
        private int _exitCount;

        public TaskCompletionSource ExitStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<Exception?> ReleaseExit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ExitCount
        {
            get
            {
                return Volatile.Read(ref _exitCount);
            }
        }

        public int IncrementExit()
        {
            return Interlocked.Increment(ref _exitCount);
        }
    }

    private sealed class SlowExitAsyncGuard : AsyncRaiiGuard
    {
        private readonly SlowExitControl _control;

        private SlowExitAsyncGuard(SlowExitControl control)
        {
            _control = control;
        }

        public static async ValueTask<SlowExitAsyncGuard> EnterAsync(SlowExitControl control, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.CompletedTask;
            return new(control);
        }

        protected override async ValueTask ExitAsync()
        {
            if (_control.IncrementExit() == 1)
            {
                _control.ExitStarted.SetResult();
                var failure = await _control.ReleaseExit.Task;
                if (failure is not null)
                {
                    throw failure;
                }
            }
        }
    }

    private sealed class RetryableExitAsyncGuard : AsyncRaiiGuard
    {
        private readonly bool _throwSynchronously;

        private RetryableExitAsyncGuard(bool failNext, bool throwSynchronously)
        {
            FailNext = failNext;
            _throwSynchronously = throwSynchronously;
        }

        public bool FailNext { get; set; }

        public int Attempts { get; private set; }

        public static RetryableExitAsyncGuard Enter(bool failNext, bool throwSynchronously)
        {
            return new(failNext, throwSynchronously);
        }

        protected override ValueTask ExitAsync()
        {
            Attempts++;
            if (!FailNext)
            {
                return ValueTask.CompletedTask;
            }

            if (_throwSynchronously)
            {
                throw new InvalidOperationException("Sync exit failure.");
            }

            return ThrowAsync();

            static async ValueTask ThrowAsync()
            {
                await Task.Yield();
                throw new InvalidOperationException("Async exit failure.");
            }
        }
    }
}