using TedToolkit.Raii;
using static System.Diagnostics.Stopwatch;

internal static partial class Program
{
    sealed class PathPair(Subject subject, string shape)
    {
        readonly Cases.Input input = new(shape);
        readonly Data data = new(shape,32);
        readonly Entry call = Dispatch.Select(Enum.Parse<Policy>(subject.Id),Api.Track);
        readonly Registration block = new("Track_"+shape,subject.Id);

        public (double ns, double bytes) Warm(int count)
        {
            long ticks = 0, allocated = 0;
            for(int i=0; i<count; i++)
            {
                input.Fill(data);
                var owner = subject.Create();
                long alloc = GC.GetAllocatedBytesForCurrentThread();
                long start = GetTimestamp();
                call(owner,data.Items);
                ticks += GetTimestamp()-start;
                allocated += GC.GetAllocatedBytesForCurrentThread()-alloc;
                owner.DisposeAsync().GetAwaiter().GetResult();
                data.Verify();
            }
            return (ticks*Ns/count, allocated/(double)count);
        }

        public (double ns,double bytes) Cold()
        {
            var sample = block.Block();
            return (sample.Ticks*Ns/Registration.N, sample.Bytes/(double)Registration.N);
        }
    }

    static void Train(Subject[] subjects)
    {
        subjects = subjects.Where(s=>s.Id!="Development").ToArray();
        var paths = (from s in subjects from shape in new[]{"Plain","P16x32","DeepPair","Period3"}
                     select new PathPair(s,shape)).ToArray();
        for(int pass=0;pass<6;pass++)
        {
            foreach(var path in paths) path.Warm(96);
            foreach(var s in subjects)
            {
                var items = new RaiiGuard[128];
                for(int j=0;j<items.Length;j++) items[j]=new Plain();
                var t = s.Create();
                s.Add(t,items,0,items.Length);
                t.DisposeAsync().GetAwaiter().GetResult();
                GC.KeepAlive(items);
            }
            Thread.Sleep(80);
        }
    }

    static void Matrix(string dir, Subject[] subjects, int rounds)
    {
        subjects=subjects.Where(s=>s.Id!="Development").ToArray();
        using var file = File.CreateText(Path.Combine(dir,"matrix.csv"));
        file.WriteLine("shape,path,id,round,ns,bytes");
        Train(subjects);
        foreach(string shape in Cases.Hot)
        {
            var runs = subjects.ToDictionary(s=>s.Id,s=>new PathPair(s,shape));
            for(int round=-3;round<rounds;round++)
            foreach(var s in Order(subjects,round))
            {
                var path = runs[s.Id];
                // Each block ends with a fully populated primary in TLS.
                var cold = path.Cold();
                var hot = path.Warm(rounds>12 ? 128 : 64);
                if(round < 0) continue;
                file.WriteLine($"{shape},warm,{s.Id},{round},{hot.ns:F4},{hot.bytes:F4}");
                file.WriteLine($"{shape},cold,{s.Id},{round},{cold.ns:F4},{cold.bytes:F4}");
            }
        }
    }
}
