using TedToolkit.Raii;
using static System.Diagnostics.Stopwatch;

internal static partial class Program
{
    static readonly int[] Counts = [1,2,4,8,16,32,33,64,128,4096];
    sealed class Sample(Subject subject, string shape, int n, int prefix)
    {
        readonly Entry register = Dispatch.Select(Enum.Parse<Policy>(subject.Id),Api.Count);
        readonly IRaiiGuard[] items = new IRaiiGuard[n];
        readonly IRaiiGuard[] head = new IRaiiGuard[prefix];
        readonly Data data = new(shape,n);
        readonly Cases.Input input = new(shape);

        void Prepare()
        {
            if (prefix!=0) head[0]=RaiiGuard.Defer(static()=>{});
            if (shape is "DeepPair" or "P16x32" or "Period3" or "ABThenPair")
            {
                input.Fill(data);
                data.Items.CopyTo(items,0);
                return;
            }
            for(int i=0;i<n;i++)
                items[i]=shape switch {
                    "Sync"=>RaiiGuard.Defer(static()=>{}),
                    "Async"=>AsyncRaiiGuard.Defer(static()=>default),
                    "State"=>RaiiGuard.Defer(i,static _=>{}),
                    "From"=>RaiiGuard.From(new MemoryStream()),
                    _=>(i+prefix)%2==0?RaiiGuard.Defer(static()=>{}):AsyncRaiiGuard.Defer(static()=>default)
                };
        }

        public (double ns,double bytes) Run(int reps)
        {
            long sum=0,allocated=0;
            for(int i=0;i<reps;i++)
            {
                Prepare();
                var owner=subject.Create();
                if(prefix!=0 && register(owner,head)!=prefix) throw new Exception("Prefix");
                long a=GC.GetAllocatedBytesForCurrentThread();
                long start=GetTimestamp();
                int done=register(owner,items);
                sum+=GetTimestamp()-start;
                allocated+=GC.GetAllocatedBytesForCurrentThread()-a;
                owner.DisposeAsync().GetAwaiter().GetResult();
                if(done!=n || (prefix!=0&&!head[0].IsDisposed)) throw new Exception("Progress");
                foreach(var g in items) if(!g.IsDisposed) throw new Exception("Lifetime");
            }
            return (sum*Ns/reps,allocated/(double)reps);
        }
    }

    static void Split(string dir,Subject[] subjects,int rounds)
    {
        subjects=subjects.Where(s=>s.Id!="Development").ToArray();
        using var file=File.CreateText(Path.Combine(dir,"split.csv"));
        file.WriteLine("shape,n,prefix,id,round,ns,bytes");
        // Populate all 32 slots before the first single-element measurement.
        foreach(var s in subjects) new Sample(s,"Plain",32,0).Run(32);
        var cases = new List<(string shape,int n,int prefix)>{
            ("Sync",1,0),("Async",1,0),("Async",1,1),("Plain",31,1),
            ("Sync",32,0),("Async",32,0),("State",32,0),("From",32,0)
        };
        if(rounds>12)
        {
            foreach(int n in Counts) cases.Add(("Plain",n,0));
            foreach(string name in new[]{"DeepPair","P16x32","Period3","ABThenPair"}) cases.Add((name,32,0));
        }
        foreach(var (shape,n,prefix) in cases)
        {
            var runs=subjects.ToDictionary(s=>s.Id,s=>new Sample(s,shape,n,prefix));
            int reps=Math.Min(n<=2?256:96,Math.Max(2,4096/n));
            for(int round=-3;round<rounds;round++)
            foreach(var s in Order(subjects,round))
            {
                var sample=runs[s.Id].Run(reps);
                if(round>=0) file.WriteLine($"{shape},{n},{prefix},{s.Id},{round},{sample.ns:F4},{sample.bytes:F4}");
            }
        }
    }

    static void Solo(string dir,Subject s)
    {
        // No other tracker implementation is linked into these executables.
        Split(dir,[s],32);
        using var file=File.CreateText(Path.Combine(dir,"solo.csv"));
        file.WriteLine("shape,path,round,ns,bytes");
        foreach(string shape in Cases.Hot)
        {
            var run=new PathPair(s,shape);
            for(int r=-6;r<32;r++)
            {
                var warm=run.Warm(128);
                var cold=run.Cold();
                if(r<0) continue;
                file.WriteLine($"{shape},warm,{r},{warm.ns:F4},{warm.bytes:F4}");
                file.WriteLine($"{shape},cold,{r},{cold.ns:F4},{cold.bytes:F4}");
            }
        }
    }
}
