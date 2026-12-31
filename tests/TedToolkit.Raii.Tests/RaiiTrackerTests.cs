// -----------------------------------------------------------------------
// <copyright file="RaiiTrackerTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace TedToolkit.Raii.Tests;

/// <summary>
/// Tests for <see cref="RaiiTracker"/>.
/// </summary>
public sealed class RaiiTrackerTests
{
    /// <summary>
    /// Verifies that both Track overloads reject null arguments.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Track_Null_Throws_ArgumentNullException(bool enableFinalizer)
    {
        await using var tracker = new RaiiTracker(enableFinalizer);

        await Assert.That(() => tracker.Track((RaiiGuard)null!)).Throws<ArgumentNullException>();
        await Assert.That(() => tracker.Track((AsyncRaiiGuard)null!)).Throws<ArgumentNullException>();
    }

    /// <summary>
    /// Verifies that DisposeAsync disposes mixed synchronous and asynchronous guards in LIFO order.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task DisposeAsync_Disposes_Mixed_Guards_In_Lifo_Order(bool enableFinalizer)
    {
        var order = new List<string>();
        await using var tracker = new RaiiTracker(enableFinalizer);

        using var syncGuard = RecordingSyncGuard.Enter("sync-guard", order);
        await using var asyncGuard = RecordingAsyncGuard.Enter("async-guard", order);
        using var syncWrapped = RaiiGuard.From(new SpyDisposable(() => order.Add("sync-wrapped")));
        await using var asyncWrapped = AsyncRaiiGuard.From(new SpyAsyncDisposable(async () =>
        {
            await Task.Yield();
            order.Add("async-wrapped");
        }));

        tracker.Track(syncGuard);
        tracker.Track(asyncGuard);
        tracker.Track(syncWrapped);
        tracker.Track(asyncWrapped);
        await tracker.DisposeAsync();

        await Assert.That(order).IsEquivalentTo(["async-wrapped", "sync-wrapped", "async-guard", "sync-guard",]);
    }

    /// <summary>
    /// Verifies that a tracked guard disposed early is not disposed a second time by the tracker.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Early_Disposed_Guard_Is_Not_Disposed_Twice(bool enableFinalizer)
    {
        var disposeCount = 0;
        await using var tracker = new RaiiTracker(enableFinalizer);
        using var guard = RaiiGuard.From(new SpyDisposable(() => Interlocked.Increment(ref disposeCount)));

        tracker.Track(guard);
        guard.Dispose();
        await tracker.DisposeAsync();

        await Assert.That(disposeCount).IsEqualTo(1);
    }

    /// <summary>
    /// Verifies that registering the same guard with two trackers does not keep it alive.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Tracker_Holds_Weak_References_Only(bool enableFinalizer)
    {
        await using var tracker = new RaiiTracker(enableFinalizer);
        await using var other = new RaiiTracker();
        var weakRef = TrackTransientGuard(tracker, other);

        for (var i = 0; i < 10 && weakRef.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(weakRef.IsAlive).IsFalse();
    }

    /// <summary>
    /// Verifies that concurrent callers share one cleanup while a weak target dies during an async callback.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Concurrent_Disposal_Skips_Collected_Targets_After_Await(bool enableFinalizer)
    {
        await using var tracker = new RaiiTracker(enableFinalizer);
        await using var other = new RaiiTracker(enableFinalizer);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var survivor = RaiiGuard.Defer(() => Interlocked.Increment(ref calls));
        await using var blocker = AsyncRaiiGuard.Defer(async () => await resume.Task);
        tracker.Track(survivor);
        var transient = TrackTransientGuard(tracker, other);
        tracker.Track(blocker);

        var first = tracker.DisposeAsync().AsTask();
        var second = tracker.DisposeAsync().AsTask();
        try
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Assert.That(transient.IsAlive).IsFalse();
            await Assert.That(first.IsCompleted).IsFalse();
            await Assert.That(second.IsCompleted).IsFalse();
            await Assert.That(survivor.IsDisposed).IsFalse();
        }
        finally
        {
            resume.SetResult();
        }

        await Task.WhenAll(first, second);
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(tracker.IsDisposed).IsTrue();
    }

    /// <summary>
    /// Verifies that changing batch sizes and keeping two trackers active never mixes their registrations.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Consecutive_Batches_Keep_Overlapping_Trackers_Isolated(bool enableFinalizer)
    {
        var order = new List<int>();
        var expected = new List<int>();
        foreach (var size in new[] { 32, 1, 31, 32, 33, 36, 37, 64, 65, 128, 129, 2, 32, })
        {
            await using var tracker = new RaiiTracker(enableFinalizer);
            var guards = new RaiiGuard[size];
            for (var i = 0; i < size; i++)
            {
                guards[i] = RaiiGuard.Defer(i, id => order.Add(id));
                tracker.Track(guards[i]);
            }

            await using var other = new RaiiTracker(!enableFinalizer);
            using var marker = RaiiGuard.Defer(() => order.Add(-1));
            other.Track(marker);
            await tracker.DisposeAsync();
            await other.DisposeAsync();
            await tracker.DisposeAsync();
            GC.KeepAlive(guards);
            expected.AddRange(Enumerable.Range(0, size).Reverse());
            expected.Add(-1);
        }

        await Assert.That(order.SequenceEqual(expected)).IsTrue();
    }

    /// <summary>
    /// Exercises cached slots, fresh slots and the overflow boundary using both registration APIs.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Reused_Primary_Slots_Keep_Mixed_Registrations_In_Order(bool enableFinalizer)
    {
        foreach (var size in new[] { 1, 4, 5, 8, 9, 16, 17, 31, 32, 2, 33, 32, })
        {
            var order = new List<int>();
            var roots = new IRaiiGuard[size];
            await using var tracker = new RaiiTracker(enableFinalizer);
            for (var index = 0; index < size; index++)
            {
                if (index % 2 == 0)
                {
                    var sync = RaiiGuard.Defer(index, value => order.Add(value));
                    roots[index] = sync;
                    tracker.Track(sync);
                }
                else
                {
                    var asyncGuard = AsyncRaiiGuard.Defer(index, value =>
                    {
                        order.Add(value);
                        return default;
                    });
                    roots[index] = asyncGuard;
                    if (!tracker.TryTrack(asyncGuard))
                    {
                        throw new InvalidOperationException();
                    }
                }
            }

            await tracker.DisposeAsync();
            GC.KeepAlive(roots);
            await Assert.That(order.SequenceEqual(Enumerable.Range(0, size).Reverse())).IsTrue();
        }
    }

    /// <summary>
    /// Verifies that moving live overflow entries back to the first array preserves their order.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Compaction_Moves_Overflow_Survivors_Before_Growing_Again(bool enableFinalizer)
    {
        await using var tracker = new RaiiTracker(enableFinalizer);
        var order = new List<int>();
        var guards = new RaiiGuard[100];
        for (var i = 0; i < guards.Length; i++)
        {
            if (i == 64)
            {
                for (var j = 0; j < 40; j++)
                {
                    guards[j].Dispose();
                }

                order.Clear();
            }

            guards[i] = RaiiGuard.Defer(i, id => order.Add(id));
            tracker.Track(guards[i]);
        }

        await tracker.DisposeAsync();
        await Assert.That(order.SequenceEqual(Enumerable.Range(40, 60).Reverse())).IsTrue();
        GC.KeepAlive(guards);
    }

    /// <summary>
    /// Verifies that an exception during compaction preserves both moved entries and the unread suffix.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Interrupted_Compaction_Preserves_Live_Guards_Across_Both_Arrays(bool enableFinalizer)
    {
        await using var tracker = new RaiiTracker(enableFinalizer);
        var order = new List<int>();
        using var probe = new ThrowingStateGuard(order);
        var guards = new RaiiGuard[64];
        for (var i = 0; i < guards.Length; i++)
        {
            guards[i] = i == 49 ? probe : RaiiGuard.Defer(i, id => order.Add(id));
            tracker.Track(guards[i]);
        }

        for (var i = 0; i < guards.Length; i += 2)
        {
            guards[i].Dispose();
        }

        order.Clear();
        using var added = RaiiGuard.Defer(() => order.Add(64));
        probe.ThrowOnRead = true;
        await Assert.That(() => tracker.Track(added)).Throws<InvalidOperationException>();
        probe.ThrowOnRead = false;
        tracker.Track(added);
        await tracker.DisposeAsync();
        var expected = Enumerable.Range(0, 32).Select(static i => (2 * i) + 1).Append(64).Reverse();
        await Assert.That(order.SequenceEqual(expected)).IsTrue();
        GC.KeepAlive(guards);
    }

    /// <summary>
    /// Verifies that duplicate failures spanning both arrays retain their last registration for retry.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Retry_Preserves_More_Than_One_Array_Of_Failed_Guards(bool enableFinalizer)
    {
        await using var tracker = new RaiiTracker(enableFinalizer);
        var order = new List<int>();
        var fail = true;
        var guards = new RaiiGuard[70];
        for (var i = 0; i < guards.Length; i++)
        {
            guards[i] = RaiiGuard.Defer(i, Record);
            tracker.Track(guards[i]);
        }

        tracker.Track(guards[0]);
        var error = await Assert.That(async () => await tracker.DisposeAsync()).Throws<AggregateException>();
        await Assert.That(error!.InnerExceptions.Count).IsEqualTo(35);
        order.Clear();
        fail = false;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var added = RaiiGuard.Defer(() => order.Add(70));
        tracker.Track(added);
        await tracker.DisposeAsync();
        var expected = Enumerable.Range(1, 34).Select(static i => 2 * i).Append(0).Append(70).Reverse();
        await Assert.That(order.SequenceEqual(expected)).IsTrue();
        GC.KeepAlive(guards);

        void Record(int id)
        {
            order.Add(id);
            if (!fail || id % 2 != 0)
            {
                return;
            }

            throw new InvalidOperationException();
        }
    }

    /// <summary>
    /// Verifies that a failed registration stays with its tracker while another batch finishes.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Retry_Keeps_Its_Own_Handles_Across_Intervening_Batches(bool enableFinalizer)
    {
        await using var tracker = new RaiiTracker(enableFinalizer);
        var attempts = 0;
        using var retry = RaiiGuard.Defer(() =>
        {
            if (++attempts != 1)
            {
                return;
            }

            throw new InvalidOperationException();
        });

        tracker.Track(retry);
        tracker.Track(retry);
        await Assert.That(async () => await tracker.DisposeAsync()).Throws<InvalidOperationException>();

        var completed = 0;
        for (var i = 0; i < 4; i++)
        {
            await using var other = new RaiiTracker(enableFinalizer);
            using var guard = RaiiGuard.Defer(() => completed++);
            other.Track(guard);
            await other.DisposeAsync();
            await Assert.That(guard.IsDisposed).IsTrue();
        }

        await Assert.That(attempts).IsEqualTo(1);
        await tracker.DisposeAsync();
        await Assert.That(attempts).IsEqualTo(2);
        await Assert.That(completed).IsEqualTo(4);
    }

    /// <summary>
    /// Verifies that dead-entry compaction across many short-lived guards preserves LIFO order of surviving guards.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task High_Churn_Compaction_Preserves_Surviving_Guards_In_Lifo_Order(bool enableFinalizer)
    {
        var order = new List<string>();
        await using var tracker = new RaiiTracker(enableFinalizer);

        using var survivor1 = RecordingSyncGuard.Enter("s1", order);
        tracker.Track(survivor1);

        using var middle = RecordingSyncGuard.Enter("middle", order);
        for (var i = 0; i < 80; i++)
        {
            using var transient = RaiiGuard.From(new SpyDisposable(() => { }));
            tracker.Track(transient);
            transient.Dispose();
            if (i == 15)
            {
                tracker.Track(middle);
            }
        }

        using var survivor2 = RecordingSyncGuard.Enter("s2", order);
        tracker.Track(survivor2);

        await tracker.DisposeAsync();

        await Assert.That(order.SequenceEqual(["s2", "middle", "s1",])).IsTrue();
    }

    /// <summary>
    /// Verifies that DisposeAsync rethrows a single exception directly while disposing remaining guards.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Single_Exception_Rethrows_Directly_And_Disposes_Remaining_Guards(bool enableFinalizer)
    {
        var order = new List<string>();
        var shouldFail = true;
        await using var tracker = new RaiiTracker(enableFinalizer);
        using var first = RecordingSyncGuard.Enter("first", order);
        await using var failing = RecordingAsyncGuard.Enter("failing", order, async () =>
        {
            await Task.Yield();
            if (!shouldFail)
            {
                return;
            }

            throw new InvalidOperationException("async boom");
        });
        await using var third = RecordingAsyncGuard.Enter("third", order);

        tracker.Track(first);
        tracker.Track(failing);
        tracker.Track(third);

        await Assert.That(async () => await tracker.DisposeAsync()).Throws<InvalidOperationException>();
        await Assert.That(order).IsEquivalentTo(["third", "failing", "first",]);
        await Assert.That(first.IsDisposed).IsTrue();
        await Assert.That(failing.IsDisposed).IsFalse();
        await Assert.That(third.IsDisposed).IsTrue();

        shouldFail = false;
    }

    /// <summary>
    /// Verifies that multiple exceptions throw AggregateException and retrying disposes only the failed guards.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Multiple_Exceptions_Throw_AggregateException_And_Retry_Only_Failed_Guards(bool enableFinalizer)
    {
        var shouldFail = true;
        var syncCount = 0;
        var asyncCount = 0;
        var okCount = 0;

        await using var tracker = new RaiiTracker(enableFinalizer);
        using var g1 = RecordingSyncGuard.Enter("g1", [], () =>
        {
            syncCount++;
            if (!shouldFail)
            {
                return;
            }

            throw new InvalidOperationException("sync fail");
        });
        await using var g2 = RecordingAsyncGuard.Enter("g2", [], () =>
        {
            okCount++;
            return ValueTask.CompletedTask;
        });
        await using var g3 = RecordingAsyncGuard.Enter("g3", [], async () =>
        {
            asyncCount++;
            await Task.Yield();
            if (!shouldFail)
            {
                return;
            }

            throw new ArgumentException("async fail");
        });

        tracker.Track(g1);
        tracker.Track(g1);
        tracker.Track(g2);
        tracker.Track(g3);

        var aggregate = await Assert.That(async () => await tracker.DisposeAsync()).Throws<AggregateException>();
        await Assert.That(aggregate!.InnerExceptions.Count).IsEqualTo(2);
        await Assert.That(tracker.IsDisposed).IsFalse();

        shouldFail = false;
        await tracker.DisposeAsync();

        await Assert.That(tracker.IsDisposed).IsTrue();
        await Assert.That(syncCount).IsEqualTo(2);
        await Assert.That(okCount).IsEqualTo(1);
        await Assert.That(asyncCount).IsEqualTo(2);
    }

    /// <summary>
    /// Verifies that a retry keeps the last registration of each failed guard and accepts new guards.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Retry_Preserves_Lifo_After_GC_And_Duplicate_Failures(bool enableFinalizer)
    {
        var order = new List<int>();
        var fail = true;
        await using var tracker = new RaiiTracker(enableFinalizer);
        using var first = RaiiGuard.Defer(() => Record(1));
        using var second = RaiiGuard.Defer(() => Record(2));
        using var completed = RaiiGuard.Defer(() => order.Add(3));
        using var added = RaiiGuard.Defer(() => order.Add(4));

        tracker.Track(first);
        tracker.Track(second);
        tracker.Track(completed);
        tracker.Track(first);
        await Assert.That(async () => await tracker.DisposeAsync()).Throws<AggregateException>();
        await Assert.That(order.SequenceEqual([1, 3, 2,])).IsTrue();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        fail = false;
        await Assert.That(tracker.TryTrack(added)).IsTrue();
        await tracker.DisposeAsync();
        await Assert.That(order.SequenceEqual([1, 3, 2, 4, 1, 2,])).IsTrue();

        void Record(int id)
        {
            order.Add(id);
            if (!fail)
            {
                return;
            }

            throw new InvalidOperationException();
        }
    }

    /// <summary>
    /// Verifies that Track throws ObjectDisposedException while disposing or after disposed without disposing rejected guards.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Track_After_Disposing_Or_Disposed_Throws_ObjectDisposedException(bool enableFinalizer)
    {
        await using var tracker = new RaiiTracker(enableFinalizer);
        using var rejectedSync = RecordingSyncGuard.Enter("rejected-sync", []);
        await using var rejectedAsync = RecordingAsyncGuard.Enter("rejected-async", []);
        var threwDuringDispose = false;

        await using var activeGuard = RecordingAsyncGuard.Enter("active", [], async () =>
        {
            await Task.Yield();
            try
            {
                tracker.Track(rejectedAsync);
            }
            catch (ObjectDisposedException)
            {
                threwDuringDispose = true;
            }
        });

        tracker.Track(activeGuard);
        await tracker.DisposeAsync();

        await Assert.That(threwDuringDispose).IsTrue();
        await Assert.That(rejectedAsync.IsDisposed).IsFalse();

        await Assert.That(() => tracker.Track(rejectedSync)).Throws<ObjectDisposedException>();
        await Assert.That(() => tracker.Track(rejectedAsync)).Throws<ObjectDisposedException>();
        await Assert.That(rejectedSync.IsDisposed).IsFalse();
        await Assert.That(rejectedAsync.IsDisposed).IsFalse();
    }

    /// <summary>
    /// Verifies that self-tracking and nested trackers do not deadlock.
    /// </summary>
    [Test]
    public async Task Self_Tracking_And_Nested_Trackers_Do_Not_Deadlock()
    {
        var order = new List<string>();
        await using var outer = new RaiiTracker();
        await using var inner = new RaiiTracker();
        using var innerGuard = RecordingSyncGuard.Enter("inner", order);

        outer.Track(outer);
        inner.Track(innerGuard);
        outer.Track(inner);

        await outer.DisposeAsync();

        await Assert.That(outer.IsDisposed).IsTrue();
        await Assert.That(inner.IsDisposed).IsTrue();
        await Assert.That(order).IsEquivalentTo(["inner",]);
    }

    /// <summary>
    /// Verifies that re-entrant DisposeAsync from a tracked guard completes safely without deadlocking.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Reentrant_DisposeAsync_From_Tracked_Guard_Does_Not_Deadlock(bool enableFinalizer)
    {
        await using var tracker = new RaiiTracker(enableFinalizer);
        await using var child = RecordingAsyncGuard.Enter("child", [], async () => await tracker.DisposeAsync());
        tracker.Track(child);

        await tracker.DisposeAsync();

        await Assert.That(tracker.IsDisposed).IsTrue();
        await Assert.That(child.IsDisposed).IsTrue();
    }

    /// <summary>
    /// Verifies that concurrent Track and DisposeAsync calls never leave an accepted live guard undisposed.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Concurrent_Track_And_DisposeAsync_Never_Leaves_Accepted_Guard_Undisposed(bool enableFinalizer)
    {
        for (var iteration = 0; iteration < 25; iteration++)
        {
            await using var tracker = new RaiiTracker(enableFinalizer);
            using var gate = new ManualResetEventSlim(false);
            var accepted = new ConcurrentBag<AsyncRaiiGuard>();

            var producers = Enumerable.Range(0, 4)
                .Select(_ => Task.Run(async () =>
                {
                    gate.Wait();
                    for (var i = 0; i < 20; i++)
                    {
                        var guard = AsyncRaiiGuard.From(new SpyAsyncDisposable());
                        try
                        {
                            tracker.Track(guard);
                            accepted.Add(guard);
                        }
                        catch (ObjectDisposedException)
                        {
                            await guard.DisposeAsync();
                        }
                    }
                }))
                .ToArray();

            var disposer = Task.Run(async () =>
            {
                gate.Wait();
                Thread.SpinWait(50);
                await tracker.DisposeAsync();
            });

            gate.Set();
            await Task.WhenAll([.. producers, disposer,]);

            foreach (var guard in accepted)
            {
                await Assert.That(guard.IsDisposed).IsTrue();
            }
        }
    }

    /// <summary>
    /// Verifies that composing a RaiiTracker inside a custom AsyncRaiiGuard disposes tracked children before own cleanup.
    /// </summary>
    [Test]
    public async Task Composition_Inside_AsyncRaiiGuard_Disposes_Tracked_Children_Before_Own_Cleanup()
    {
        var log = new List<string>();
        await using var session = ComposedSessionGuard.Enter(log);
        using var child1 = session.OpenSyncChild("child1");
        await using var child2 = session.OpenAsyncChild("child2");

        await session.DisposeAsync();

        await Assert.That(log).IsEquivalentTo(["child2", "child1", "session-exit",]);
        await Assert.That(session.IsDisposed).IsTrue();
    }

    /// <summary>
    /// Verifies that both TryTrack overloads reject null arguments.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task TryTrack_Null_Throws_ArgumentNullException(bool enableFinalizer)
    {
        await using var tracker = new RaiiTracker(enableFinalizer);

        await Assert.That(() => tracker.TryTrack((RaiiGuard)null!)).Throws<ArgumentNullException>();
        await Assert.That(() => tracker.TryTrack((AsyncRaiiGuard)null!)).Throws<ArgumentNullException>();
    }

    /// <summary>
    /// Verifies that TryTrack returns true while active and after failed rollback, and false when disposing or disposed.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task TryTrack_Returns_True_When_Active_And_After_Failed_Rollback_And_False_When_Disposing_Or_Disposed(bool enableFinalizer)
    {
        var shouldFail = true;
        var triedDuringDispose = true;
        var order = new List<string>();
        await using var tracker = new RaiiTracker(enableFinalizer);
        using var syncGuard = RecordingSyncGuard.Enter("sync", order);
        using var afterFailureGuard = RecordingSyncGuard.Enter("after-failure", order);
        using var alreadyDisposed = RecordingSyncGuard.Enter("disposed", []);
        alreadyDisposed.Dispose();

        await Assert.That(tracker.TryTrack(syncGuard)).IsTrue();
        await Assert.That(tracker.TryTrack(alreadyDisposed)).IsTrue();
        await Assert.That(tracker.TryTrack(tracker)).IsTrue();

        await using var failing = RecordingAsyncGuard.Enter("failing", order, async () =>
        {
            await Task.Yield();
            triedDuringDispose = tracker.TryTrack(syncGuard);
            if (!shouldFail)
            {
                return;
            }

            throw new InvalidOperationException("boom");
        });
        await Assert.That(tracker.TryTrack(failing)).IsTrue();

        await Assert.That(async () => await tracker.DisposeAsync()).Throws<InvalidOperationException>();
        await Assert.That(triedDuringDispose).IsFalse();
        await Assert.That(tracker.IsDisposed).IsFalse();
        await Assert.That(tracker.TryTrack(afterFailureGuard)).IsTrue();

        shouldFail = false;
        await tracker.DisposeAsync();

        await Assert.That(tracker.IsDisposed).IsTrue();
        await Assert.That(order).IsEquivalentTo(["failing", "sync", "after-failure", "failing",]);
        await Assert.That(tracker.TryTrack(syncGuard)).IsFalse();
        await Assert.That(tracker.TryTrack(failing)).IsFalse();
    }

    /// <summary>
    /// Verifies that concurrent TryTrack and DisposeAsync calls never leave an accepted live guard undisposed.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Concurrent_TryTrack_And_DisposeAsync_Never_Leaves_Accepted_Guard_Undisposed(bool enableFinalizer)
    {
        for (var iteration = 0; iteration < 25; iteration++)
        {
            await using var tracker = new RaiiTracker(enableFinalizer);
            using var gate = new ManualResetEventSlim(false);
            var accepted = new ConcurrentBag<AsyncRaiiGuard>();

            var producers = Enumerable.Range(0, 4)
                .Select(_ => Task.Run(async () =>
                {
                    gate.Wait();
                    for (var i = 0; i < 20; i++)
                    {
                        var guard = AsyncRaiiGuard.From(new SpyAsyncDisposable());
                        if (tracker.TryTrack(guard))
                        {
                            accepted.Add(guard);
                        }
                        else
                        {
                            await guard.DisposeAsync();
                        }
                    }
                }))
                .ToArray();

            var disposer = Task.Run(async () =>
            {
                gate.Wait();
                Thread.SpinWait(50);
                await tracker.DisposeAsync();
            });

            gate.Set();
            await Task.WhenAll([.. producers, disposer,]);

            foreach (var guard in accepted)
            {
                await Assert.That(guard.IsDisposed).IsTrue();
            }
        }
    }

    /// <summary>
    /// Verifies that dual-tracker consumers holding only generic guards can access Value while active and allow GC of inner resources once the provider tracker disposes.
    /// </summary>
    [Test]
    public async Task Dual_Trackers_With_Generic_Guards_Sever_Inner_References_Upon_Provider_Disposal()
    {
        await using var providerTracker = new RaiiTracker();
        await using var consumerTracker = new RaiiTracker();
        var (syncGuard, asyncGuard, syncTargetRef, asyncTargetRef) = CreateDualTrackedGuards(providerTracker, consumerTracker);

        await Assert.That(HasActiveValue(syncGuard)).IsTrue();
        await Assert.That(HasActiveValue(asyncGuard)).IsTrue();

        await providerTracker.DisposeAsync();

        await Assert.That(syncGuard.IsDisposed).IsTrue();
        await Assert.That(asyncGuard.IsDisposed).IsTrue();
        await Assert.That(() => syncGuard.Value).Throws<ObjectDisposedException>();
        await Assert.That(() => asyncGuard.Value).Throws<ObjectDisposedException>();

        for (var i = 0; i < 10 && (syncTargetRef.IsAlive || asyncTargetRef.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(syncTargetRef.IsAlive).IsFalse();
        await Assert.That(asyncTargetRef.IsAlive).IsFalse();
        GC.KeepAlive(syncGuard);
        GC.KeepAlive(asyncGuard);
    }

    /// <summary>
    /// Verifies that abandoning a RaiiTracker after a failed DisposeAsync does not re-run cleanup or crash on GC finalization.
    /// </summary>
    [Test]
    public async Task Failed_DisposeAsync_Followed_By_GC_Does_Not_Rerun_Or_Crash()
    {
        var childExitCount = 0;
        var (trackerRef, childRef, threw) = await InvokeAndAbandonFailingTrackerAsync(() => Interlocked.Increment(ref childExitCount));
        await Task.Yield();

        for (var i = 0; i < 10 && (trackerRef.IsAlive || childRef.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(threw).IsTrue();
        await Assert.That(trackerRef.IsAlive).IsFalse();
        await Assert.That(childRef.IsAlive).IsFalse();
        await Assert.That(Volatile.Read(ref childExitCount)).IsEqualTo(1);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(WeakReference TrackerRef, WeakReference ChildRef, bool Threw)> InvokeAndAbandonFailingTrackerAsync(
        Action onChildExit)
    {
        var tracker = new RaiiTracker();
        var child = RecordingAsyncGuard.Enter("failing-child", [], async () =>
        {
            await Task.Yield();
            onChildExit();
            throw new InvalidOperationException("tracker child exit failure");
        });
        tracker.Track(child);

        var threw = false;
        try
        {
            await tracker.DisposeAsync();
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }

        return (new(tracker), new(child), threw);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool HasActiveValue(RaiiGuard<SpyDisposable> guard)
    {
        return guard.Value is not null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool HasActiveValue(AsyncRaiiGuard<SpyAsyncDisposable> guard)
    {
        return guard.Value is not null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (
        RaiiGuard<SpyDisposable> SyncGuard,
        AsyncRaiiGuard<SpyAsyncDisposable> AsyncGuard,
        WeakReference SyncTargetRef,
        WeakReference AsyncTargetRef) CreateDualTrackedGuards(
        RaiiTracker providerTracker,
        RaiiTracker consumerTracker)
    {
        var syncResource = new SpyDisposable(() => { });
        var asyncResource = new SpyAsyncDisposable();
        var syncGuard = RaiiGuard.From(syncResource);
        var asyncGuard = AsyncRaiiGuard.From(asyncResource);

        providerTracker.Track(syncGuard);
        providerTracker.Track(asyncGuard);
        consumerTracker.Track(syncGuard);
        consumerTracker.Track(asyncGuard);

        return (syncGuard, asyncGuard, new(syncResource), new(asyncResource));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference TrackTransientGuard(RaiiTracker tracker, RaiiTracker other)
    {
        var guard = RecordingSyncGuard.Enter("transient", []);
        tracker.Track(guard);
        other.Track(guard);
        return new(guard);
    }

    private sealed class ThrowingStateGuard(List<int> order) : RaiiGuard, IRaiiGuard
    {
        public bool ThrowOnRead { get; set; }

        bool IRaiiGuard.IsDisposed
        {
            get
            {
                return ThrowOnRead ? throw new InvalidOperationException() : IsDisposed;
            }
        }

        protected override void Exit()
        {
            order.Add(49);
        }
    }

    private sealed class SpyDisposable(Action onDispose) : IDisposable
    {
        public void Dispose()
        {
            onDispose();
        }
    }

    private sealed class SpyAsyncDisposable(Func<ValueTask>? onDisposeAsync = null) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            return onDisposeAsync is null ? ValueTask.CompletedTask : onDisposeAsync();
        }
    }

    private sealed class RecordingSyncGuard(string name, List<string> log, Action? onExit) : RaiiGuard
    {
        public static RecordingSyncGuard Enter(string name, List<string> log, Action? onExit = null)
        {
            return new(name, log, onExit);
        }

        protected override void Exit()
        {
            log.Add(name);
            onExit?.Invoke();
        }
    }

    private sealed class RecordingAsyncGuard(string name, List<string> log, Func<ValueTask>? onExit) : AsyncRaiiGuard
    {
        public static RecordingAsyncGuard Enter(string name, List<string> log, Func<ValueTask>? onExit = null)
        {
            return new(name, log, onExit);
        }

        protected override ValueTask ExitAsync()
        {
            log.Add(name);
            return onExit is null ? ValueTask.CompletedTask : onExit();
        }
    }

    private sealed class ComposedSessionGuard : AsyncRaiiGuard
    {
        private readonly List<string> _log;

        private readonly RaiiTracker _tracker = new();

        private ComposedSessionGuard(List<string> log)
        {
            _log = log;
        }

        public static ComposedSessionGuard Enter(List<string> log)
        {
            return new(log);
        }

        public RaiiGuard<SpyDisposable> OpenSyncChild(string name)
        {
            var guard = RaiiGuard.From(new SpyDisposable(() => _log.Add(name)));
            _tracker.Track(guard);
            return guard;
        }

        public AsyncRaiiGuard<SpyAsyncDisposable> OpenAsyncChild(string name)
        {
            var guard = AsyncRaiiGuard.From(new SpyAsyncDisposable(() =>
            {
                _log.Add(name);
                return ValueTask.CompletedTask;
            }));
            _tracker.Track(guard);
            return guard;
        }

        protected override async ValueTask ExitAsync()
        {
            await _tracker.DisposeAsync().ConfigureAwait(false);
            _log.Add("session-exit");
        }
    }
}