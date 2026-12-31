// -----------------------------------------------------------------------
// <copyright file="DeferTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace TedToolkit.Raii.Tests;

/// <summary>
/// Tests for deferred synchronous and asynchronous callbacks.
/// </summary>
public sealed class DeferTests
{
    [Test]
    public async Task Null_Callbacks_Are_Rejected_At_Registration()
    {
        await Assert.That(() => RaiiGuard.Defer(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => RaiiGuard.Defer(42, null!)).Throws<ArgumentNullException>();
        await Assert.That(() => AsyncRaiiGuard.Defer(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => AsyncRaiiGuard.Defer(42, null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task Scope_Exit_Awaits_Callbacks_In_Reverse_Order_With_Registration_Time_State()
    {
        var log = new List<int>();
        var value = 1;
        {
            using var first = RaiiGuard.Defer((log, value), static state => state.log.Add(state.value));
            value = 2;
            await using var second = AsyncRaiiGuard.Defer((log, value), static async state =>
            {
                await Task.Yield();
                state.log.Add(state.value);
            });
            using var third = RaiiGuard.Defer(() => log.Add(value));
            value = 3;
            await Assert.That(log.Count).IsEqualTo(0);
        }

        await Assert.That(log.SequenceEqual([3, 2, 1,])).IsTrue();
    }

    [Test]
    public async Task Sync_Callback_Can_Retry_After_Failure_And_Stops_After_Success()
    {
        var calls = new StrongBox<int>();
        var guard = RaiiGuard.Defer(calls, static counter =>
        {
            if (++counter.Value != 1)
            {
                return;
            }

            throw new InvalidOperationException();
        });

        await Assert.That(guard.Dispose).Throws<InvalidOperationException>();
        await Assert.That(guard.IsDisposed).IsFalse();
        guard.Dispose();
        guard.Dispose();
        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(calls.Value).IsEqualTo(2);
    }

    [Test]
    public async Task Async_Callback_Shares_Attempt_And_Can_Retry_After_Failure()
    {
        var calls = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var guard = AsyncRaiiGuard.Defer(async () =>
        {
            if (++calls == 1)
            {
                await gate.Task;
                throw new InvalidOperationException();
            }
        });

        var first = guard.DisposeAsync().AsTask();
        var second = guard.DisposeAsync().AsTask();
        gate.SetResult();
        await Assert.That(async () => await first).Throws<InvalidOperationException>();
        await Assert.That(async () => await second).Throws<InvalidOperationException>();
        await Assert.That(guard.IsDisposed).IsFalse();
        await guard.DisposeAsync();
        await guard.DisposeAsync();
        await Assert.That(guard.IsDisposed).IsTrue();
        await Assert.That(calls).IsEqualTo(2);
    }

    [Test]
    public async Task Successful_Disposal_Releases_Callback_And_State()
    {
        var (sync, asyncGuard, references) = CreateGuards();
        sync.Dispose();
        await asyncGuard.DisposeAsync();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        await Assert.That(references.Any(static reference => reference.IsAlive)).IsFalse();
        GC.KeepAlive(sync);
        GC.KeepAlive(asyncGuard);
    }

    [Test]
    public async Task Only_Opted_In_Guards_Run_Abandoned_Callbacks()
    {
        var skipped = new StrongBox<int>();
        var enabled = new StrongBox<int>();
        var guards = AbandonGuards(skipped, enabled);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        await Assert.That(guards.Any(static guard => guard.IsAlive)).IsFalse();
        await Assert.That(skipped.Value).IsEqualTo(0);
        await Assert.That(enabled.Value).IsEqualTo(4);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (RaiiGuard Sync, AsyncRaiiGuard Async, WeakReference[] References) CreateGuards()
    {
        var syncState = new object();
        var asyncState = new object();
        var target = new StrongBox<int>();
        Action<object> sync = _ => target.Value++;
        Func<object, ValueTask> asyncCallback = _ => IncrementAsync(target);
        return (
            RaiiGuard.Defer(syncState, sync),
            AsyncRaiiGuard.Defer(asyncState, asyncCallback),
            [new(syncState), new(asyncState), new(sync), new(asyncCallback),]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] AbandonGuards(StrongBox<int> skipped, StrongBox<int> enabled)
    {
        return
        [
            new(RaiiGuard.Defer(() => skipped.Value++)),
            new(RaiiGuard.Defer(skipped, static counter => counter.Value++)),
            new(AsyncRaiiGuard.Defer(() => IncrementAsync(skipped))),
            new(AsyncRaiiGuard.Defer(skipped, IncrementAsync)),
            new(RaiiGuard.Defer(() => enabled.Value++, enableFinalizer: true)),
            new(RaiiGuard.Defer(enabled, static counter => counter.Value++, enableFinalizer: true)),
            new(AsyncRaiiGuard.Defer(() => IncrementAsync(enabled), enableFinalizer: true)),
            new(AsyncRaiiGuard.Defer(enabled, IncrementAsync, enableFinalizer: true)),
        ];
    }

    private static ValueTask IncrementAsync(StrongBox<int> counter)
    {
        counter.Value++;
        return ValueTask.CompletedTask;
    }
}