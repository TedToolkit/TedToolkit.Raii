#if NET10_0_OR_GREATER
using Slot = System.Runtime.InteropServices.WeakGCHandle<TedToolkit.Raii.IRaiiGuard>;
#else
using Slot = System.Runtime.InteropServices.GCHandle;
#endif

using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

using TedToolkit.Raii;

internal static class HandleCheck
{
    static Slot[] GetHandles(RaiiTracker tracker)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var entries = typeof(RaiiTracker).GetField("_entries", flags)!.GetValue(tracker)!;
        return (Slot[])entries.GetType().GetField("_handles", flags)!.GetValue(entries)!;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (Slot[], Slot[]) Abandon(RaiiGuard guard, bool enabled)
    {
        var tracker = new RaiiTracker(enabled);
        for (int i = 0; i < 128; i++) tracker.Track(guard);
        GC.KeepAlive(guard); return (GetHandles(tracker), Tail(tracker));
    }

    static void Check(Slot[] handles, int expected)
    {
        if (handles.Count(h => h.IsAllocated) != expected) throw new Exception("Handle count mismatch");
    }

    static void Cleared(Slot[] slots)
    {
        foreach (ref var s in slots.AsSpan()) if (s.IsAllocated)
        {
#if NET10_0_OR_GREATER
            if(s.TryGetTarget(out _)) throw new Exception("cached target");
#else
            if (s.Target != null) throw new Exception("cached target");
#endif
        }
    }

    static void Finish(RaiiTracker t) => t.DisposeAsync().AsTask().GetAwaiter().GetResult();
    static void Gc() { for (int j = 0; j < 4; j++) { GC.Collect(); GC.WaitForPendingFinalizers(); } }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Dedicated(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { failure = e; } });
        thread.Start(); thread.Join();
        if (failure != null) throw failure;
    }

    static void Lifetime(bool enabled)
    {
        var captured = new List<Slot[]>();
        for (int j = 0; j < 32; j++)
        {
            Dedicated(() =>
            {
                var first = new RaiiTracker(enabled);
                using var g = RaiiGuard.Defer(static () => { });
                for (int k = 0; k < 32; k++) first.Track(g);
                var slots = GetHandles(first);
                Finish(first); Check(slots, 32); Cleared(slots); Check(GetHandles(first), 0);
                var next = new RaiiTracker(enabled);
                using var last = RaiiGuard.Defer(static () => { });
                next.Track(last);
                if (!ReferenceEquals(GetHandles(next), slots)) throw new Exception("Array not reused");
                Finish(next); Check(slots, 32); Cleared(slots);
                captured.Add(slots);
                GC.KeepAlive(first);
            });
        }
        Gc();
        foreach (var slots in captured) Check(slots, 0);
        Console.WriteLine("Thread exit: 32 x 32 slots returned, retargeted, cleared and freed.");
        Dedicated(() =>
        {
            using var a = RaiiGuard.Defer(static () => { });
            using var b = RaiiGuard.Defer(static () => { });
            var outer = new RaiiTracker(enabled);
            var inner = new RaiiTracker(enabled);
            for (int k = 0; k < 32; k++) outer.Track(a);
            inner.Track(b);
            var full = GetHandles(outer); var small = GetHandles(inner);
            Finish(outer); Check(full, 32); Cleared(full);
            Finish(inner); Check(small, 0);
            using var c = RaiiGuard.Defer(static () => { });
            var cross = new RaiiTracker(enabled); cross.Track(c);
            Dedicated(() => Finish(cross)); Check(full, 0);
            if (!c.IsDisposed) throw new Exception("cross thread");
            var big = new RaiiTracker(enabled);
            using var d = RaiiGuard.Defer(static () => { });
            for (int k = 0; k < 33; k++) big.Track(d);
            var large = Tail(big);
            Finish(big); Check(large, 0);
        });
        Console.WriteLine("Nested, cross-thread short return, oversized direct release passed.");
        using var live = RaiiGuard.Defer(static () => { });
        Slot[] tail = [];
        Dedicated(() =>
        {
            using var g = RaiiGuard.Defer(static () => { });
            var warm = new RaiiTracker(enabled);
            for (int i = 0; i < 32; i++) warm.Track(g);
            Finish(warm);
            var shortLived = new RaiiTracker(enabled);
            shortLived.Track(live);
            tail = GetHandles(shortLived);
            Check(tail, 32);
            GC.KeepAlive(shortLived);
        });
        Gc(); Check(tail, 0);
        if (live.IsDisposed != enabled) throw new Exception("short fallback");
        Console.WriteLine("Abandoned short rental freed all 32 slots.");
    }

    static Slot[] Slots(RaiiTracker t, string name)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var owner = typeof(RaiiTracker).GetField("_entries", flags)!.GetValue(t)!;
        return (Slot[])owner.GetType().GetField(name, flags)!.GetValue(owner)!;
    }

    static Slot[] Tail(RaiiTracker t) => Slots(t, "_overflow");
    public static bool D2;
    static void Boundaries(bool enabled, bool batch)
    {
        var arrays = new List<Slot[]>();
        Dedicated(() =>
        {
            Slot[]? old = null;
            foreach (int size in new[] { 32, 33, 36, 37, 64, 65, 128, 129, 4096, 1 })
            {
                var t = new RaiiTracker(enabled);
                using var child = RaiiGuard.Defer(static () => { });
                if (batch)
                {
                    var input = new IRaiiGuard[size];
                    Array.Fill(input, child);
                    t.TrackRange(input);
                }
                else
                {
                    for (int i = 0; i < size; i++) t.Track(child);
                }
                var h = GetHandles(t); var o = Tail(t);
                int expect = size switch { <= 32 => 0, <= 36 => D2 ? 32 : 4, <= 64 => 32, <= 128 => 96, <= 256 => 224, _ => 4064 };
                if (h.Length != 32 || o.Length != expect || old != null && !ReferenceEquals(old, h)) throw new Exception("boundary " + size);
                Check(h, 32); Check(o, Math.Max(0, size - 32));
                Finish(t);
                Check(o, 0); Check(h, 32); Cleared(h);
                if (!child.IsDisposed || Tail(t).Length != 0 || GetHandles(t).Length != 0) throw new Exception("detach failed");
                old = h;
            }
            var owner = typeof(RaiiTracker).GetNestedType("GuardEntries", BindingFlags.NonPublic)!;
            var cached = owner.GetField("_cache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            var held = (Slot[])owner.GetField("_handles", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cached)!;
            var spill = (Slot[])owner.GetField("_overflow", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cached)!;
            if (held.Length != 32 || spill.Length != 0 || !ReferenceEquals(old, held)) throw new Exception("retained storage");
            arrays.Add(held);
        });
        Gc(); Check(arrays[0], 0);
        Dedicated(() =>
        {
            var t = new RaiiTracker(enabled);
            using var active = RaiiGuard.Defer(static () => { });
            using var dead = RaiiGuard.Defer(static () => { });
            for (int i = 0; i < 64; i++) t.Track(i < 40 ? dead : active);
            dead.Dispose();
            var o = Tail(t);
            t.Track(active); Check(o, 0); Check(Tail(t), 0); Check(GetHandles(t), 25);
            if (Tail(t).Length != 0) throw new Exception("compaction retained tail");
            Finish(t);
            if (!active.IsDisposed) throw new Exception("moved entries");
        });
        Console.WriteLine((batch ? "Batch " : "Single ") + "Primary reused 32..4096..1; exact capacities; overflow detached and zeroed; cached tail=0; compacted to 25.");
    }

    public static void Run()
    {
        foreach (var enabled in new[] { true, false }) { Boundaries(enabled, false); Boundaries(enabled, true); Lifetime(enabled); Dedicated(() => RunOption(enabled)); }
    }

    static void RunOption(bool enabled)
    {
        Console.WriteLine($"enabled={enabled}");
        using var child = RaiiGuard.Defer(static () => { });
        var arrays = new List<Slot[]>();
        for (int i = 0; i < 100; i++) { var (p, o) = Abandon(child, enabled); arrays.Add(p); arrays.Add(o); }
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        foreach (var a in arrays) Check(a, 0);
        if (child.IsDisposed != enabled) throw new Exception("Fallback mismatch");
        Console.WriteLine("Abandoned: 100 trackers x 128 registrations cleared, child behavior matched.");
        using var active = RaiiGuard.Defer(static () => { });
        var tracker = new RaiiTracker(enabled);
        for (int i = 0; i < 32; i++)
        {
            if (i % 2 == 0) tracker.Track(active);
            else { using var t = RaiiGuard.Defer(static () => { }); tracker.Track(t); }
        }
        var handles = GetHandles(tracker);
        Check(handles, 32);
        tracker.Track(active);
        Check(handles, 17);
        tracker.DisposeAsync().GetAwaiter().GetResult();
        Check(handles, 17); Cleared(handles);
        if (!active.IsDisposed) throw new Exception("Missed callback");
        Console.WriteLine("Compaction: 32 -> 17 (16 survivors + 1 new) -> 17 cleared cached slots.");
        var attempts = 0;
        var f = RaiiGuard.Defer(() => { if (++attempts == 1) throw new InvalidOperationException(); });
        var retry = new RaiiTracker(enabled);
        retry.Track(f); retry.Track(f);
        var first = GetHandles(retry);
        try { retry.DisposeAsync().GetAwaiter().GetResult(); } catch (InvalidOperationException) { }
        Check(first, 16);
        var second = GetHandles(retry);
        Check(second, 16);
        if (!ReferenceEquals(first, second)) throw new Exception("Expected to reuse handle storage");
        retry.DisposeAsync().GetAwaiter().GetResult();
        Check(second, 16); Cleared(second);
        if (!f.IsDisposed || attempts != 2) throw new Exception("Retry mismatch");
        Console.WriteLine("Failed duplicate: 2 -> 1 -> 0 active. Callback attempts: 2.");
    }
}

class Program
{
    static long Size(Type t)
    {
        for (int i = 0; i < 100; i++) GC.SuppressFinalize(RuntimeHelpers.GetUninitializedObject(t));
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 8192; i++) GC.SuppressFinalize(RuntimeHelpers.GetUninitializedObject(t));
        return (GC.GetAllocatedBytesForCurrentThread() - start) / 8192;
    }

    static void Main(string[] args)
    {
        var t = typeof(RaiiTracker);
        var e = t.GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!.FieldType;
        var h = e.GetField("_handles", BindingFlags.Instance | BindingFlags.NonPublic)!.FieldType.GetElementType()!;
        Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {args[0]} MVID={t.Module.ModuleVersionId} tracker={Size(t)} entries={Size(e)} slot={ArraySlot(h)} type={h.Name}");
        if (args[0].StartsWith("Current") && (Size(t) > (IntPtr.Size == 8 ? 40 : 24) || Size(e) > 4 * IntPtr.Size))
            throw new Exception("Tracker or handle owner grew beyond D3");
        var signatures = Signatures(t.Assembly);
        File.WriteAllLines(args[0] + ".api.txt", signatures);
        foreach (var path in args.Skip(1))
        {
            var context = new AssemblyLoadContext(path);
            var baseline = context.LoadFromAssemblyPath(Path.GetFullPath(path));
            var expected = Signatures(baseline);
            // Historical array/handle snapshots predate the two range methods.
            var actual = path.StartsWith("Current/") || path.StartsWith("Current\\") ? signatures :
                signatures.Where(s => !s.StartsWith("TedToolkit.Raii.RaiiTracker Void TrackRange(") &&
                                      !s.StartsWith("TedToolkit.Raii.RaiiTracker Boolean TryTrackRange(")).ToArray();
            if (!actual.SequenceEqual(expected))
                throw new Exception($"Public or protected API differs from {path}");
            Console.WriteLine($"API matched {path}");
        }

        Console.WriteLine($"Architecture={RuntimeInformation.ProcessArchitecture} ServerGC={System.Runtime.GCSettings.IsServerGC}");
        var instances = new RaiiTracker[4096];
        for (int j = 0; j < 100; j++) new RaiiTracker().DisposeAsync().GetAwaiter().GetResult();
        long m = GC.GetAllocatedBytesForCurrentThread();
        for (int j = 0; j < instances.Length; j++) instances[j] = new RaiiTracker();
        long bytes = (GC.GetAllocatedBytesForCurrentThread() - m) / instances.Length;
        foreach (var v in instances) v.DisposeAsync().GetAwaiter().GetResult();
        Console.WriteLine($"ctor={bytes}");
        if (args[0].StartsWith("D") || args[0].StartsWith("Current"))
        {
            HandleCheck.D2 = args[0].StartsWith("D2");
            HandleCheck.Run();
        }
        foreach (int cap in new[] { 4, 32, 96, 224, 4064 })
        {
            var lease = System.Buffers.ArrayPool<Slot>.Shared.Rent(cap);
            Console.WriteLine($"Pool request={cap} rented={lease.Length}");
            System.Buffers.ArrayPool<Slot>.Shared.Return(lease, clearArray: true);
        }
    }

    static string[] Signatures(Assembly library) =>
        library.GetExportedTypes()
            .SelectMany(type => type.GetMembers(BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m is MethodBase b && (b.IsPublic || b.IsFamily || b.IsFamilyOrAssembly)
                         || m is FieldInfo f && (f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly))
                .Select(m => $"{type} {m}")
                .Append($"{type} : {type.BaseType} {string.Join(",", type.GetInterfaces().Where(i => i.IsVisible).Select(i => i.ToString()))}"))
            .Order(StringComparer.Ordinal)
            .ToArray();

    static long ArraySlot(Type t)
    {
        _ = Array.CreateInstance(t, 1);
        var b = GC.GetAllocatedBytesForCurrentThread();
        var items = Array.CreateInstance(t, 8192);
        long n = (GC.GetAllocatedBytesForCurrentThread() - b) / 8192;
        GC.KeepAlive(items);
        return n;
    }
}
