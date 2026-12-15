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

    /// <summary>
    /// Verifies that the finalizer catches and suppresses exceptions thrown by ExitAsync when DisposeAsync is forgotten.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Finalizer_Suppresses_ExitAsync_Exception_When_DisposeAsync_Is_Forgotten(bool throwSynchronously)
    {
        var tracker = new FinalizerTracker();
        CreateUnreferencedThrowingAsyncGuard(tracker, throwSynchronously);

        for (var i = 0; i < 10 && tracker.ExitCount == 0; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(tracker.ExitCount).IsEqualTo(1);
    }

    /// <summary>
    /// Verifies that a failed explicit DisposeAsync suppresses finalization so ExitAsync is not re-run by the finalizer.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Finalizer_Does_Not_Rerun_ExitAsync_After_Failed_Explicit_DisposeAsync(bool throwSynchronously)
    {
        var tracker = new FinalizerTracker();
        var (weakGuard, threw, isDisposedAfterFailure) = await Task.Run(
            () => InvokeAndAbandonFailingDisposeAsync(tracker, throwSynchronously));
        await Task.Yield();

        for (var i = 0; i < 10 && weakGuard.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(threw).IsTrue();
        await Assert.That(isDisposedAfterFailure).IsFalse();
        await Assert.That(weakGuard.IsAlive).IsFalse();
        await Assert.That(tracker.ExitCount).IsEqualTo(1);
    }

    /// <summary>
    /// Verifies that State transitions from Active to Disposing during ExitAsync and Disposed after DisposeAsync,
    /// and that ThrowIfDisposingOrDisposed throws during ExitAsync while ThrowIfDisposed does not.
    /// </summary>
    [Test]
    public async Task State_Transitions_And_ThrowIfDisposingOrDisposed_During_Lifecycle()
    {
        var guard = StateObservingAsyncGuard.Enter();

        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Active);
        guard.EnsureNotDisposed();
        guard.EnsureActive();

        await guard.DisposeAsync().AsTask().WaitAsync(_timeout);

        await Assert.That(guard.StateBeforeAwaitInExit).IsEqualTo(RaiiGuardState.Disposing);
        await Assert.That(guard.StateAfterAwaitInExit).IsEqualTo(RaiiGuardState.Disposing);
        await Assert.That(guard.ThrowIfDisposedThrewDuringExit).IsFalse();
        await Assert.That(guard.ThrowIfDisposingOrDisposedThrewDuringExit).IsTrue();
        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Disposed);
        await Assert.That(() => guard.EnsureNotDisposed()).Throws<ObjectDisposedException>();
        await Assert.That(() => guard.EnsureActive()).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies that re-entrant DisposeAsync inside ExitAsync preserves Disposing state until the outer DisposeAsync completes.
    /// </summary>
    [Test]
    public async Task Reentrant_DisposeAsync_Keeps_Disposing_State_Until_Outer_Completes()
    {
        var guard = ReentrantExitAsyncGuard.Enter();
        await guard.DisposeAsync().AsTask().WaitAsync(_timeout);

        await Assert.That(guard.StateAfterReentry).IsEqualTo(RaiiGuardState.Disposing);
        await Assert.That(guard.ThrowIfDisposingOrDisposedThrewAfterReentry).IsTrue();
        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Disposed);
    }

    /// <summary>
    /// Verifies that when ExitAsync fails, State reverts to Active so ThrowIfDisposingOrDisposed passes before retry.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ExitAsync_Failure_Reverts_State_To_Active_And_Allows_Retry(bool throwSynchronously)
    {
        var guard = RetryableExitAsyncGuard.Enter(failNext: true, throwSynchronously);

        await Assert.That(async () => await guard.DisposeAsync()).Throws<InvalidOperationException>();
        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Active);
        guard.EnsureActive();

        guard.FailNext = false;
        await guard.DisposeAsync();

        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Disposed);
        await Assert.That(() => guard.EnsureActive()).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies that a concurrent observer sees Disposing and ThrowIfDisposingOrDisposed throws while ExitAsync is in progress,
    /// and that failure reverts the state to Active whereas success transitions to Disposed.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Concurrent_Observer_Sees_Disposing_State_While_ExitAsync_Is_In_Progress(bool fail)
    {
        var control = new SlowExitControl();
        var guard = await SlowExitAsyncGuard.EnterAsync(control);

        var disposeTask = guard.DisposeAsync().AsTask();
        await control.ExitStarted.Task.WaitAsync(_timeout);

        var observedState = guard.CurrentState;
        var throwIfDisposedThrew = DidThrowObjectDisposed(guard.EnsureNotDisposed);
        var throwIfDisposingOrDisposedThrew = DidThrowObjectDisposed(guard.EnsureActive);

        control.ReleaseExit.SetResult(fail ? new InvalidOperationException("Exit failed.") : null);
        if (fail)
        {
            await Assert.That(async () => await disposeTask.WaitAsync(_timeout)).Throws<InvalidOperationException>();
            await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Active);
            guard.EnsureActive();
        }
        else
        {
            await disposeTask.WaitAsync(_timeout);
            await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Disposed);
            await Assert.That(() => guard.EnsureActive()).Throws<ObjectDisposedException>();
        }

        await Assert.That(observedState).IsEqualTo(RaiiGuardState.Disposing);
        await Assert.That(throwIfDisposedThrew).IsFalse();
        await Assert.That(throwIfDisposingOrDisposedThrew).IsTrue();
    }

    private static bool DidThrowObjectDisposed(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CreateUnreferencedAsyncGuard(FinalizerTracker tracker)
    {
#pragma warning disable CA2000
        _ = FinalizerAsyncGuard.Enter(tracker);
#pragma warning restore CA2000
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CreateUnreferencedThrowingAsyncGuard(FinalizerTracker tracker, bool throwSynchronously)
    {
#pragma warning disable CA2000
        _ = ThrowingFinalizerAsyncGuard.Enter(tracker, throwSynchronously);
#pragma warning restore CA2000
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(WeakReference WeakGuard, bool Threw, bool IsDisposedAfterFailure)> InvokeAndAbandonFailingDisposeAsync(
        FinalizerTracker tracker,
        bool throwSynchronously)
    {
        var guard = ThrowingFinalizerAsyncGuard.Enter(tracker, throwSynchronously);
        var threw = false;
        try
        {
            await guard.DisposeAsync();
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }

        return (new(guard), threw, guard.IsDisposed);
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

    private sealed class ThrowingFinalizerAsyncGuard : AsyncRaiiGuard
    {
        private readonly FinalizerTracker _tracker;

        private readonly bool _throwSynchronously;

        private ThrowingFinalizerAsyncGuard(FinalizerTracker tracker, bool throwSynchronously)
        {
            _tracker = tracker;
            _throwSynchronously = throwSynchronously;
        }

        public static ThrowingFinalizerAsyncGuard Enter(FinalizerTracker tracker, bool throwSynchronously)
        {
            return new(tracker, throwSynchronously);
        }

        protected override ValueTask ExitAsync()
        {
            _tracker.Increment();
            if (_throwSynchronously)
            {
                throw new InvalidOperationException("Sync finalizer exit failure.");
            }

            return ThrowAsync();

            static async ValueTask ThrowAsync()
            {
                await Task.Yield();
                throw new InvalidOperationException("Async finalizer exit failure.");
            }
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

        public RaiiGuardState CurrentState
        {
            get
            {
                return State;
            }
        }

        public RaiiGuardState? StateAfterReentry { get; private set; }

        public bool? ThrowIfDisposingOrDisposedThrewAfterReentry { get; private set; }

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
            StateAfterReentry = State;
            ThrowIfDisposingOrDisposedThrewAfterReentry = DidThrowObjectDisposed(ThrowIfDisposingOrDisposed);
        }
    }

    private sealed class StateObservingAsyncGuard : AsyncRaiiGuard
    {
        private StateObservingAsyncGuard()
        {
        }

        public RaiiGuardState CurrentState
        {
            get
            {
                return State;
            }
        }

        public RaiiGuardState? StateBeforeAwaitInExit { get; private set; }

        public RaiiGuardState? StateAfterAwaitInExit { get; private set; }

        public bool? ThrowIfDisposedThrewDuringExit { get; private set; }

        public bool? ThrowIfDisposingOrDisposedThrewDuringExit { get; private set; }

        public static StateObservingAsyncGuard Enter()
        {
            return new();
        }

        public void EnsureNotDisposed()
        {
            ThrowIfDisposed();
        }

        public void EnsureActive()
        {
            ThrowIfDisposingOrDisposed();
        }

        protected override async ValueTask ExitAsync()
        {
            StateBeforeAwaitInExit = State;
            await Task.Yield();
            StateAfterAwaitInExit = State;
            ThrowIfDisposedThrewDuringExit = DidThrowObjectDisposed(ThrowIfDisposed);
            ThrowIfDisposingOrDisposedThrewDuringExit = DidThrowObjectDisposed(ThrowIfDisposingOrDisposed);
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

        public RaiiGuardState CurrentState
        {
            get
            {
                return State;
            }
        }

        public void EnsureNotDisposed()
        {
            ThrowIfDisposed();
        }

        public void EnsureActive()
        {
            ThrowIfDisposingOrDisposed();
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

        public RaiiGuardState CurrentState
        {
            get
            {
                return State;
            }
        }

        public static RetryableExitAsyncGuard Enter(bool failNext, bool throwSynchronously)
        {
            return new(failNext, throwSynchronously);
        }

        public void EnsureActive()
        {
            ThrowIfDisposingOrDisposed();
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

    /// <summary>
    /// Verifies that From throws ArgumentNullException when given a null reference-type async disposable.
    /// </summary>
    [Test]
    public async Task From_Null_Throws_ArgumentNullException()
    {
        await Assert.That(() => AsyncRaiiGuard.From<SpyAsyncDisposable>(null!)).Throws<ArgumentNullException>();
    }

    /// <summary>
    /// Verifies that From disposes a reference-type async disposable once, clears its reference for GC, and throws ObjectDisposedException from Value after disposal.
    /// </summary>
    [Test]
    public async Task From_Reference_Type_Disposes_Once_And_Clears_Reference()
    {
        var (guard, targetRef, getCount) = CreateFromAsyncGuard();
        await Assert.That(HasActiveValue(guard)).IsTrue();

        await guard.DisposeAsync();
        await guard.DisposeAsync();

        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(getCount()).IsEqualTo(1);
        await Assert.That(() => guard.Value).Throws<ObjectDisposedException>();

        for (var i = 0; i < 10 && targetRef.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(targetRef.IsAlive).IsFalse();
        GC.KeepAlive(guard);
    }

    /// <summary>
    /// Verifies that From returns a generic AsyncRaiiGuard implementing IRaiiGuard&lt;T&gt; (covariant) for both reference and value types while active and throws after disposal.
    /// </summary>
    [Test]
    public async Task From_Exposes_Value_While_Active_And_Throws_After_DisposeAsync()
    {
        var resource = new SpyAsyncDisposable(() => ValueTask.CompletedTask);
        await using var refGuard = AsyncRaiiGuard.From(resource);
        IRaiiGuard<SpyAsyncDisposable> typedInterface = refGuard;
        IRaiiGuard<IAsyncDisposable> covariantInterface = refGuard;
        await Assert.That(refGuard).IsTypeOf<AsyncRaiiGuard<SpyAsyncDisposable>>();
        await Assert.That(refGuard.Value).IsSameReferenceAs(resource);
        await Assert.That(typedInterface.Value).IsSameReferenceAs(resource);
        await Assert.That(covariantInterface.Value).IsSameReferenceAs(resource);
        await Assert.That(covariantInterface.IsDisposed).IsFalse();

        await refGuard.DisposeAsync();
        await Assert.That(covariantInterface.IsDisposed).IsTrue();
        await Assert.That(() => refGuard.Value).Throws<ObjectDisposedException>();
        await Assert.That(() => typedInterface.Value).Throws<ObjectDisposedException>();
        await Assert.That(() => covariantInterface.Value).Throws<ObjectDisposedException>();

        var count = 0;
        await using var valueGuard = AsyncRaiiGuard.From(new ValueAsyncDisposable(42, () =>
        {
            Interlocked.Increment(ref count);
            return ValueTask.CompletedTask;
        }));
        IRaiiGuard<ValueAsyncDisposable> valueInterface = valueGuard;
        await Assert.That(valueGuard).IsTypeOf<AsyncRaiiGuard<ValueAsyncDisposable>>();
        await Assert.That(valueGuard.Value.Id).IsEqualTo(42);
        await Assert.That(valueInterface.Value.Id).IsEqualTo(42);

        await valueGuard.DisposeAsync();
        await Assert.That(count).IsEqualTo(1);
        await Assert.That(valueInterface.IsDisposed).IsTrue();
        await Assert.That(() => valueGuard.Value).Throws<ObjectDisposedException>();
        await Assert.That(() => valueInterface.Value).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies that Value throws ObjectDisposedException while DisposeAsync is in progress, both inside DisposeAsync and from an external observer.
    /// </summary>
    [Test]
    public async Task From_Value_Throws_While_Disposing()
    {
        var exitStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var threwInsideDispose = false;
        AsyncRaiiGuard<SpyAsyncDisposable>? guard = null;
        guard = AsyncRaiiGuard.From(new SpyAsyncDisposable(async () =>
        {
            threwInsideDispose = DidThrowObjectDisposed(() => _ = guard!.Value);
            exitStarted.SetResult();
            await releaseExit.Task;
        }));

        var disposeTask = guard.DisposeAsync().AsTask();
        await exitStarted.Task.WaitAsync(_timeout);

        var threwOnObserver = DidThrowObjectDisposed(() => _ = guard.Value);
        releaseExit.SetResult();
        await disposeTask.WaitAsync(_timeout);
        await guard.DisposeAsync();

        await Assert.That(threwInsideDispose).IsTrue();
        await Assert.That(threwOnObserver).IsTrue();
        await Assert.That(() => guard.Value).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies that From disposes a value-type async disposable struct at most once.
    /// </summary>
    [Test]
    public async Task From_Value_Type_Disposes_Once()
    {
        var count = 0;
        await using var guard = AsyncRaiiGuard.From(new ValueAsyncDisposable(1, async () =>
        {
            await Task.Yield();
            Interlocked.Increment(ref count);
        }));

        await guard.DisposeAsync();
        await guard.DisposeAsync();

        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(count).IsEqualTo(1);
    }

    /// <summary>
    /// Verifies that From preserves the wrapped async disposable and Value on failure so a subsequent DisposeAsync can retry.
    /// </summary>
    [Test]
    public async Task From_Failed_DisposeAsync_Allows_Retry()
    {
        var shouldFail = true;
        var count = 0;
        var resource = new SpyAsyncDisposable(async () =>
        {
            await Task.Yield();
            count++;
            if (!shouldFail)
            {
                return;
            }

            throw new InvalidOperationException("transient async failure");
        });
        await using var guard = AsyncRaiiGuard.From(resource);

        await Assert.That(async () => await guard.DisposeAsync()).Throws<InvalidOperationException>();
        await Assert.That(guard.IsDisposed).IsFalse();
        await Assert.That(guard.Value).IsSameReferenceAs(resource);

        shouldFail = false;
        await guard.DisposeAsync();

        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(count).IsEqualTo(2);
        await Assert.That(() => guard.Value).Throws<ObjectDisposedException>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool HasActiveValue(AsyncRaiiGuard<SpyAsyncDisposable> guard)
    {
        return guard.Value is not null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (AsyncRaiiGuard<SpyAsyncDisposable> Guard, WeakReference WeakTarget, Func<int> GetCount) CreateFromAsyncGuard()
    {
        var count = 0;
        var resource = new SpyAsyncDisposable(async () =>
        {
            await Task.Yield();
            Interlocked.Increment(ref count);
        });
        return (AsyncRaiiGuard.From(resource), new(resource), () => Volatile.Read(ref count));
    }

    private sealed class SpyAsyncDisposable(Func<ValueTask> onDisposeAsync) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            return onDisposeAsync();
        }
    }

    private readonly struct ValueAsyncDisposable(int id, Func<ValueTask> onDisposeAsync) : IAsyncDisposable
    {
        public int Id { get; } = id;

        public ValueTask DisposeAsync()
        {
            return onDisposeAsync();
        }
    }
}