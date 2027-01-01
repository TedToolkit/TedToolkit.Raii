using System.Diagnostics;
using System.Runtime.CompilerServices;
using TedToolkit.Raii;

internal static partial class Checks
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run(string folder)
    {
        using var timeout = new Timer(_ => Environment.FailFast("Batch deadlock"), null, 120000, Timeout.Infinite);
        Require(Unsafe.SizeOf<RaiiGuardEntry>() == IntPtr.Size, "entry grew");
        using var file = new StreamWriter(Path.Combine(folder, "Wait.csv"));
        file.WriteLine("policy,entries,finalizer,round,processed,us");
        Bindings.Verify(folder);
        CheckLayout();
        foreach (bool finalizer in new[] { true, false })
        foreach (var policy in new[] { Choice.D3, Choice.D4 })
        foreach (bool useEntries in new[] { true, false })
        {
            CheckDirect(policy, finalizer);
            bool Add(AsyncRaiiGuard t, IRaiiGuard[] guards, RaiiGuardEntry[] entries, out int n)
            {
                if (t is D3Tracker d3)
                    return useEntries ? d3.TryTrackRange(out n, entries) : d3.TryTrackRange(guards, out n);
                var d4 = (D4Tracker)t;
                return useEntries ? d4.TryTrackRange(out n, entries) : d4.TryTrackRange(guards, out n);
            }
            var tracker = Children.Owner(policy, finalizer);
            using var first = RaiiGuard.Defer(static () => { });
            using var last = RaiiGuard.Defer(static () => { });
            try
            {
                Add(tracker, [first, null!, last], [first, default, last], out _);
                throw new Exception("Invalid item accepted");
            }
            catch (ArgumentNullException) { }
            tracker.DisposeAsync().GetAwaiter().GetResult();
            Require(first.IsDisposed && !last.IsDisposed, "invalid prefix");
            Require(Add(tracker, [], [], out int count) && count == 0, "empty");
            Require(!Add(tracker, [last], [last], out count) && count == 0, "late registration");

            int tries = 0;
            tracker = Children.Owner(policy, finalizer);
            using var fail = RaiiGuard.Defer(() => { if (++tries == 1) throw new FormatException(); });
            using var enter = new Intercept();
            enter.Read = () => { enter.Read = null; Require(Add(tracker, [last], [last], out _), "nested registration"); };
            using var bad = new Intercept { Read = () => throw new ApplicationException() };
            try
            {
                Add(tracker, [enter, fail, fail, bad], [enter, fail, fail, bad], out _);
                throw new Exception("getter did not throw");
            }
            catch (ApplicationException) { }
            try { tracker.DisposeAsync().GetAwaiter().GetResult(); throw new Exception("missing failure"); }
            catch (FormatException) { }
            Require(last.IsDisposed && enter.IsDisposed && !bad.IsDisposed && tries == 1, "reentry or retry");
            Require(Add(tracker, [tracker, last], [tracker, last], out count) && count == 2, "self or disposed");
            tracker.DisposeAsync().GetAwaiter().GetResult();
            Require(tries == 2, "retry lost");

            // Block inside the first getter. Wait until the disposer publishes its state
            // and blocks on the monitor before allowing that accepted item to finish.
            for (int round = 0; round < 12; round++)
            {
                tracker = Children.Owner(policy, finalizer);
                using var ready = new ManualResetEventSlim();
                using var release = new ManualResetEventSlim();
                using var blocker = new Intercept { Read = () => { ready.Set(); release.Wait(); } };
                var data = new Children(4096); data.Prepare(Shape.Mixed);
                data.Sync[0].Dispose();
                data.Guards[0] = blocker;
                var buffer = data.Guards.Select(g => g is RaiiGuard s ? (RaiiGuardEntry)s : (AsyncRaiiGuard)g).ToArray();
                int prefix = -1;
                var writer = new Thread(() => Require(!Add(tracker, data.Guards, buffer, out prefix), "no rejection"));
                var disposer = new Thread(() => tracker.DisposeAsync().GetAwaiter().GetResult());
                writer.Start();
                Require(ready.Wait(5000), "getter timeout");
                disposer.Start();
                bool blocked = SpinWait.SpinUntil(() => (disposer.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0, 5000);
                long start = Stopwatch.GetTimestamp();
                release.Set();
                writer.Join();
                disposer.Join();
                double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                Require(blocked && prefix == 1 && blocker.IsDisposed && !data.Guards[1].IsDisposed, "disposal fence");
                file.WriteLine($"{policy},{useEntries},{finalizer},{round},{prefix},{us:F2}");
                foreach (var child in data.Guards.Skip(1))
                    if (child is RaiiGuard sync) sync.Dispose();
                    else ((AsyncRaiiGuard)child).DisposeAsync().GetAwaiter().GetResult();
            }

            for (int round = 0; round < 32; round++)
            {
                var owner = Children.Owner(policy, finalizer);
                const int n = 257;
                var trace = new List<int>();
                var items = Enumerable.Range(0, n * 4).Select(id => RaiiGuard.Defer(id, x => trace.Add(x))).ToArray();
                var accepted = new int[4];
                using var start = new ManualResetEventSlim();
                var tasks = Enumerable.Range(0, 4).Select(id => Task.Run(() =>
                {
                    var part = items.Skip(id * n).Take(n).ToArray();
                    var entries = part.Select(x => (RaiiGuardEntry)x).ToArray();
                    start.Wait();
                    bool ok = Add(owner, part, entries, out accepted[id]);
                    Require(ok == (accepted[id] == n), "wrong result");
                })).ToArray();
                start.Set();
                if (round % 3 != 0)
                {
                    Thread.SpinWait(round * 13);
                    owner.DisposeAsync().GetAwaiter().GetResult();
                }
                Task.WaitAll(tasks);
                owner.DisposeAsync().GetAwaiter().GetResult();
                for (int id = 0; id < 4; id++)
                    Require(trace.Where(x => x / n == id).SequenceEqual(
                        Enumerable.Range(id * n, accepted[id]).Reverse()), "writer LIFO or missing release");
                for (int i = 0; i < items.Length; i++)
                {
                    Require(items[i].IsDisposed == (i % n < accepted[i / n]), "prefix mismatch");
                    items[i].Dispose();
                }
            }
            Console.WriteLine($"{policy} entries={useEntries} finalizer={finalizer} prefix=12/12 races=32/32 passed");
        }
    }

    private sealed class Intercept : RaiiGuard, IRaiiGuard
    {
        internal Action? Read { get; set; }
        bool IRaiiGuard.IsDisposed { get { Read?.Invoke(); return IsDisposed; } }
        protected override void Exit() { }
    }
}
