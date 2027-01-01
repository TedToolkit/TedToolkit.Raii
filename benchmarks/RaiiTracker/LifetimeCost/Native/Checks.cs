using TedToolkit.Raii;

internal static partial class Program
{
    sealed class Retry : RaiiGuard, IRaiiGuard
    {
        public bool Fail;
        public int Reads;
        bool IRaiiGuard.IsDisposed
        {
            get
            {
                Reads++;
                return Fail ? throw new FormatException() : IsDisposed;
            }
        }
        protected override void Exit() { }
    }

    static void Check()
    {
        foreach (var id in Cases.Ids)
        {
            var append = Dispatch.Select(id, Api.Count);
            foreach (int n in Sizes)
            {
                var owner = Calls.Owner(id,true);
                var children = new IRaiiGuard[n];
                int next = n;
                for (int i = 0; i < n; i++)
                {
                    void Verify(int index) { if (--next != index) throw new Exception(id.ToString()); }
                    children[i] = i % 2 == 0 ? RaiiGuard.Defer(i, Verify) :
                        AsyncRaiiGuard.Defer(i, j => { Verify(j); return default; });
                }
                if (append(owner, children) != n) throw new Exception("Count");
                owner.DisposeAsync().GetAwaiter().GetResult();
                if (next != 0) throw new Exception("Order");
                GC.KeepAlive(children);
            }
            var trigger = new Retry();
            var t = Calls.Owner(id,false);
            var source = Enumerable.Range(0, 128).Select(i => (IRaiiGuard)new Plain()).ToArray();
            source[33] = source[125] = trigger;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            source[127] = AsyncRaiiGuard.Defer(() => new ValueTask(gate.Task));
            append(t, source);
            trigger.Fail = true;
            int reads = trigger.Reads;
            var pending = t.DisposeAsync();
            if (pending.IsCompleted) throw new Exception("No suspension");
            gate.SetResult();
            try { pending.AsTask().GetAwaiter().GetResult(); throw new Exception("Expected getter failure"); }
            catch (FormatException) { }
            if (trigger.Reads != reads + 1 || source.Any(g => g != trigger && !g.IsDisposed)) throw new Exception("Retry");
            trigger.Fail = false;
            append(t, source);
            t.DisposeAsync().GetAwaiter().GetResult();
            if (!trigger.IsDisposed) throw new Exception("Missing retry");
            var partial = new Registration("Partial_P16x4",id.ToString());
            partial.Block();
            GC.KeepAlive(source);
            Console.WriteLine($"{id} ok");
        }
    }
}
