// -----------------------------------------------------------------------
// <copyright file="RaiiGuardTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace TedToolkit.Raii.Tests;

/// <summary>
/// Tests for <see cref="RaiiGuard"/>.
/// </summary>
public sealed class RaiiGuardTests
{
    /// <summary>
    /// Verifies that entering via a static factory and disposing runs Exit once and marks IsDisposed via IRaiiGuard.
    /// </summary>
    [Test]
    public async Task Enter_And_Dispose_Runs_Exit_Once()
    {
        var log = new List<string>();
        SimpleGuard guard;
        using (guard = SimpleGuard.Enter(log))
        {
            IRaiiGuard raiiGuard = guard;
            await Assert.That(raiiGuard.IsDisposed).IsFalse();
            await Assert.That(log).IsEquivalentTo(["enter",]);
        }

        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(log).IsEquivalentTo(["enter", "exit",]);
    }

    /// <summary>
    /// Verifies that calling Dispose multiple times invokes Exit strictly once.
    /// </summary>
    [Test]
    public async Task Dispose_Multiple_Times_Invokes_Exit_Once()
    {
        var guard = CountingGuard.Enter();
        guard.Dispose();
        guard.Dispose();
        guard.Dispose();

        await Assert.That(guard.ExitCount).IsEqualTo(1);
        await Assert.That(guard.IsDisposed).IsTrue();
    }

    /// <summary>
    /// Verifies that concurrent Dispose calls across multiple threads invoke Exit strictly once.
    /// </summary>
    [Test]
    public async Task Concurrent_Dispose_Invokes_Exit_Once()
    {
        using var guard = CountingGuard.Enter();
        using var gate = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 16)
            .Select(_ => Task.Run(() =>
            {
                gate.Wait();
                guard.Dispose();
            }))
            .ToArray();

        gate.Set();
        await Task.WhenAll(tasks);

        await Assert.That(guard.ExitCount).IsEqualTo(1);
        await Assert.That(guard.IsDisposed).IsTrue();
    }

    /// <summary>
    /// Verifies that a concurrent Dispose call returns only after the running exit completes.
    /// </summary>
    [Test]
    public async Task Concurrent_Dispose_Waits_For_The_Running_Exit()
    {
        var timeout = TimeSpan.FromSeconds(10);
        var exitStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseExit = new ManualResetEventSlim();
        using var guard = CountingGuard.Enter(() =>
        {
            exitStarted.SetResult();
            releaseExit.Wait();
        });

        var firstDispose = Task.Run(guard.Dispose);
        Task<bool> secondDispose;
        try
        {
            await exitStarted.Task.WaitAsync(timeout);
            var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            secondDispose = Task.Factory.StartNew(
                () =>
                {
                    secondStarted.SetResult();
                    guard.Dispose();
                    return guard.IsDisposed;
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            await secondStarted.Task.WaitAsync(timeout);
            await Assert.That(() => secondDispose.WaitAsync(TimeSpan.FromMilliseconds(250))).Throws<TimeoutException>();
        }
        finally
        {
            releaseExit.Set();
        }

        await firstDispose.WaitAsync(timeout);
        var disposedWhenSecondReturned = await secondDispose.WaitAsync(timeout);
        await Assert.That(disposedWhenSecondReturned).IsTrue();
        await Assert.That(guard.ExitCount).IsEqualTo(1);
    }

    /// <summary>
    /// Verifies that same-thread re-entry returns while cleanup is still running and the outer call completes disposal.
    /// </summary>
    [Test]
    public async Task Reentrant_Dispose_Returns_While_Exit_Is_Running()
    {
        var guard = ReentrantExitGuard.Enter();
        guard.Dispose();

        await Assert.That(guard.IsDisposedAfterReentry).IsFalse();
        await Assert.That(guard.ExitCount).IsEqualTo(1);
        await Assert.That(guard.IsDisposed).IsTrue();
    }

    /// <summary>
    /// Verifies that when Exit throws, IsDisposed remains false and disposal can be retried until it succeeds.
    /// </summary>
    [Test]
    public async Task Exit_Failure_Leaves_NotDisposed_And_Allows_Retry()
    {
        var guard = RetryableExitGuard.Enter(failNext: true);

        await Assert.That(() => guard.Dispose()).Throws<InvalidOperationException>();
        await Assert.That(guard.IsDisposed).IsFalse();
        await Assert.That(guard.Attempts).IsEqualTo(1);

        guard.FailNext = false;
        guard.Dispose();

        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(guard.Attempts).IsEqualTo(2);

        guard.Dispose();
        await Assert.That(guard.Attempts).IsEqualTo(2);
    }

    /// <summary>
    /// Verifies that ThrowIfDisposed throws ObjectDisposedException only after disposal succeeds.
    /// </summary>
    [Test]
    public async Task ThrowIfDisposed_Throws_After_Dispose()
    {
        var guard = CountingGuard.Enter();
        guard.EnsureNotDisposed();
        guard.Dispose();

        await Assert.That(() => guard.EnsureNotDisposed()).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies that the finalizer invokes Exit when Dispose is forgotten.
    /// </summary>
    [Test]
    public async Task Finalizer_Invokes_Exit_When_Dispose_Is_Forgotten()
    {
        var tracker = new FinalizerTracker();
        CreateUnreferencedGuard(tracker);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        await Assert.That(tracker.ExitCount).IsEqualTo(1);
    }

    /// <summary>
    /// Verifies that the finalizer catches and suppresses exceptions thrown by Exit when Dispose is forgotten.
    /// </summary>
    [Test]
    public async Task Finalizer_Suppresses_Exit_Exception_When_Dispose_Is_Forgotten()
    {
        var tracker = new FinalizerTracker();
        CreateUnreferencedThrowingGuard(tracker);

        for (var i = 0; i < 10 && tracker.ExitCount == 0; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(tracker.ExitCount).IsEqualTo(1);
    }

    /// <summary>
    /// Verifies that a failed explicit Dispose suppresses finalization so Exit is not re-run by the finalizer.
    /// </summary>
    [Test]
    public async Task Finalizer_Does_Not_Rerun_Exit_After_Failed_Explicit_Dispose()
    {
        var tracker = new FinalizerTracker();
        var (weakGuard, threw, isDisposedAfterFailure) = InvokeAndAbandonFailingDispose(tracker);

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
    /// Verifies that State transitions from Active to Disposing during Exit and Disposed after Dispose,
    /// and that ThrowIfDisposingOrDisposed throws during Exit while ThrowIfDisposed does not.
    /// </summary>
    [Test]
    public async Task State_Transitions_And_ThrowIfDisposingOrDisposed_During_Lifecycle()
    {
        var guard = StateObservingGuard.Enter();

        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Active);
        guard.EnsureNotDisposed();
        guard.EnsureActive();

        guard.Dispose();

        await Assert.That(guard.StateDuringExit).IsEqualTo(RaiiGuardState.Disposing);
        await Assert.That(guard.ThrowIfDisposedThrewDuringExit).IsFalse();
        await Assert.That(guard.ThrowIfDisposingOrDisposedThrewDuringExit).IsTrue();
        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Disposed);
        await Assert.That(() => guard.EnsureNotDisposed()).Throws<ObjectDisposedException>();
        await Assert.That(() => guard.EnsureActive()).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies that re-entrant Dispose inside Exit preserves Disposing state until the outer Dispose completes.
    /// </summary>
    [Test]
    public async Task Reentrant_Dispose_Keeps_Disposing_State_Until_Outer_Completes()
    {
        var guard = ReentrantExitGuard.Enter();
        guard.Dispose();

        await Assert.That(guard.StateAfterReentry).IsEqualTo(RaiiGuardState.Disposing);
        await Assert.That(guard.ThrowIfDisposingOrDisposedThrewAfterReentry).IsTrue();
        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Disposed);
    }

    /// <summary>
    /// Verifies that when Exit throws, State reverts to Active so ThrowIfDisposingOrDisposed passes before retry.
    /// </summary>
    [Test]
    public async Task Exit_Failure_Reverts_State_To_Active_And_Allows_Retry()
    {
        var guard = RetryableExitGuard.Enter(failNext: true);

        await Assert.That(() => guard.Dispose()).Throws<InvalidOperationException>();
        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Active);
        guard.EnsureActive();

        guard.FailNext = false;
        guard.Dispose();

        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Disposed);
        await Assert.That(() => guard.EnsureActive()).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies that a concurrent observer sees Disposing and ThrowIfDisposingOrDisposed throws while Exit is blocked.
    /// </summary>
    [Test]
    public async Task Concurrent_Observer_Sees_Disposing_State_While_Exit_Is_Blocked()
    {
        var timeout = TimeSpan.FromSeconds(10);
        var exitStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseExit = new ManualResetEventSlim();
        using var guard = StateObservingGuard.Enter(() =>
        {
            exitStarted.SetResult();
            releaseExit.Wait();
        });

        var disposeTask = Task.Run(guard.Dispose);
        RaiiGuardState observedState;
        bool throwIfDisposedThrew;
        bool throwIfDisposingOrDisposedThrew;
        try
        {
            await exitStarted.Task.WaitAsync(timeout);
            observedState = guard.CurrentState;
            throwIfDisposedThrew = DidThrowObjectDisposed(guard.EnsureNotDisposed);
            throwIfDisposingOrDisposedThrew = DidThrowObjectDisposed(guard.EnsureActive);
        }
        finally
        {
            releaseExit.Set();
        }

        await disposeTask.WaitAsync(timeout);

        await Assert.That(observedState).IsEqualTo(RaiiGuardState.Disposing);
        await Assert.That(throwIfDisposedThrew).IsFalse();
        await Assert.That(throwIfDisposingOrDisposedThrew).IsTrue();
        await Assert.That(guard.CurrentState).IsEqualTo(RaiiGuardState.Disposed);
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
    private static void CreateUnreferencedGuard(FinalizerTracker tracker)
    {
#pragma warning disable CA2000
        _ = FinalizerGuard.Enter(tracker);
#pragma warning restore CA2000
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CreateUnreferencedThrowingGuard(FinalizerTracker tracker)
    {
#pragma warning disable CA2000
        _ = ThrowingFinalizerGuard.Enter(tracker);
#pragma warning restore CA2000
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference WeakGuard, bool Threw, bool IsDisposedAfterFailure) InvokeAndAbandonFailingDispose(
        FinalizerTracker tracker)
    {
        var guard = ThrowingFinalizerGuard.Enter(tracker);
        var threw = false;
        try
        {
            guard.Dispose();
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

    private sealed class FinalizerGuard : RaiiGuard
    {
        private readonly FinalizerTracker _tracker;

        private FinalizerGuard(FinalizerTracker tracker)
        {
            _tracker = tracker;
        }

        public static FinalizerGuard Enter(FinalizerTracker tracker)
        {
            return new(tracker);
        }

        protected override void Exit()
        {
            _tracker.Increment();
        }
    }

    private sealed class ThrowingFinalizerGuard : RaiiGuard
    {
        private readonly FinalizerTracker _tracker;

        private ThrowingFinalizerGuard(FinalizerTracker tracker)
        {
            _tracker = tracker;
        }

        public static ThrowingFinalizerGuard Enter(FinalizerTracker tracker)
        {
            return new(tracker);
        }

        protected override void Exit()
        {
            _tracker.Increment();
            throw new InvalidOperationException("Finalizer exit failure.");
        }
    }

    private sealed class SimpleGuard : RaiiGuard
    {
        private readonly List<string> _log;

        private SimpleGuard(List<string> log)
        {
            _log = log;
        }

        public static SimpleGuard Enter(List<string> log)
        {
            log.Add("enter");
            return new(log);
        }

        protected override void Exit()
        {
            _log.Add("exit");
        }
    }

    private sealed class CountingGuard : RaiiGuard
    {
        private readonly Action? _onExit;

        private int _exitCount;

        private CountingGuard(Action? onExit)
        {
            _onExit = onExit;
        }

        public int ExitCount
        {
            get
            {
                return Volatile.Read(ref _exitCount);
            }
        }

        public static CountingGuard Enter(Action? onExit = null)
        {
            return new(onExit);
        }

        public void EnsureNotDisposed()
        {
            ThrowIfDisposed();
        }

        protected override void Exit()
        {
            Interlocked.Increment(ref _exitCount);
            _onExit?.Invoke();
        }
    }

    private sealed class ReentrantExitGuard : RaiiGuard
    {
        private int _exitCount;

        private ReentrantExitGuard()
        {
        }

        public int ExitCount
        {
            get
            {
                return Volatile.Read(ref _exitCount);
            }
        }

        public bool? IsDisposedAfterReentry { get; private set; }

        public RaiiGuardState? StateAfterReentry { get; private set; }

        public bool? ThrowIfDisposingOrDisposedThrewAfterReentry { get; private set; }

        public RaiiGuardState CurrentState
        {
            get
            {
                return State;
            }
        }

        public static ReentrantExitGuard Enter()
        {
            return new();
        }

        protected override void Exit()
        {
            Interlocked.Increment(ref _exitCount);
            Dispose();
            IsDisposedAfterReentry = IsDisposed;
            StateAfterReentry = State;
            ThrowIfDisposingOrDisposedThrewAfterReentry = DidThrowObjectDisposed(ThrowIfDisposingOrDisposed);
        }
    }

    private sealed class StateObservingGuard : RaiiGuard
    {
        private readonly Action? _onExit;

        private StateObservingGuard(Action? onExit)
        {
            _onExit = onExit;
        }

        public RaiiGuardState CurrentState
        {
            get
            {
                return State;
            }
        }

        public RaiiGuardState? StateDuringExit { get; private set; }

        public bool? ThrowIfDisposedThrewDuringExit { get; private set; }

        public bool? ThrowIfDisposingOrDisposedThrewDuringExit { get; private set; }

        public static StateObservingGuard Enter(Action? onExit = null)
        {
            return new(onExit);
        }

        public void EnsureNotDisposed()
        {
            ThrowIfDisposed();
        }

        public void EnsureActive()
        {
            ThrowIfDisposingOrDisposed();
        }

        protected override void Exit()
        {
            StateDuringExit = State;
            ThrowIfDisposedThrewDuringExit = DidThrowObjectDisposed(ThrowIfDisposed);
            ThrowIfDisposingOrDisposedThrewDuringExit = DidThrowObjectDisposed(ThrowIfDisposingOrDisposed);
            _onExit?.Invoke();
        }
    }

    private sealed class RetryableExitGuard : RaiiGuard
    {
        private RetryableExitGuard(bool failNext)
        {
            FailNext = failNext;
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

        public static RetryableExitGuard Enter(bool failNext)
        {
            return new(failNext);
        }

        public void EnsureActive()
        {
            ThrowIfDisposingOrDisposed();
        }

        protected override void Exit()
        {
            Attempts++;
            if (!FailNext)
            {
                return;
            }

            throw new InvalidOperationException("Transient exit failure.");
        }
    }

    /// <summary>
    /// Verifies that From throws ArgumentNullException when given a null reference-type disposable.
    /// </summary>
    [Test]
    public async Task From_Null_Throws_ArgumentNullException()
    {
        await Assert.That(() => RaiiGuard.From<SpyDisposable>(null!)).Throws<ArgumentNullException>();
    }

    /// <summary>
    /// Verifies that From disposes a reference-type disposable once, clears its reference for GC, and throws ObjectDisposedException from Value after disposal.
    /// </summary>
    [Test]
    public async Task From_Reference_Type_Disposes_Once_And_Clears_Reference()
    {
        var (guard, targetRef, getCount) = CreateFromGuard();
        await Assert.That(HasActiveValue(guard)).IsTrue();

        guard.Dispose();
        guard.Dispose();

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
    /// Verifies that From returns a generic RaiiGuard implementing IRaiiGuard&lt;T&gt; (covariant) for both reference and value types while active and throws after disposal.
    /// </summary>
    [Test]
    public async Task From_Exposes_Value_While_Active_And_Throws_After_Dispose()
    {
        var resource = new SpyDisposable(() => { });
        using var refGuard = RaiiGuard.From(resource);
        IRaiiGuard<SpyDisposable> typedInterface = refGuard;
        IRaiiGuard<IDisposable> covariantInterface = refGuard;
        await Assert.That(refGuard).IsTypeOf<RaiiGuard<SpyDisposable>>();
        await Assert.That(refGuard.Value).IsSameReferenceAs(resource);
        await Assert.That(typedInterface.Value).IsSameReferenceAs(resource);
        await Assert.That(covariantInterface.Value).IsSameReferenceAs(resource);
        await Assert.That(covariantInterface.IsDisposed).IsFalse();

        refGuard.Dispose();
        await Assert.That(covariantInterface.IsDisposed).IsTrue();
        await Assert.That(() => refGuard.Value).Throws<ObjectDisposedException>();
        await Assert.That(() => typedInterface.Value).Throws<ObjectDisposedException>();
        await Assert.That(() => covariantInterface.Value).Throws<ObjectDisposedException>();

        var count = 0;
        using var valueGuard = RaiiGuard.From(new ValueDisposable(42, () => Interlocked.Increment(ref count)));
        IRaiiGuard<ValueDisposable> valueInterface = valueGuard;
        await Assert.That(valueGuard).IsTypeOf<RaiiGuard<ValueDisposable>>();
        await Assert.That(valueGuard.Value.Id).IsEqualTo(42);
        await Assert.That(valueInterface.Value.Id).IsEqualTo(42);

        valueGuard.Dispose();
        await Assert.That(count).IsEqualTo(1);
        await Assert.That(valueInterface.IsDisposed).IsTrue();
        await Assert.That(() => valueGuard.Value).Throws<ObjectDisposedException>();
        await Assert.That(() => valueInterface.Value).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies that Value throws ObjectDisposedException while Dispose is in progress, both re-entrantly inside Dispose and from a concurrent observer.
    /// </summary>
    [Test]
    public async Task From_Value_Throws_While_Disposing()
    {
        var timeout = TimeSpan.FromSeconds(10);
        var exitStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseExit = new ManualResetEventSlim();
        var threwInsideDispose = false;
        RaiiGuard<SpyDisposable>? guard = null;
        guard = RaiiGuard.From(new SpyDisposable(() =>
        {
            threwInsideDispose = DidThrowObjectDisposed(() => _ = guard!.Value);
            exitStarted.SetResult();
            releaseExit.Wait();
        }));

        var disposeTask = Task.Run(guard.Dispose);
        bool threwOnObserver;
        try
        {
            await exitStarted.Task.WaitAsync(timeout);
            threwOnObserver = DidThrowObjectDisposed(() => _ = guard.Value);
        }
        finally
        {
            releaseExit.Set();
        }

        await disposeTask.WaitAsync(timeout);
        guard.Dispose();

        await Assert.That(threwInsideDispose).IsTrue();
        await Assert.That(threwOnObserver).IsTrue();
        await Assert.That(() => guard.Value).Throws<ObjectDisposedException>();
    }

    /// <summary>
    /// Verifies that From disposes a value-type disposable struct at most once.
    /// </summary>
    [Test]
    public async Task From_Value_Type_Disposes_Once()
    {
        var count = 0;
        using var guard = RaiiGuard.From(new ValueDisposable(1, () => Interlocked.Increment(ref count)));

        guard.Dispose();
        guard.Dispose();

        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(count).IsEqualTo(1);
    }

    /// <summary>
    /// Verifies that From preserves the wrapped disposable and Value on failure so a subsequent Dispose can retry.
    /// </summary>
    [Test]
    public async Task From_Failed_Dispose_Allows_Retry()
    {
        var shouldFail = true;
        var count = 0;
        var resource = new SpyDisposable(() =>
        {
            count++;
            if (!shouldFail)
            {
                return;
            }

            throw new InvalidOperationException("transient failure");
        });
        using var guard = RaiiGuard.From(resource);

        await Assert.That(guard.Dispose).Throws<InvalidOperationException>();
        await Assert.That(guard.IsDisposed).IsFalse();
        await Assert.That(guard.Value).IsSameReferenceAs(resource);

        shouldFail = false;
        guard.Dispose();

        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(count).IsEqualTo(2);
        await Assert.That(() => guard.Value).Throws<ObjectDisposedException>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool HasActiveValue(RaiiGuard<SpyDisposable> guard)
    {
        return guard.Value is not null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (RaiiGuard<SpyDisposable> Guard, WeakReference WeakTarget, Func<int> GetCount) CreateFromGuard()
    {
        var count = 0;
        var resource = new SpyDisposable(() => Interlocked.Increment(ref count));
        return (RaiiGuard.From(resource), new(resource), () => Volatile.Read(ref count));
    }

    private sealed class SpyDisposable(Action onDispose) : IDisposable
    {
        public void Dispose()
        {
            onDispose();
        }
    }

    private readonly struct ValueDisposable(int id, Action onDispose) : IDisposable
    {
        public int Id { get; } = id;

        public void Dispose()
        {
            onDispose();
        }
    }
}