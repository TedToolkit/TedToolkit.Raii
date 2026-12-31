using System.Reflection;
using System.Runtime.CompilerServices;
using TedToolkit.Raii;

internal static partial class Checks
{
    private static void CheckLayout()
    {
        static long Size(Type type)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 8192; i++) GC.SuppressFinalize(RuntimeHelpers.GetUninitializedObject(type));
            return (GC.GetAllocatedBytesForCurrentThread() - before) / 8192;
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        foreach (var type in new[] { typeof(RaiiTracker), typeof(D3Tracker), typeof(D4Tracker) })
        {
            var entries = type.GetField("_entries", flags)!.FieldType;
            long t = Size(type), e = Size(entries);
            Require(t == (IntPtr.Size == 8 ? 40 : 24) && e == 4 * IntPtr.Size, "layout changed");
            Console.WriteLine($"{type.Name} tracker={t} owner={e} entry={Unsafe.SizeOf<RaiiGuardEntry>()}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Orphan(AsyncRaiiGuard owner)
    {
        var g = RaiiGuard.Defer(static () => { });
        if (owner is D3Tracker a) a.TrackRange(g);
        else ((D4Tracker)owner).TrackRange(g);
        return new WeakReference(g);
    }

    private static void CheckDirect(Choice policy, bool finalizer)
    {
        var owner = Children.Owner(policy, finalizer);
        var weak = Orphan(owner);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Require(!weak.IsAlive, "range rooted a guard");
        List<int> order = [];
        using var a = RaiiGuard.Defer(() => order.Add(1));
        var b = AsyncRaiiGuard.Defer(async () => { await Task.Yield(); order.Add(2); });
        using var c = RaiiGuard.Defer(() => order.Add(3));
        using var skipped = RaiiGuard.Defer(static () => { });
        skipped.Dispose();
        var input = new IRaiiGuard[4096];
        Array.Fill(input, a);
        void Register()
        {
            if (owner is D3Tracker t) t.TrackRange(b, c);
            else ((D4Tracker)owner).TrackRange(b, c);
        }
        if (owner is D3Tracker d3)
        {
            d3.TrackRange(input);
            d3.TrackRange([]);
            d3.TrackRange();
            d3.TrackRange(d3, skipped);
        }
        else
        {
            var d4 = (D4Tracker)owner;
            d4.TrackRange(input);
            d4.TrackRange([]);
            d4.TrackRange();
            d4.TrackRange(d4, skipped);
            try { d4.TrackRange(new Invalid()); throw new Exception("invalid guard accepted"); }
            catch (ArgumentException) { }
        }
        Register();
        owner.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Require(order.SequenceEqual([3,2,1]), "mixed LIFO");
        try { Register(); throw new Exception("late call accepted"); }
        catch (ObjectDisposedException) { }
        GC.KeepAlive(input);
        const BindingFlags f = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = owner.GetType().GetField("_entries", f)!.FieldType;
        var cached = type.GetField("_cache", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
        // Asynchronous release may return the primary array on a different thread.
        if (cached != null)
        {
            Require(((Array)type.GetField("_handles", f)!.GetValue(cached)!).Length <= 32, "primary grew");
            Require(((Array)type.GetField("_overflow", f)!.GetValue(cached)!).Length == 0, "tail retained");
        }
    }

    private sealed class Invalid : IRaiiGuard { public bool IsDisposed => false; }
}
