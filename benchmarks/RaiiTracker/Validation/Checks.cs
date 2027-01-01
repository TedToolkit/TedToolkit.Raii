using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using TedToolkit.Raii;

internal static class Checks
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private sealed class Invalid : IRaiiGuard { public bool IsDisposed => throw new Exception("Read invalid getter"); }
    private sealed class Special : RaiiGuard, IRaiiGuard
    {
        public int Reads;
        public Action? OnRead;
        bool IRaiiGuard.IsDisposed { get { Reads++; OnRead?.Invoke(); return true; } }
        protected override void Exit() { }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Orphan(AsyncRaiiGuard owner)
    {
        var child=RaiiGuard.Defer(static ()=>{});
        Require(Calls.Try(owner,[child,child],out int n) && n==2,"orphan");
        return new WeakReference(child);
    }
    internal static void Run()
    {
        using var timeout=new Timer(_=>Environment.FailFast("Deadlock"),null,180000,Timeout.Infinite);
        foreach(var p in Enum.GetValues<Policy>().Where(x=>x!=Policy.C))
        {
#if !NATIVE
            ReflectionChecks.Validate(p);
#endif
            foreach(bool enabled in new[]{false,true})
            {
                var owner=Calls.Owner(p,enabled);
                var weak=Orphan(owner);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                Require(!weak.IsAlive,"strong reference");
                using var special=new Special();
                using var skip=RaiiGuard.Defer(static ()=>{});
                skip.Dispose();
                Require(Calls.Try(owner,[owner,skip,special,special],out int seen) && seen==4 && special.Reads==2,"interface dispatch");
                var trace=new List<int>();
                using var a=RaiiGuard.Defer(()=>trace.Add(1));
                var b=AsyncRaiiGuard.Defer(()=>{trace.Add(2);return default;});
                using var c=RaiiGuard.Defer(()=>trace.Add(3));
                var values=new IRaiiGuard[35];
                Array.Fill(values,a);
                values[31]=b;
                values[32]=new Invalid();
                values[33]=c;
                int count=-1;
                try { Calls.Try(owner,values,out count); throw new Exception("accepted invalid"); }
                catch(ArgumentException ex) when(ex.GetType()==typeof(ArgumentException) && ex.ParamName=="guards" && count==32) { }
                values[32]=null!;
                try { Calls.Try(owner,values,out count); throw new Exception("accepted null"); }
                catch(ArgumentNullException ex) when(ex.ParamName=="guards" && count==32) { }
                owner.DisposeAsync().GetAwaiter().GetResult();
                Require(trace.SequenceEqual([2,1]) && !c.IsDisposed && special.Reads==2,"wrong prefix");
                Require(!Calls.Try(owner,[special,null!],out count) && count==0 && special.Reads==2,"state order");
                Require(Calls.Try(owner,[],out count) && count==0,"empty");
                try { Calls.Try(owner,[new Invalid()],out count);throw new Exception("validation after disposal"); }
                catch(ArgumentException ex) when(ex.ParamName=="guards" && count==0) { }

                // The collection can be modified by a user getter. Validate each newly loaded item.
                var modified=Calls.Owner(p,enabled);
                IRaiiGuard[] input=[c,special,c];
                special.OnRead=()=>{input[0]=input[2]=new Invalid();};
                try { Calls.Try(modified,input,out count);throw new Exception("Stale type witness"); }
                catch(ArgumentException ex) when(ex.ParamName=="guards" && count==2) { }
                modified.DisposeAsync().GetAwaiter().GetResult();
                int attempts=0;
                using var retry=RaiiGuard.Defer(()=>{if(++attempts==1) throw new FormatException();});
                var fail=Calls.Owner(p,enabled);
                Require(Calls.Try(fail,[retry,retry],out count) && count==2,"duplicate");
                try { fail.DisposeAsync().GetAwaiter().GetResult();throw new Exception("lost failure"); }
                catch(FormatException) { }
                fail.DisposeAsync().GetAwaiter().GetResult();
                Require(attempts==2 && retry.IsDisposed,"retry");
                foreach(int n in new[]{31,32,33,129,4096})
                {
                    var items=new Data("Array",n);
                    items.Prepare();
                    var t=Calls.Owner(p,enabled);
                    Require(Calls.Try(t,items.Items,out count) && count==n,"overflow");
                    t.DisposeAsync().GetAwaiter().GetResult();
                    items.Verify();
                }
                Race(p,enabled);
                Console.WriteLine($"PASS {p} finalizer={enabled} races=12");
            }
        }
    }
    private static void Race(Policy p,bool enabled)
    {
        for(int round=0;round<12;round++)
        {
            var owner=Calls.Owner(p,enabled);
            const int n=129;
            var trace=new List<int>();
            var items=Enumerable.Range(0,4*n).Select(i=>RaiiGuard.Defer(i,id=>trace.Add(id))).ToArray();
            int[] counts=new int[4];
            using var start=new ManualResetEventSlim();
            var tasks=Enumerable.Range(0,4).Select(i=>Task.Run(()=>
            {
                start.Wait();
                Require(Calls.Try(owner,new ReadOnlySpan<IRaiiGuard>(items,i*n,n),out counts[i])==(counts[i]==n),"race result");
            })).ToArray();
            start.Set();
            if(round%3!=0)
            {
                Thread.SpinWait(80*round);
                owner.DisposeAsync().GetAwaiter().GetResult();
            }
            Task.WaitAll(tasks);
            owner.DisposeAsync().GetAwaiter().GetResult();
            for(int i=0;i<4;i++)
                Require(trace.Where(id=>id/n==i).SequenceEqual(Enumerable.Range(i*n,counts[i]).Reverse()),"race order");
            for(int i=0;i<items.Length;i++)
            {
                Require(items[i].IsDisposed==(i%n<counts[i/n]),"race prefix");
                items[i].Dispose();
            }
        }
    }
}
