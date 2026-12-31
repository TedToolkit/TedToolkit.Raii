using System.Diagnostics;
using TedToolkit.Raii;

public enum Api { Track, Discard, Count, Partial }
internal delegate int Entry(AsyncRaiiGuard owner, IRaiiGuard[] data);

internal static class ApiGrid
{
    // Disposing under a reentrant getter is observable. The triggering item counts
    // as accepted, and the next supported guard must see the disposed state.
    private sealed class Stop(AsyncRaiiGuard owner) : RaiiGuard(false), IRaiiGuard
    {
        public int Reads;
        bool IRaiiGuard.IsDisposed
        {
            get { Reads++; owner.DisposeAsync().GetAwaiter().GetResult(); return true; }
        }
        protected override void Exit() {}
    }
    internal static void Prepare(AsyncRaiiGuard owner, Data data, Api api)
    {
        if(api!=Api.Partial)return;
        Dispose(data.Items[15]);
        data.Items[15]=new Stop(owner);
    }
    private static void Dispose(IRaiiGuard guard)
    {
        if(guard is IAsyncDisposable a)a.DisposeAsync().GetAwaiter().GetResult();
        else ((IDisposable)guard).Dispose();
    }
    internal static void Finish(AsyncRaiiGuard owner, Data data, Api api,int result)
    {
        if(result!=(api==Api.Partial?16:32))throw new Exception($"Progress {api} {result}");
        Dispose(owner);
        if(api==Api.Partial)
        {
            var stop=(Stop)data.Items[15];
            if(stop.Reads!=1)throw new Exception("Reentered getter");
            stop.Dispose();
            for(int i=16;i<32;i++){
                if(data.Items[i].IsDisposed)throw new Exception("Suffix registered");
                Dispose(data.Items[i]);
            }
            for(int i=0;i<15;i++)if(!data.Items[i].IsDisposed)throw new Exception("Lost prefix");
        }
        else data.Verify();
    }
#if SPECIALIZATION
    private static readonly string[] actual=Cases.Actual;
#else
    private static readonly string[] actual=["Plain","DeepPair","P16x1","P16x32","Period3","Period16","Rotate31","ABThenPair","Recover4","Recover16","Cross12","Burst8"];
#endif
    internal static void Run(string dir,string warm,bool reverse)
    {
        var ids=Cases.Ids.ToArray();
        var apis=Enum.GetValues<Api>();
        var inputs=actual.ToArray();
        if(reverse){Array.Reverse(ids);Array.Reverse(inputs);Array.Reverse(apis);}
        using var output=File.CreateText(Path.Combine(dir,$"grid-{warm}-{(reverse?1:0)}.csv"));
        output.WriteLine("api,input,policy,round,ns");
        for(int pass=0;pass<4;pass++)
        {
            var shape=warm=="Mixed"?new[]{"DeepPair","P16x32","Plain","Period3"}[pass]:warm;
            foreach(var api in apis)Measure(api,shape,0,96);
            Thread.Sleep(85);
        }
        foreach(var shape in inputs)
        foreach(var api in apis)Measure(api,shape,10,24);

        void Measure(Api api,string shape,int rounds,int reps)
        {
            var ops=ids.Select(id=>Dispatch.Select(id,api)).ToArray();
            var input=new Cases.Input(shape);
            var data=input.Create();
            for(int r=-1;r<rounds;r++)
            for(int j=0;j<ids.Length;j++)
            {
                int k=(j+7*(r+1))%ids.Length;
                var call=ops[k];
                long ticks=0;
                for(int i=0;i<reps;i++)
                {
                    var owner=Calls.Owner(ids[k],true);
                    input.Fill(data);
                    Prepare(owner,data,api);
                    long start=Stopwatch.GetTimestamp();
                    int n=call(owner,data.Items);
                    ticks+=Stopwatch.GetTimestamp()-start;
                    Finish(owner,data,api,n);
                }
                if(r>=0)output.WriteLine($"{api},{shape},{ids[k]},{r},{ticks*1e9/Stopwatch.Frequency/reps:F4}");
            }
        }
    }
}
