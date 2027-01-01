// -----------------------------------------------------------------------
// <copyright file="TrackerRecoveryTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Reflection;

namespace TedToolkit.Raii.Tests.Recovery;

public sealed class TrackerRecoveryTests
{
    [Test]
    [Arguments(32)]
    [Arguments(64)]
    public async Task Scan_Retains_A_Pending_Defer_For_Retry_After_Failure(int threshold)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var pending = AsyncRaiiGuard.Defer(() => ++attempts == 1 ? new ValueTask(gate.Task) : default);
        using var filler = RaiiGuard.Defer(static () => { });
        await using (var owner = new RaiiTracker(false))
        {
            var items = new IRaiiGuard[threshold];
            Array.Fill<IRaiiGuard>(items, filler);
            items[^1] = pending;
            owner.TrackRange(items);

            var exit = pending.DisposeAsync().AsTask();
            try
            {
                // Force the scan while the last primary or overflow slot is still disposing.
                owner.Track(filler);
            }
            finally
            {
                gate.SetException(new FormatException());
            }

            await Assert.That(async () => await exit).Throws<FormatException>();
            await Assert.That(pending.IsDisposed).IsFalse();
        }

        await Assert.That(attempts).IsEqualTo(2);
        await Assert.That(pending.IsDisposed).IsTrue();
    }

    [Test]
    [Arguments(32, 0)]
    [Arguments(128, 30)]
    [Arguments(128, 31)]
    [Arguments(128, 32)]
    [Arguments(8192, 4095)]
    public async Task Scan_Visits_Each_Custom_Getter_Once_Across_Type_Changes(int size, int position)
    {
        var visits = new List<int>();
        var items = new IRaiiGuard[size + 1];
        using var first = new Child<int>();
        using var second = new Child<byte>();
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = (i - position) switch
            {
                0 => first,
                1 => second,
                _ => i % 2 == 0 ? RaiiGuard.Defer(static () => { }) : AsyncRaiiGuard.Defer(static () => default),
            };
        }

        await using (var owner = new RaiiTracker(false))
        {
            owner.TrackRange(items.AsSpan(0, size));
            first.Dispose();
            await ((AsyncRaiiGuard)items[size - 1]).DisposeAsync();
            first.Read = () => visits.Add(1);
            second.Read = () => visits.Add(2);
            var accepted = owner.TryTrackRange(items.AsSpan(size), out var processed);
            await Assert.That((accepted, processed)).IsEqualTo((true, 1));
            await Assert.That(visits.SequenceEqual([1, 2,])).IsTrue();
            first.Read = null;
            second.Read = null;
        }

        await Assert.That(items.All(static item => item.IsDisposed)).IsTrue();
        GC.KeepAlive(items);
    }

    [Test]
    [Arguments(32, 0)]
    [Arguments(64, 31)]
    [Arguments(128, 32)]
    [Arguments(256, 127)]
    [Arguments(4096, 2048)]
    public async Task Mixed_Scan_Retry_Rechecks_Custom_Getter_And_Preserves_Order(int threshold, int hole)
    {
        var order = new List<int>();
        using var probe = new Child<byte>() { Release = () => order.Add(threshold - 1), };
        var items = new IRaiiGuard[threshold + 1];
        for (var i = 0; i < items.Length; i++)
        {
            if (i == threshold - 1)
            {
                items[i] = probe;
                continue;
            }

            var index = i;
            items[i] = i % 2 == 0
                ? RaiiGuard.Defer(() => order.Add(index))
                : AsyncRaiiGuard.Defer(() =>
                {
                    order.Add(index);
                    return default;
                });
        }

        await using (var owner = new RaiiTracker(false))
        {
            owner.TrackRange(items.AsSpan(0, threshold));
            if (items[hole] is RaiiGuard sync)
            {
                sync.Dispose();
            }
            else
            {
                await ((AsyncRaiiGuard)items[hole]).DisposeAsync();
            }

            order.Clear();
            var reads = 0;
            probe.Read = () =>
            {
                reads++;
                throw new FormatException();
            };
            var count = -1;
            try
            {
                owner.TryTrackRange(items.AsSpan(threshold), out count);
                Assert.Fail("The custom getter should have interrupted the scan.");
            }
            catch (FormatException)
            {
                await Assert.That(count).IsEqualTo(0);
            }

            probe.Read = () => reads++;
            var accepted = owner.TryTrackRange(items.AsSpan(threshold), out count);
            await Assert.That((accepted, count, reads)).IsEqualTo((true, 1, 2));
            probe.Read = null;
        }

        await Assert.That(order.SequenceEqual(Enumerable.Range(0, threshold + 1).Where(i => i != hole).Reverse())).IsTrue();
        GC.KeepAlive(items);
    }

    [Test]
    [Arguments(1)]
    [Arguments(4)]
    [Arguments(31)]
    [Arguments(32)]
    [Arguments(33)]
    [Arguments(65)]
    public async Task First_Live_Registration_After_Skips_Is_Isolated_From_Another_Owner(int count)
    {
        var order = new List<int>();
        var skipped = RaiiGuard.Defer(static () => { });
        skipped.Dispose();
        using var sibling = RaiiGuard.Defer(() => order.Add(-1));
        var guards = Enumerable.Range(0, count)
            .Select(i => RaiiGuard.Defer(i, index => order.Add(index))).ToArray();
        await using (var other = new RaiiTracker(false))
        {
            await using (var owner = new RaiiTracker(false))
            {
                IRaiiGuard[] input = [owner, skipped, .. guards, null!, sibling,];
                var processed = -1;
                try
                {
                    owner.TryTrackRange(input, out processed);
                    Assert.Fail("Expected a null guard to stop registration.");
                }
                catch (ArgumentNullException error) when (error.ParamName == "guards")
                {
                    await Assert.That(processed).IsEqualTo(count + 2);
                }

                other.Track(sibling);
            }

            await Assert.That(order.SequenceEqual(Enumerable.Range(0, count).Reverse())).IsTrue();
            await Assert.That(sibling.IsDisposed).IsFalse();
        }

        await Assert.That(order[^1]).IsEqualTo(-1);
        GC.KeepAlive(guards);
    }

    [Test]
    [Arguments(32, 0)]
    [Arguments(32, 31)]
    [Arguments(32, 32)]
    [Arguments(64, 31)]
    [Arguments(64, 32)]
    [Arguments(64, 33)]
    [Arguments(64, 64)]
    public async Task Scalar_Scan_Then_Range_Uses_The_New_Tail(int threshold, int survivors)
    {
        var order = new List<int>();
        var guards = Enumerable.Range(0, threshold + 34)
            .Select(i => RaiiGuard.Defer(i, index => order.Add(index))).ToArray();
        await using (var tracker = new RaiiTracker(false))
        {
            tracker.TrackRange(new ReadOnlySpan<IRaiiGuard>(guards, 0, threshold));
            for (var i = 0; i < threshold - survivors; i++)
            {
                guards[i].Dispose();
            }

            order.Clear();
            var added = tracker.TryTrack(guards[threshold]);
            var accepted = tracker.TryTrackRange(new ReadOnlySpan<IRaiiGuard>(guards, threshold + 1, 32), out var processed);
            tracker.Track(guards[^1]);
            await Assert.That((added, accepted, processed)).IsEqualTo((true, true, 32));
        }

        var expected = Enumerable.Range(threshold - survivors, survivors + 34).Reverse();
        await Assert.That(order.SequenceEqual(expected)).IsTrue();
        GC.KeepAlive(guards);
    }

    [Test]
    [Arguments(0)]
    [Arguments(32)]
    [Arguments(48)]
    public async Task Overflow_Getter_Can_Grow_Storage_During_Compaction(int holes)
    {
        var order = new List<int>();
        using var probe = new Child<int>() { Release = () => order.Add(32), };
        var guards = Enumerable.Range(0, 161)
            .Select(i => i == 32 ? (IRaiiGuard)probe : RaiiGuard.Defer(i, index => order.Add(index))).ToArray();
        await using (var owner = new RaiiTracker(false))
        {
            owner.TrackRange(guards.AsSpan(0, 64));
            for (var i = 0; i < holes; i++)
            {
                ((RaiiGuard)guards[i < 32 ? i : i + 1]).Dispose();
            }

            order.Clear();
            probe.Read = () =>
            {
                probe.Read = null;
                owner.TrackRange(guards.AsSpan(64, 96));
            };

            var ok = owner.TryTrackRange(guards.AsSpan(160), out var count);
            await Assert.That((ok, count)).IsEqualTo((true, 1));
        }

        var expected = Enumerable.Range(0, guards.Length).Where(i => i == 32 || (i < 32 ? i : i - 1) >= holes);
        await Assert.That(order.SequenceEqual(expected.Reverse())).IsTrue();
        GC.KeepAlive(guards);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(31)]
    [Arguments(32)]
    [Arguments(33)]
    [Arguments(63)]
    [Arguments(64)]
    [Arguments(65)]
    [Arguments(129)]
    public async Task Mixed_Ranges_Keep_Order_Across_Registration_APIs(int length)
    {
        // Reuse the same thread cache across changes of both length and API.
        foreach (var size in new[] { 8, length, 32, length, })
        {
            var log = new List<int>();
            var items = new IRaiiGuard[size];
            for (var i = 0; i < size; i++)
            {
                items[i] = (i & 1) == 0
                    ? RaiiGuard.Defer(i, index => log.Add(index))
                    : AsyncRaiiGuard.Defer(i, index =>
                    {
                        log.Add(index);
                        return default;
                    });
            }

            await using (var owner = new RaiiTracker(false))
            {
                var prefix = Math.Min(1, size);
                owner.TrackRange(items.AsSpan(0, prefix));
                var ok = owner.TryTrackRange(items.AsSpan(prefix), out var count);
                await Assert.That((ok, count)).IsEqualTo((true, size - prefix));
                await Assert.That(owner.TryTrackRange([owner,], out _)).IsTrue();
            }

            await Assert.That(log.SequenceEqual(Enumerable.Range(0, size).Reverse())).IsTrue();
            GC.KeepAlive(items);
        }
    }

    [Test]
    [Arguments(32, 0)]
    [Arguments(32, 1)]
    [Arguments(32, 31)]
    [Arguments(32, 32)]
    [Arguments(64, 0)]
    [Arguments(64, 1)]
    [Arguments(64, 31)]
    [Arguments(64, 32)]
    [Arguments(64, 33)]
    [Arguments(64, 64)]
    [Arguments(128, 0)]
    [Arguments(128, 31)]
    [Arguments(128, 32)]
    [Arguments(128, 33)]
    [Arguments(128, 36)]
    [Arguments(128, 37)]
    [Arguments(128, 64)]
    [Arguments(128, 65)]
    [Arguments(128, 128)]
    public async Task Refill_After_Compaction_Preserves_The_Live_Tail(int threshold, int kept)
    {
        var log = new List<int>();
        var items = Enumerable.Range(0, threshold + 65)
            .Select(i => (IRaiiGuard)RaiiGuard.Defer(i, index => log.Add(index))).ToArray();
        await using (var owner = new RaiiTracker(false))
        {
            owner.TrackRange(items.AsSpan(0, threshold));
            for (var i = 0; i < threshold - kept; i++)
            {
                ((RaiiGuard)items[i]).Dispose();
            }

            log.Clear();
            var ok = owner.TryTrackRange(items.AsSpan(threshold), out var count);
            await Assert.That((ok, count)).IsEqualTo((true, 65));
        }

        await Assert.That(log.SequenceEqual(Enumerable.Range(threshold - kept, kept + 65).Reverse())).IsTrue();
        GC.KeepAlive(items);
    }

    [Test]
    [Arguments(32)]
    [Arguments(64)]
    public async Task Getter_Can_Fill_The_Last_Slot_Before_The_Outer_Append(int threshold)
    {
        var order = new List<int>();
        using var nested = RaiiGuard.Defer(() => order.Add(1));
        using var probe = new Child<int>() { Release = () => order.Add(2), };
        await using var last = AsyncRaiiGuard.Defer(() =>
        {
            order.Add(3);
            return default;
        });
        var prefix = Enumerable.Range(1, threshold - 1).Select(_ => RaiiGuard.Defer(static () => { })).ToArray();
        await using (var owner = new RaiiTracker(false))
        {
            owner.TrackRange(prefix);
            probe.Read = () =>
            {
                probe.Read = null;
                owner.TrackRange(nested);
            };

            var ok = owner.TryTrackRange([owner, probe, last,], out var count);
            await Assert.That((ok, count)).IsEqualTo((true, 3));
        }

        await Assert.That(order.SequenceEqual([3, 2, 1,])).IsTrue();
        await Assert.That(prefix.All(item => item.IsDisposed)).IsTrue();
    }

    [Test]
    [Arguments(32, false)]
    [Arguments(32, true)]
    [Arguments(64, false)]
    [Arguments(64, true)]
    public async Task Range_Uses_The_Post_Scan_Insert_Position(int threshold, bool leaveHole)
    {
        await using var owner = new RaiiTracker(false);
        using var probe = new Child<int>();
        using var skipped = new Child<byte>();
        var order = new List<int>();
        using var nested = RaiiGuard.Defer(() => order.Add(1));
        using var outer = RaiiGuard.Defer(() => order.Add(2));
        await using var last = AsyncRaiiGuard.Defer(() =>
        {
            order.Add(3);
            return default;
        });
        var items = new IRaiiGuard[threshold];
        for (var i = 0; i < threshold - 1; i++)
        {
            items[i] = RaiiGuard.Defer(static () => { });
        }

        items[^1] = probe;
        owner.TrackRange(items);
        if (leaveHole)
        {
            ((RaiiGuard)items[0]).Dispose();
        }

        skipped.Dispose();
        probe.Read = () =>
        {
            probe.Read = null;
            owner.TrackRange(nested);
        };

        var ok = owner.TryTrackRange([owner, skipped, outer, last,], out var count);
        await owner.DisposeAsync();
        await Assert.That((ok, count)).IsEqualTo((true, 4));
        await Assert.That(order.SequenceEqual([3, 2, 1,])).IsTrue();
        await Assert.That(items.All(item => item.IsDisposed)).IsTrue();
    }

    [Test]
    [Arguments(1, 4)]
    [Arguments(4, 4)]
    [Arguments(5, 8)]
    [Arguments(9, 16)]
    [Arguments(16, 16)]
    [Arguments(17, 32)]
    [Arguments(32, 32)]
    public async Task Short_Batches_Do_Not_Park_Speculative_Capacity(int live, int limit)
    {
        // TLS must start empty. Keep registration, release and the observation on one thread.
        var capacity = await Task.Factory.StartNew(async () =>
        {
            var tracker = new RaiiTracker(false);
            var items = Enumerable.Range(0, 32).Select(_ => RaiiGuard.Defer(static () => { })).ToArray();
            for (var i = live; i < items.Length; i++)
            {
                items[i].Dispose();
            }

            tracker.TrackRange(items);
            await tracker.DisposeAsync();
            var holder = typeof(RaiiTracker).GetNestedType("GuardEntries", BindingFlags.NonPublic)!;
            var cache = holder.GetField("_cache", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
            var slots = (Array)holder.GetField("_handles", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cache)!;
            return items.All(item => item.IsDisposed) ? slots.Length : int.MaxValue;
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        await Assert.That(capacity).IsEqualTo(limit);
    }

    [Test]
    [Arguments(0, 9, 16)]
    [Arguments(3, 8, 8)]
    [Arguments(4, 9, 16)]
    [Arguments(28, 4, 4)]
    [Arguments(32, 5, 8)]
    public async Task First_Live_Append_Sizes_Only_The_Unprocessed_Chunk(int skipped, int remaining, int expected)
    {
        var result = await Task.Factory.StartNew(async () =>
        {
            await using var owner = new RaiiTracker(false);
            using var a = new Child<int>();
            using var b = new Child<long>();
            using var c = new Child<byte>();
            a.Dispose();
            b.Dispose();
            c.Dispose();
            IRaiiGuard[] prefix = [a, b, c, owner,];
            var items = Enumerable.Range(0, skipped + remaining)
                .Select(i => i == skipped ? RaiiGuard.Defer(static () => { }) : prefix[i % prefix.Length]).ToArray();
            var ok = owner.TryTrackRange(items, out var count);
            var holder = typeof(RaiiTracker).GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
            var slots = (Array)holder.GetType().GetField("_handles", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(holder)!;
            await owner.DisposeAsync();
            return (ok, count, slots.Length, items.All(item => item.IsDisposed));
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        await Assert.That(result).IsEqualTo((true, skipped + remaining, expected, true));
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(15)]
    [Arguments(31)]
    [Arguments(32)]
    [Arguments(33)]
    [Arguments(63)]
    public async Task Deferred_Prefix_Preserves_The_First_Custom_Getter_And_Error_Position(int length)
    {
        await using var owner = new RaiiTracker(false);
        using var custom = new Child<int>();
        using var replacement = new Child<byte>();
        using var original = new Child<long>();
        using var skipped = RaiiGuard.Defer(static () => { });
        skipped.Dispose();
        var items = new IRaiiGuard[length + 5];
        var released = new List<int>();
        for (var i = 0; i < length; i++)
        {
            var position = i;
            items[i] = i % 2 == 0
                ? RaiiGuard.Defer(() => released.Add(position))
                : AsyncRaiiGuard.Defer(() =>
                {
                    released.Add(position);
                    return default;
                });
        }

        items[length] = custom;
        items[length + 1] = original;
        items[length + 2] = owner;
        items[length + 3] = skipped;
        var reads = 0;
        custom.Read = () =>
        {
            reads++;
            items[length + 1] = replacement;
        };
        var count = 0;
        var error = await Assert.That(() => owner.TryTrackRange(items, out count)).Throws<ArgumentNullException>();
        await Assert.That(error!.ParamName).IsEqualTo("guards");
        await Assert.That(count).IsEqualTo(length + 4);

        // Appending the replacement at capacity scans the just-registered custom guard.
        await Assert.That(reads).IsEqualTo(length is 31 or 63 ? 2 : 1);
        custom.Read = null;
        await owner.DisposeAsync();
        await Assert.That(replacement.IsDisposed).IsTrue();
        await Assert.That(original.IsDisposed).IsFalse();
        await Assert.That(released.SequenceEqual(Enumerable.Range(0, length).Reverse())).IsTrue();
        GC.KeepAlive(items);
    }

    [Test]
    public async Task Last_Getter_Can_Replace_The_Next_Chunk_Before_Validation()
    {
        await using var owner = new RaiiTracker(false);
        using var trigger = new Child<int>();
        using var original = new Child<long>();
        using var replacement = new Child<byte>();
        var items = Enumerable.Repeat<IRaiiGuard>(owner, 34).ToArray();
        items[31] = trigger;
        items[32] = original;
        items[33] = null!;
        trigger.Read = () => items[32] = replacement;
        var count = 0;
        var error = await Assert.That(() => owner.TryTrackRange(items, out count)).Throws<ArgumentNullException>();
        await Assert.That(error!.ParamName).IsEqualTo("guards");
        await Assert.That(count).IsEqualTo(33);
        await owner.DisposeAsync();
        await Assert.That(replacement.IsDisposed).IsTrue();
        await Assert.That(original.IsDisposed).IsFalse();
    }

    [Test]
    public async Task Interrupted_First_Batch_Can_Continue_Through_Overflow_And_Retry()
    {
        await using var owner = new RaiiTracker(false);
        var order = new List<int>();
        var items = Enumerable.Range(0, 4096).Select(i => RaiiGuard.Defer(i, order.Add)).ToArray();
        using var failed = new Child<int>();
        var prefix = items.Take(32).Cast<IRaiiGuard>().ToArray();
        prefix[3] = null!;
        await Assert.That(() => owner.TrackRange(prefix)).Throws<ArgumentNullException>();
        owner.TrackRange(items.AsSpan(3).ToArray());
        failed.Release = static () => throw new FormatException();
        owner.Track(failed);
        await Assert.That(async () => await owner.DisposeAsync()).Throws<FormatException>();
        await Assert.That(order.SequenceEqual(Enumerable.Range(0, items.Length).Reverse())).IsTrue();
        failed.Release = () => order.Add(-1);
        await owner.DisposeAsync();
        await Assert.That(order.Count).IsEqualTo(items.Length + 1);
        await Assert.That(order[^1]).IsEqualTo(-1);
        GC.KeepAlive(items);
    }

    [Test]
    [Arguments(false, 0)]
    [Arguments(true, 0)]
    [Arguments(false, 1)]
    [Arguments(true, 1)]
    [Arguments(false, 4)]
    [Arguments(true, 4)]
    public async Task Getter_Starting_Disposal_Rejects_Live_Item(bool pending, int size)
    {
        await using var owner = new RaiiTracker(false);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var blocker = AsyncRaiiGuard.Defer(() => new ValueTask(gate.Task));
        using var first = new Child<int>();
        using var second = new Child<long>();
        using var third = new Child<double>();
        using var trigger = new Child<byte>();
        Task? cleanup = null;
        trigger.Read = () => cleanup = owner.DisposeAsync().AsTask();
        if (pending)
        {
            owner.Track(blocker);
        }

        var count = 0;
        bool accepted;
        try
        {
            accepted = size switch
            {
                0 => owner.TryTrack(trigger),
                1 => owner.TryTrackRange([trigger,], out count),
                _ => owner.TryTrackRange([first, second, third, trigger,], out count),
            };

            // Self is a successful skip only while the tracker is active.
            var self = owner.TryTrackRange([owner,], out var progress);
            await Assert.That((self, progress)).IsEqualTo((false, 0));
        }
        finally
        {
            gate.TrySetResult();
        }

        await cleanup!;
        await Assert.That(accepted).IsFalse();
        await Assert.That(count).IsEqualTo(Math.Max(0, size - 1));
        await Assert.That(trigger.IsDisposed).IsFalse();
        await Assert.That(first.IsDisposed && second.IsDisposed && third.IsDisposed).IsEqualTo(size == 4);
    }

    [Test]
    public async Task Getter_Failure_Retains_One_Weak_Retry_And_Continues_Lifo()
    {
        var log = new List<int>();
        await using var owner = new RaiiTracker();
        using var first = RaiiGuard.Defer(() => log.Add(1));
        using var bad = new Child<int>() { Release = () => log.Add(2), };
        using var last = RaiiGuard.Defer(() => log.Add(3));
        using var next = RaiiGuard.Defer(() => log.Add(4));
        owner.TrackRange(first, bad, last);
        owner.TrackRange(Enumerable.Repeat<IRaiiGuard>(bad, 33).ToArray());
        var reads = 0;
        bad.Read = () =>
        {
            reads++;
            throw new InvalidOperationException();
        };
        await Assert.That(async () => await owner.DisposeAsync()).Throws<InvalidOperationException>();
        await Assert.That(reads).IsEqualTo(1);
        await Assert.That(log.SequenceEqual([3, 1,])).IsTrue();
        bad.Read = null;
        await Assert.That(owner.TryTrack(next)).IsTrue();
        await owner.DisposeAsync();
        await Assert.That(log.SequenceEqual([3, 1, 4, 2,])).IsTrue();
    }

    [Test]
    public async Task Failed_Exit_Does_Not_Require_A_Second_Getter_Read()
    {
        await using var owner = new RaiiTracker();
        using var first = new Child<int>();
        using var bad = new Child<byte>();
        bad.Release = () =>
        {
            bad.Read = static () => throw new ArgumentException();
            throw new InvalidOperationException();
        };
        owner.TrackRange(first, bad, bad);
        await Assert.That(async () => await owner.DisposeAsync()).Throws<InvalidOperationException>();
        await Assert.That(first.IsDisposed).IsTrue();
        bad.Read = null;
        bad.Release = null;
        await owner.DisposeAsync();
        await Assert.That(bad.IsDisposed).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Compaction_Getter_Can_Reenter_With_A_Dead_Predecessor(bool dispose)
    {
        await using var owner = new RaiiTracker(false);
        using var removed = new Child<int>();
        using var trigger = new Child<long>();
        using var extra = new Child<float>();
        using var last = new Child<double>();
        using var live = new Child<byte>();
        owner.TrackRange(removed, live, trigger);
        owner.TrackRange(Enumerable.Repeat<IRaiiGuard>(live, 29).ToArray());
        removed.Dispose();
        Task? cleanup = null;
        trigger.Read = () =>
        {
            trigger.Read = null;
            if (dispose)
            {
                cleanup = owner.DisposeAsync().AsTask();
            }
            else
            {
                owner.Track(extra);
            }
        };
        var accepted = owner.TryTrack(last);
        await (dispose ? cleanup! : owner.DisposeAsync().AsTask());
        await Assert.That(accepted).IsEqualTo(!dispose);
        await Assert.That(live.IsDisposed && trigger.IsDisposed).IsTrue();
        await Assert.That(last.IsDisposed).IsEqualTo(!dispose);
        await Assert.That(extra.IsDisposed).IsEqualTo(!dispose);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Throwing_API_Maps_Reentrant_Rejection_To_ObjectDisposedException(bool batch)
    {
        await using var owner = new RaiiTracker();
        using var item = new Child<int>();
        Task? cleanup = null;
        item.Read = () => cleanup = owner.DisposeAsync().AsTask();
        await Assert.That(Register).Throws<ObjectDisposedException>();
        await cleanup!;
        await Assert.That(item.IsDisposed).IsFalse();

        void Register()
        {
            if (batch)
            {
                owner.TrackRange(item);
            }
            else
            {
                owner.Track(item);
            }
        }
    }

    [Test]
    public async Task Getter_And_Exit_Failures_Aggregate_And_Retry_In_Lifo_Order()
    {
        await using var owner = new RaiiTracker(false);
        var log = new List<int>();
        using var first = new Child<int>() { Release = () => log.Add(1), };
        using var exit = new Child<byte>();
        using var getter = new Child<float>() { Release = () => log.Add(3), };
        owner.TrackRange(first, exit, getter);
        exit.Release = static () => throw new FormatException();
        getter.Read = static () => throw new InvalidOperationException();
        var error = await Assert.That(async () => await owner.DisposeAsync()).Throws<AggregateException>();
        await Assert.That(error!.InnerExceptions.Count).IsEqualTo(2);
        await Assert.That(error.InnerExceptions[0] is InvalidOperationException).IsTrue();
        await Assert.That(error.InnerExceptions[1] is FormatException).IsTrue();
        await Assert.That(log.SequenceEqual([1,])).IsTrue();
        getter.Read = null;
        exit.Release = () => log.Add(2);
        await owner.DisposeAsync();
        await Assert.That(log.SequenceEqual([1, 3, 2,])).IsTrue();
    }

    private sealed class Child<T> : RaiiGuard, IRaiiGuard
    {
        public Action? Read { get; set; }

        public Action? Release { get; set; }

        bool IRaiiGuard.IsDisposed
        {
            get
            {
                Read?.Invoke();
                return IsDisposed;
            }
        }

        protected override void Exit()
        {
            Release?.Invoke();
        }
    }
}