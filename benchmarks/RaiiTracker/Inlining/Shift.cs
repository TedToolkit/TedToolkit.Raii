using System.Diagnostics;
using System.Runtime.InteropServices;

// One process per training distribution. A repeat reverses policy and target order.
// For every input time the public array call on a fresh tracker with warm storage.
internal static class Shift
{
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern UIntPtr SetThreadAffinityMask(IntPtr thread,UIntPtr mask);
    // Warmup rounds are negative and can shift by more than a full rotation in small studies.
    internal static int Rotate(int offset,int count)
    {
        int index=offset%count;
        return index<0?index+count:index;
    }
    internal static void Pin()
    {
        int cpu=int.Parse(Environment.GetEnvironmentVariable("RAII_CPU") ?? "4");
        if(OperatingSystem.IsWindows() && Environment.ProcessorCount>cpu &&
           SetThreadAffinityMask(GetCurrentThread(),(UIntPtr)(1UL<<cpu))==0) throw new Exception("Affinity");
        Console.WriteLine($"Timing CPU {cpu}");
    }
    internal static readonly string[] Targets=["Plain","State","From","Custom","Equal","Poly","Blend","Erased","Long","Alternate"];
    internal static Pattern Input(string name) => name switch
    {
        "Plain"=>new("Plain","All",32),
        "Blend"=>new("State","Random1",16),
        "Alternate"=>new("Custom","Even",16),
        _=>new(name,"None",0)
    };
    internal static void Run(string dir,string train,bool reverse)
    {
        Pin();
        var ids=Enum.GetValues<Policy>().Where(p=>p!=Policy.C).ToArray();
        if(reverse) Array.Reverse(ids);
        var data=new Data("Array",32);
        var calls=ids.Select(data.Select).ToArray();
        var warm=Input(train);
        var start=warm.Schedule();
        using var output=File.CreateText(Path.Combine(dir,"Shift.csv"));
        output.WriteLine("train,input,policy,round,ns,bytes");
        for(int pass=0;pass<5;pass++)
        {
            for(int i=0;i<ids.Length;i++) Sample(i,warm,start,-1,448);
            Thread.Sleep(70);
        }
        var inputs=(reverse?Enumerable.Reverse(Targets):Targets).Select(Input).ToArray();
        var masks=inputs.Select(x=>x.Schedule()).ToArray();
        for(int round=-2;round<13;round++)
        for(int j=0;j<inputs.Length;j++)
        {
            int k=Rotate(j+round,inputs.Length);
            for(int i=0;i<ids.Length;i++)
                Sample(Rotate(i+5*round+13*j,ids.Length),inputs[k],masks[k],round,32);
        }
        void Sample(int i,Pattern input,bool[] mask,int round,int n)
        {
            var p=ids[i];
            var call=calls[i];
            long ticks=0,bytes=0;
            for(int r=0;r<n;r++)
            {
                var owner=Calls.Owner(p,true);
                data.Fill(input,mask,false);
                long before=GC.GetAllocatedBytesForCurrentThread();
                long t=Stopwatch.GetTimestamp();
                call(owner,data);
                ticks+=Stopwatch.GetTimestamp()-t;
                bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                owner.DisposeAsync().GetAwaiter().GetResult();
                data.Verify();
            }
            if(round>=0)
            {
                string key=input.Hits==16?(input.Family=="Custom"?"Alternate":"Blend"):input.Family;
                output.WriteLine($"{train},{key},{p},{round},{ticks*1e9/Stopwatch.Frequency/(32*n):F6},{bytes}");
            }
        }
    }
}
