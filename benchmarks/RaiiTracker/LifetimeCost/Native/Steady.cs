using System.Diagnostics;
using TedToolkit.Raii;
using static System.Diagnostics.Stopwatch;

internal static partial class Program
{
#if !FIRST_ITEM
    static void Warm(string dir)
    {
        using var file = File.CreateText(Path.Combine(dir,"warm.csv"));
        file.WriteLine("input,policy,round,ns,bytes");
        var ids = new[]{Policy.Before,Policy.Package};
        var ops = ids.Select(p => Dispatch.Select(p,Api.Track)).ToArray();
        foreach(string name in Cases.Hot)
        {
            var input = new Cases.Input(name);
            var x = input.Create();
            for(int round = -8; round < 32; round++)
            for(int j = 0; j < 2; j++)
            {
                int k = j ^ (round & 1);
                long elapsed = 0, bytes = 0;
                const int reps = 128;
                for (int r = 0; r < reps; r++)
                {
                    var t = Calls.Owner(ids[k],true);
                    input.Fill(x);
                    long allocation = GC.GetAllocatedBytesForCurrentThread();
                    long start = GetTimestamp();
                    ops[k](t,x.Items);
                    elapsed += GetTimestamp() - start;
                    bytes += GC.GetAllocatedBytesForCurrentThread() - allocation;
                    t.DisposeAsync().GetAwaiter().GetResult();
                    x.Verify();
                }
                if(round >= 0) file.WriteLine($"{name},{ids[k]},{round},{elapsed*Ns/reps:F4},{bytes/(double)reps:F4}");
            }
        }
    }

#endif
    static void Memory(string dir, Subject s)
    {
        using var proc = Process.GetCurrentProcess();
        var op = Dispatch.Select(Enum.Parse<Policy>(s.Id),Api.Track);
        var x = new Data("Plain",32);
        var guards = new RaiiGuard[4096];
        for(int i = 0; i < 4096; i++)
        {
            x.Prepare();
            var t = s.Create();
            op(t,x.Items);
            t.DisposeAsync().GetAwaiter().GetResult();
            if(i % 128 != 0) continue;
            for(int k = 0; k < guards.Length; k++) guards[k] = new Plain();
            t = s.Create();
            s.Add(t,guards,0,guards.Length);
            t.DisposeAsync().GetAwaiter().GetResult();
        }
        GC.KeepAlive(guards);
        const int N = 4096;
        var owners = new AsyncRaiiGuard[N];
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < N; i++) owners[i] = s.Create();
        double size = (GC.GetAllocatedBytesForCurrentThread() - start)/(double)N;
        foreach (var t in owners) t.DisposeAsync().GetAwaiter().GetResult();
        Array.Clear(owners);
        Array.Clear(guards);
        Drain();
        Thread.Sleep(100);
        proc.Refresh();
        File.WriteAllText(Path.Combine(dir,"memory.csv"),$"{s.Id},{size},{GC.GetTotalMemory(false)},{proc.WorkingSet64},{proc.PrivateMemorySize64}");
    }
}
