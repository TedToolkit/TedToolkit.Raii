using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class Study
{
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern UIntPtr SetThreadAffinityMask(IntPtr thread,UIntPtr mask);

    internal static void Run(string dir,string warm)
    {
        if(OperatingSystem.IsWindows() && Environment.ProcessorCount>4 &&
            SetThreadAffinityMask(GetCurrentThread(),(UIntPtr)16)==0) throw new Exception("Affinity");
        var policies=Enum.GetValues<Policy>();
        var train=warm switch
        {
            "hit"=>new Pattern("Plain","All",32),
            "miss"=>new Pattern("Custom","None",0),
            _=>new Pattern("State","Random1",16)
        };
        using var output=File.CreateText(Path.Combine(dir,"Pairs.csv"));
        output.WriteLine("case,policy,round,ns,bytes,cycle");
        var start=new Data(train.Shape,train.N);
        // Promote the measured cores through both the initial and instrumented tiers.
        var training=train.Schedule();
        for(int pass=0;pass<5;pass++)
        {
            foreach(var p in policies)
                Sample(train,training,start,start.Select(p),p,-1,1536,output);
            Thread.Sleep(65);
        }
        using var masks=File.CreateText(Path.Combine(dir,"Masks.csv"));
        masks.WriteLine("case,family,order,hits,n,shape,mask");
        // The same case order in all warmup processes isolates initial training.
        foreach(var input in Pattern.Matrix())
        {
            var mask=input.Schedule();
            masks.WriteLine($"{input.Name},{input.Family},{input.Order},{input.Hits},{input.N},{input.Shape},{string.Concat(mask.Select(x=>x?'1':'0'))}");
            var items=new Data(input.Shape,input.N);
            var calls=policies.Select(items.Select).ToArray();
            int repeat=Math.Max(1,512/input.N);
            if(items.Direct)
            {
                // Each overload stub has its own tier counter.
                for(int pass=0;pass<3;pass++)
                {
                    for(int i=0;i<policies.Length;i++)
                        Sample(input,mask,items,calls[i],policies[i],-1,512,output);
                    Thread.Sleep(20);
                }
            }
            // Spread nine rotations across the candidate list.
            for(int round=-3;round<9;round++)
            for(int i=0;i<policies.Length;i++)
            {
                int k=(i+5*round+policies.Length)%policies.Length;
                Sample(input,mask,items,calls[k],policies[k],round,repeat,output);
            }
        }
    }

    private static void Sample(Pattern pattern,bool[] mask,Data items,Register call,Policy p,int round,int repeat,StreamWriter output)
    {
        long ticks=0,bytes=0,outer=Stopwatch.GetTimestamp();
        for(int i=0;i<repeat;i++)
        {
            var owner=Calls.Owner(p,true);
            items.Fill(pattern,mask,!items.Direct && p==Policy.C);
            long b=GC.GetAllocatedBytesForCurrentThread();
            long t=Stopwatch.GetTimestamp();
            call(owner,items);
            ticks+=Stopwatch.GetTimestamp()-t;
            bytes+=GC.GetAllocatedBytesForCurrentThread()-b;
            owner.DisposeAsync().GetAwaiter().GetResult();
            items.Verify();
        }
        long cycle=Stopwatch.GetTimestamp()-outer;
        double scale=1e9/Stopwatch.Frequency/(pattern.N*repeat);
        if(round>=0) output.WriteLine($"{pattern.Name},{p},{round},{ticks*scale:F6},{bytes/(double)(repeat*pattern.N):F6},{cycle*scale:F6}");
    }
}
