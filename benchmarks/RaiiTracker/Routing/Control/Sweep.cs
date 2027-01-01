using System.Diagnostics;
using System.Runtime.CompilerServices;
using TedToolkit.Raii;

internal static class Sweep
{
    internal static void Check()
    {
        var policies=Enum.GetValues<Policy>().Where(x=>x!=Policy.C).ToArray();
        GetterChecks.Run(policies);
        foreach(var p in policies)
        foreach(int depth in new[]{1,2,4,8,16})
        {
            var owner=Calls.Owner(p,false);
            var guards=Enumerable.Range(0,65).Select(i=>Depth.Create(depth,i%2==1)).ToArray();
            if(!Calls.Try(owner,guards,out int count) || count!=65)throw new Exception($"{p}/{depth}");
            owner.DisposeAsync().GetAwaiter().GetResult();
            if(guards.Any(x=>!x.IsDisposed))throw new Exception("Deep disposal");
        }
        Console.WriteLine($"Getter and depth checks passed={policies.Length}");
    }

    internal static void Run(string dir)
    {
        if (!OperatingSystem.IsWindows() || System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.X64 || Environment.Version.Major is < 8 or > 11) throw new PlatformNotSupportedException();
        Shift.Pin();
        var ids=Enum.GetValues<Policy>().Where(p=>p!=Policy.C).ToArray();
        bool reverse=Environment.GetEnvironmentVariable("RAII_REVERSE")=="1";
        if(reverse) Array.Reverse(ids);
        var cases=new List<string>{"Plain","Blend","State","From","Custom","Long","Erased","Alternate","Equal"};
        foreach(int depth in new[]{1,2,4,8,16})
            foreach(var kind in new[]{"Sync","Async","Mixed"})cases.Add($"{kind}{depth}");
        foreach(int width in new[]{1,2,4,8,16,32})cases.Add($"Poly{width}");
        cases.AddRange(Sequences.Cases.Keys); if(reverse)cases.Reverse();
        using var output=File.CreateText(Path.Combine(dir,reverse?"Reverse.csv":"Forward.csv"));
        output.WriteLine("input,policy,round,ns,bytes");
        void Measure(string name,int rounds,int reps)
        {
            int depth=0;
            bool poly=name.StartsWith("Poly",StringComparison.Ordinal);
            bool derived=!poly && char.IsDigit(name[^1]);
            if(derived)depth=int.Parse(name.AsSpan(name[0]=='S'?4:5));
            var x=new Data(poly?"Types"+name[4..]:"Array",32);
            bool custom = Sequences.Cases.TryGetValue(name,out var seq);
            var pattern=Shift.Input(derived||poly||custom?"Custom":name);
            var mask=pattern.Schedule();
            var calls=ids.Select(x.Select).ToArray();
            for(int r=-2;r<rounds;r++)
            for(int i=0;i<ids.Length;i++)
            {
                int k=Shift.Rotate(i+r,ids.Length);
                var id=ids[k];
                long ticks=0,bytes=0;
                for(int j=0;j<reps;j++)
                {
                    var owner=Calls.Owner(id,true);
                    if(derived)
                        for(int slot=0;slot<32;slot++)
                            x.Items[slot]=Depth.Create(depth,name[0]=='S' || (name[0]=='M' && slot%2==0));
                    else if(poly)x.Prepare(); else if(custom)Sequences.Fill(x.Items,seq!);
                    else x.Fill(pattern,mask,false);
                    long alloc=GC.GetAllocatedBytesForCurrentThread();
                    long start=Stopwatch.GetTimestamp();
                    calls[k](owner,x);
                    ticks+=Stopwatch.GetTimestamp()-start;
                    bytes+=GC.GetAllocatedBytesForCurrentThread()-alloc;
                    owner.DisposeAsync().GetAwaiter().GetResult();
                    x.Verify();
                }
                if(r>=0)output.WriteLine($"{name},{id},{r},{ticks*1e9/Stopwatch.Frequency/reps:F5},{bytes}");
            }
        }
        for(int i=0;i<5;i++){Measure("Blend",0,512);Thread.Sleep(70);}
        foreach(string name in cases)Measure(name,32,20);
    }
}




