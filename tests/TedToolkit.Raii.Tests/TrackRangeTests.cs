// -----------------------------------------------------------------------
// <copyright file="TrackRangeTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace TedToolkit.Raii.Tests;

public sealed class TrackRangeTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Mixed_Range_Preserves_Lifo_And_Ignores_Self_And_Disposed(bool finalizer)
    {
        var order = new List<int>();
        await using var tracker = new RaiiTracker(finalizer);
        using var first = RaiiGuard.Defer(() => order.Add(1));
        await using var second = AsyncRaiiGuard.Defer(async () =>
        {
            await Task.Yield();
            order.Add(2);
        });
        using var last = RaiiGuard.Defer(() => order.Add(3));
        using var skipped = RaiiGuard.Defer(static () => { });
        skipped.Dispose();
        tracker.Track(first);
        tracker.TrackRange(tracker, skipped, second);
        var success = tracker.TryTrackRange([skipped, tracker, last,], out var count);
        await Assert.That(success).IsTrue();
        await Assert.That(count).IsEqualTo(3);
        await tracker.DisposeAsync();
        await Assert.That(order.SequenceEqual([3, 2, 1,])).IsTrue();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Invalid_Element_Leaves_Only_The_Accepted_Prefix(bool finalizer)
    {
        await using var tracker = new RaiiTracker(finalizer);
        using var a = RaiiGuard.Defer(static () => { });
        using var b = RaiiGuard.Defer(static () => { });
        using var c = RaiiGuard.Defer(static () => { });
        await Assert.That(() => tracker.TrackRange(a, null!, c)).Throws<ArgumentNullException>();
        await Assert.That(() => tracker.TryTrackRange([b, new Unsupported(), c,], out _)).Throws<ArgumentException>();
        await tracker.DisposeAsync();
        await Assert.That(a.IsDisposed && b.IsDisposed && !c.IsDisposed).IsTrue();
        await Assert.That(() => tracker.TrackRange(c)).Throws<ObjectDisposedException>();
        await Assert.That(tracker.TryTrackRange([c,], out var rejected)).IsFalse();
        await Assert.That(rejected).IsEqualTo(0);
        tracker.TrackRange();
        await Assert.That(tracker.TryTrackRange([], out var empty)).IsTrue();
        await Assert.That(empty).IsEqualTo(0);
    }

    [Test]
    [Arguments(31)]
    [Arguments(32)]
    [Arguments(33)]
    [Arguments(129)]
    [Arguments(4096)]
    public async Task Slices_And_Overflow_Preserve_Exact_Order(int size)
    {
        var order = new List<int>();
        await using var tracker = new RaiiTracker();
        var guards = Enumerable.Range(0, size + 2).Select(i => RaiiGuard.Defer(i, order.Add)).ToArray();
        try
        {
            ReadOnlySpan<IRaiiGuard> input = guards;
            var ok = tracker.TryTrackRange(input.Slice(1, size), out var count);
            await Assert.That(ok).IsTrue();
            await Assert.That(count).IsEqualTo(size);
            await tracker.DisposeAsync();
            await Assert.That(order.SequenceEqual(Enumerable.Range(1, size).Reverse())).IsTrue();
            await Assert.That(guards[0].IsDisposed || guards[^1].IsDisposed).IsFalse();
        }
        finally
        {
            foreach (var guard in guards)
            {
                guard.Dispose();
            }
        }
    }

    [Test]
    public async Task Failed_Duplicate_Can_Be_Retried_With_New_Range()
    {
        await using var tracker = new RaiiTracker();
        var attempts = 0;
        using var fail = RaiiGuard.Defer(() =>
        {
            if (++attempts != 1)
            {
                return;
            }

            throw new InvalidOperationException();
        });
        using var later = RaiiGuard.Defer(static () => { });
        tracker.TrackRange(fail, fail);
        await Assert.That(async () => await tracker.DisposeAsync()).Throws<InvalidOperationException>();
        await Assert.That(attempts).IsEqualTo(1);
        await Assert.That(tracker.TryTrackRange([later,], out _)).IsTrue();
        await tracker.DisposeAsync();
        await Assert.That(later.IsDisposed).IsTrue();
        await Assert.That(attempts).IsEqualTo(2);
    }

    [Test]
    [Arguments(0)]
    [Arguments(28)]
    [Arguments(29)]
    [Arguments(32)]
    public async Task Changing_Guard_Types_Preserve_Getter_Order_And_Progress(int offset)
    {
        await using var tracker = new RaiiTracker();
        using var first = new PluginGuard<int>();
        using var second = new PluginGuard<string>();
        using var untouched = RaiiGuard.Defer(static () => { });
        var items = new IRaiiGuard[offset + 5];
        Array.Fill<IRaiiGuard>(items, tracker, 0, offset);
        var reads = 0;
        using var throwing = new Callback(() => throw new InvalidOperationException());
        using var replacing = new Callback(() =>
        {
            reads++;
            items[offset + 3] = throwing;
        });
        items[offset] = first;
        items[offset + 1] = second;
        items[offset + 2] = replacing;
        items[offset + 3] = untouched;
        items[offset + 4] = new Unsupported();

        var count = -1;
        await Assert.That(() => tracker.TryTrackRange(items, out count)).Throws<InvalidOperationException>();
        await Assert.That(count).IsEqualTo(offset + 3);
        await Assert.That(reads).IsEqualTo(1);
        await tracker.DisposeAsync();
        await Assert.That(first.IsDisposed && second.IsDisposed).IsTrue();
        await Assert.That(replacing.IsDisposed || throwing.IsDisposed || untouched.IsDisposed).IsFalse();
    }

    [Test]
    [Arguments(0)]
    [Arguments(28)]
    [Arguments(32)]
    public async Task Fourth_Type_Validates_Before_Reading_Or_Counting(int offset)
    {
        await using var tracker = new RaiiTracker();
        using var a = new PluginGuard<int>();
        using var b = new PluginGuard<string>();
        using var c = new PluginGuard<long>();
        using var padding = RaiiGuard.Defer(static () => { });
        padding.Dispose();
        var items = new IRaiiGuard[offset + 4];
        Array.Fill<IRaiiGuard>(items, padding, 0, offset);
        items[offset] = a;
        items[offset + 1] = b;
        items[offset + 2] = c;
        items[offset + 3] = new Unsupported();

        var count = -1;
        await Assert.That(() => tracker.TryTrackRange(items, out count)).Throws<ArgumentException>();
        await Assert.That(count).IsEqualTo(offset + 3);
        items[offset + 3] = null!;
        count = -1;
        await Assert.That(() => tracker.TryTrackRange(items, out count)).Throws<ArgumentNullException>();
        await Assert.That(count).IsEqualTo(offset + 3);

        var reads = 0;
        using var throwing = new Callback(() =>
        {
            reads++;
            throw new InvalidOperationException();
        });
        items[offset + 3] = throwing;
        count = -1;
        await Assert.That(() => tracker.TryTrackRange(items, out count)).Throws<InvalidOperationException>();
        await Assert.That(count).IsEqualTo(offset + 3);
        await Assert.That(reads).IsEqualTo(1);

        using var last = new PluginGuard<byte>();
        items[offset + 3] = last;
        var complete = tracker.TryTrackRange(items, out count);
        await Assert.That(complete).IsTrue();
        await Assert.That(count).IsEqualTo(items.Length);
        await tracker.DisposeAsync();
        await Assert.That(a.IsDisposed && b.IsDisposed && c.IsDisposed && last.IsDisposed).IsTrue();
        await Assert.That(throwing.IsDisposed).IsFalse();
    }

    [Test]
    public async Task Fourth_Type_Can_Replace_The_Next_Element_During_Its_Getter()
    {
        await using var tracker = new RaiiTracker();
        using var a = new PluginGuard<int>();
        using var b = new PluginGuard<string>();
        using var c = new PluginGuard<long>();
        using var original = new PluginGuard<byte>();
        using var replacement = new PluginGuard<short>();
        IRaiiGuard[] items = [a, b, c, null!, original, tracker,];
        var reads = 0;
        using var fourth = new Callback(() =>
        {
            reads++;
            items[4] = replacement;
        });
        items[3] = fourth;
        var complete = tracker.TryTrackRange(items, out var count);
        await Assert.That(complete).IsTrue();
        await Assert.That(count).IsEqualTo(items.Length);
        await Assert.That(reads).IsEqualTo(1);
        await tracker.DisposeAsync();
        await Assert.That(a.IsDisposed && b.IsDisposed && c.IsDisposed && replacement.IsDisposed).IsTrue();
        await Assert.That(original.IsDisposed || fourth.IsDisposed).IsFalse();
    }

    [Test]
    [Arguments(false, 2)]
    [Arguments(true, 2)]
    [Arguments(false, 4)]
    [Arguments(true, 4)]
    public async Task Repeated_Types_Read_Each_Instance_Once_In_Order(bool reportCount, int width)
    {
        var reads = new List<int>();
        var exits = new List<int>();
        await using var tracker = new RaiiTracker();

        // Cross a chunk boundary but keep fewer than 32 live entries. Compaction can reread getters.
        var items = new RaiiGuard[47];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = (i % width) switch
            {
                0 => new Observed<int>(i, reads, exits),
                1 => new Observed<string>(i, reads, exits),
                2 => new Observed<long>(i, reads, exits),
                _ => new Observed<byte>(i, reads, exits),
            };
        }

        try
        {
            if (reportCount)
            {
                var ok = tracker.TryTrackRange(items, out var count);
                await Assert.That(ok).IsTrue();
                await Assert.That(count).IsEqualTo(items.Length);
            }
            else
            {
                tracker.TrackRange(items);
            }

            var expected = Enumerable.Range(0, items.Length).ToArray();
            await Assert.That(reads.SequenceEqual(expected)).IsTrue();
            await tracker.DisposeAsync();
            await Assert.That(exits.SequenceEqual(expected.Where(i => i % 3 != 0).Reverse())).IsTrue();
        }
        finally
        {
            foreach (var item in items)
            {
                item.Dispose();
            }
        }
    }

    [Test]
    public async Task Range_Does_Not_Root_Children()
    {
        await using var tracker = new RaiiTracker();
        var child = RegisterWeakly(tracker);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        await Assert.That(child.IsAlive).IsFalse();
        await tracker.DisposeAsync();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RegisterWeakly(RaiiTracker tracker)
    {
        var guard = RaiiGuard.Defer(static () => { });
        tracker.TrackRange(guard);
        return new(guard);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Reentrant_Getter_Can_Replace_Collectible_Guards(bool finalizer)
    {
        await using var tracker = new RaiiTracker(finalizer);
        var (context, count) = RegisterPlugin(tracker);
        await Assert.That(count).IsEqualTo(3);
        for (var attempt = 0; attempt < 10 && context.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(context.IsAlive).IsFalse();
        GC.KeepAlive(tracker);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Context, int Count) RegisterPlugin(RaiiTracker tracker)
    {
        var plugin = new AssemblyLoadContext("TrackRange", isCollectible: true);
        var context = new WeakReference(plugin, trackResurrection: true);
        try
        {
            var assembly = plugin.LoadFromAssemblyPath(typeof(RaiiGuard).Assembly.Location);
            var argument = assembly.GetType(typeof(RaiiGuard).FullName!, throwOnError: true)!;
            var type = typeof(PluginGuard<>).MakeGenericType(argument);
            using var guard = (RaiiGuard)Activator.CreateInstance(type, nonPublic: true)!;
            IRaiiGuard[] items = [guard, guard, guard, guard,];
            using var callback = new Callback(() =>
            {
                var replacement = new Unsupported();
                items[0] = replacement;
                items[1] = replacement;
                items[3] = replacement;
                tracker.TrackRange(tracker);
            });
            items[2] = callback;
            var count = -1;
            try
            {
                tracker.TryTrackRange(items, out count);
                throw new InvalidOperationException("Accepted a replacement outside the guard hierarchy.");
            }
            catch (ArgumentException e) when (e.ParamName == "guards")
            {
                return (context, count);
            }
        }
        finally
        {
            plugin.Unload();
        }
    }

    private sealed class PluginGuard<T> : RaiiGuard
    {
        protected override void Exit()
        {
        }
    }

    private sealed class Observed<T>(int id, List<int> reads, List<int> exits) : RaiiGuard(false), IRaiiGuard
    {
        bool IRaiiGuard.IsDisposed
        {
            get
            {
                reads.Add(id);
                return id % 3 == 0;
            }
        }

        protected override void Exit()
        {
            exits.Add(id);
        }
    }

    private sealed class Callback(Action action) : RaiiGuard, IRaiiGuard
    {
        bool IRaiiGuard.IsDisposed
        {
            get
            {
                action();
                return true;
            }
        }

        protected override void Exit()
        {
        }
    }

    private sealed class Unsupported : IRaiiGuard
    {
        public bool IsDisposed
        {
            get
            {
                return false;
            }
        }
    }
}