// -----------------------------------------------------------------------
// <copyright file="FinalizerOptionTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace TedToolkit.Raii.Tests;

/// <summary>
/// Verifies per-instance finalizer settings independently of explicit disposal.
/// </summary>
public sealed class FinalizerOptionTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Custom_Guards_And_Wrappers_Honor_Finalizer_Option(bool enableFinalizer)
    {
        var custom = new Counter();
        var wrapped = new Counter();
        var defaults = new Counter();
        var guards = AbandonGuards(custom, wrapped, defaults, enableFinalizer);

        CollectGuards();

        await Assert.That(guards.Any(static guard => guard.IsAlive)).IsFalse();
        var expected = enableFinalizer ? 1 : 0;
        await Assert.That(custom.SyncCount).IsEqualTo(expected);
        await Assert.That(custom.AsyncCount).IsEqualTo(expected);
        await Assert.That(wrapped.SyncCount).IsEqualTo(expected);
        await Assert.That(wrapped.AsyncCount).IsEqualTo(expected);
        await Assert.That(defaults.SyncCount).IsEqualTo(1);
        await Assert.That(defaults.AsyncCount).IsEqualTo(1);
    }

    [Test]
    [Arguments(null)]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Tracker_Finalizer_Disposes_Surviving_Guards_In_Lifo_Order_Only_When_Enabled(bool? enableFinalizer)
    {
        var order = new List<int>();
        using var first = RaiiGuard.Defer(() => order.Add(1));
        await using var second = AsyncRaiiGuard.Defer(async () =>
        {
            await Task.Yield();
            order.Add(2);
        });
        var tracker = AbandonTracker(first, second, enableFinalizer);

        CollectGuards();

        await Assert.That(tracker.IsAlive).IsFalse();
        await Assert.That(first.IsDisposed).IsEqualTo(enableFinalizer ?? true);
        await Assert.That(second.IsDisposed).IsEqualTo(enableFinalizer ?? true);
        int[] expected = enableFinalizer is false ? [] : [2, 1,];
        await Assert.That(order.SequenceEqual(expected)).IsTrue();
    }

    [Test]
    public async Task Finalizing_Owner_Can_Dispose_Tracker_With_Fallback_Disabled()
    {
        var calls = 0;
        using var child = RaiiGuard.Defer(() => calls++);
        var owner = AbandonOwner(child);

        CollectGuards();

        await Assert.That(owner.IsAlive).IsFalse();
        await Assert.That(child.IsDisposed).IsTrue();
        await Assert.That(calls).IsEqualTo(1);
    }

    [Test]
    public async Task Disabled_Fallback_Preserves_Explicit_Tracker_Disposal()
    {
        var tracker = new RaiiTracker(enableFinalizer: false);
        var custom = new Counter();
        var wrapped = new Counter();
        using var syncGuard = new SyncGuard(custom, enableFinalizer: false);
        await using var asyncGuard = new AsyncGuard(custom, enableFinalizer: false);
        using var syncWrapper = RaiiGuard.From(new Resource(wrapped), enableFinalizer: false);
        await using var asyncWrapper = AsyncRaiiGuard.From(new Resource(wrapped), enableFinalizer: false);
        tracker.Track(syncGuard);
        tracker.Track(asyncGuard);
        tracker.Track(syncWrapper);
        tracker.Track(asyncWrapper);

        await tracker.DisposeAsync();
        await tracker.DisposeAsync();

        await Assert.That(custom.SyncCount).IsEqualTo(1);
        await Assert.That(custom.AsyncCount).IsEqualTo(1);
        await Assert.That(wrapped.SyncCount).IsEqualTo(1);
        await Assert.That(wrapped.AsyncCount).IsEqualTo(1);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] AbandonGuards(Counter custom, Counter wrapped, Counter defaults, bool enableFinalizer)
    {
        return
        [
            new(new SyncGuard(custom, enableFinalizer)),
            new(new AsyncGuard(custom, enableFinalizer)),
            new(RaiiGuard.From(new Resource(wrapped), enableFinalizer)),
            new(AsyncRaiiGuard.From(new Resource(wrapped), enableFinalizer)),
            new(RaiiGuard.From(new Resource(defaults))),
            new(AsyncRaiiGuard.From(new Resource(defaults))),
        ];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AbandonOwner(RaiiGuard child)
    {
        var tracker = new RaiiTracker(enableFinalizer: false);
        tracker.Track(child);
        var owner = AsyncRaiiGuard.Defer(tracker, static value => value.DisposeAsync(), enableFinalizer: true);
        return new(owner);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AbandonTracker(RaiiGuard first, AsyncRaiiGuard second, bool? enableFinalizer)
    {
        var tracker = enableFinalizer.HasValue ? new RaiiTracker(enableFinalizer.Value) : new RaiiTracker();
        tracker.Track(first);
        tracker.Track(second);
        return new(tracker);
    }

    private static void CollectGuards()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private sealed class SyncGuard(Counter counter, bool enableFinalizer) : RaiiGuard(enableFinalizer)
    {
        protected override void Exit()
        {
            counter.SyncCount++;
        }
    }

    private sealed class AsyncGuard(Counter counter, bool enableFinalizer) : AsyncRaiiGuard(enableFinalizer)
    {
        protected override ValueTask ExitAsync()
        {
            counter.AsyncCount++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Counter
    {
        public int SyncCount { get; set; }

        public int AsyncCount { get; set; }
    }

    private sealed class Resource(Counter counter) : IDisposable, IAsyncDisposable
    {
        public void Dispose()
        {
            counter.SyncCount++;
        }

        public ValueTask DisposeAsync()
        {
            counter.AsyncCount++;
            return ValueTask.CompletedTask;
        }
    }
}