using TedToolkit.Raii;

// Miss-side getters run user code. Reject a later invalid item at its exact
// position, even when that position straddles a fallback window or monitor.
internal static class Boundaries
{
    private sealed class Observer : RaiiGuard, IRaiiGuard
    {
        internal int Reads;
        bool IRaiiGuard.IsDisposed { get { Reads++; return true; } }
        protected override void Exit() { }
    }
    private sealed class Fake : IRaiiGuard { public bool IsDisposed=>throw new Exception("Fake getter"); }

    internal static void Run()
    {
        foreach(var p in Enum.GetValues<Policy>().Where(v=>v!=Policy.C))
        {
            int tests=0;
            foreach(int index in new[]{0,1,2,3,4,5,7,8,9,15,16,17,30,31,32,33,63,64,65})
            foreach(bool invalid in new[]{true,false})
            foreach(int stride in new[]{1,2,5,128})
            {
                var owner=Calls.Owner(p,false);
                using var witness=new Observer();
                var log=new List<int>();
                var items=new IRaiiGuard[index+2];
                var expected=new List<int>();
                for(int i=0;i<items.Length;i++)
                {
                    int id=i;
                    if(i<index && (i+1)%stride==0) items[i]=witness;
                    else
                    {
                        items[i]=RaiiGuard.Defer(()=>log.Add(id));
                        if(i<index) expected.Add(id);
                    }
                }
                ((RaiiGuard)items[index]).Dispose();
                log.Clear();
                items[index]=invalid ? new Fake() : null!;
                int count=-1;
                try { Calls.Try(owner,items,out count);throw new Exception("Invalid accepted"); }
                catch(ArgumentException ex) when(ex.ParamName=="guards" &&
                    ex.GetType()==(invalid?typeof(ArgumentException):typeof(ArgumentNullException))) { }
                owner.DisposeAsync().GetAwaiter().GetResult();
                expected.Reverse();
                if(count!=index || witness.Reads!=index/stride || !log.SequenceEqual(expected) || items[^1].IsDisposed)
                    throw new Exception($"Boundary {p} {index} {stride}");
                ((RaiiGuard)items[^1]).Dispose();
                tests++;
            }
            Console.WriteLine($"Boundaries {p} passed={tests}");
        }
    }
}
