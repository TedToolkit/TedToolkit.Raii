using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using TedToolkit.Raii;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var (stage,gc,mode,dir)=(args[0],args[1],args[2],args[3]);
#if NATIVE
Probe.Check(true);
if(mode!="native")throw new Exception("AOT mode");
#else
Probe.Check(false);
if(mode=="native" || Environment.GetEnvironmentVariable("DOTNET_TieredPGO")!=(mode=="on"?"1":"0"))
    throw new Exception("JIT mode");
#endif
if(GCSettings.IsServerGC!=(gc=="server"))throw new Exception("GC mode");
Console.WriteLine($"{Environment.Version} {gc} {mode} {stage}");
var ids=Cases.Ids;
switch(stage)
{
#if RECOVERY
    case "cycle":
        Lifetime.Run(dir);
        break;
#endif
    case "check":
#if !NATIVE
        Loader.Run(dir);
#endif
        Checks.Run();
        TransitionChecks.Run(dir);
        Boundaries.Run();
        GetterChecks.Run(ids);
        foreach(var id in ids)
        foreach(string name in Cases.Names())
        {
            var input=new Cases.Input(name);
            var x=input.Create();
            input.Fill(x);
            var tracker=Calls.Owner(id,false);
            if(!Calls.Try(tracker,x.Items,out var count) || count!=x.Items.Length)throw new Exception($"{name}/{id}");
            tracker.DisposeAsync().GetAwaiter().GetResult();
            x.Verify();
        }
        Console.WriteLine($"PASS {ids.Length} policies, {Cases.Names().Count()} patterns");
        break;
    case "pairs":
        for(int pass=0;pass<2;pass++)
        {
            using var output=File.CreateText(Path.Combine(dir,$"pairs{pass}.csv"));
            output.WriteLine("input,policy,round,ns,bytes");
            var names=Cases.Names().ToArray();
            if(pass!=0){Array.Reverse(ids);Array.Reverse(names);}
            for(int i=0;i<4;i++){Measure(i%2==0?"DeepPair":"P1x32",0,128);Thread.Sleep(80);}
            foreach(string name in names)Measure(name,16,24);

            void Measure(string name,int rounds,int reps)
            {
                var input=new Cases.Input(name);
                var x=input.Create();
                var calls=ids.Select(x.Select).ToArray();
                for(int r=-2;r<rounds;r++)
                for(int i=0;i<ids.Length;i++)
                {
                    int k=(i+7*(r+2))%ids.Length;
                    long ticks=0,bytes=0;
                    for(int j=0;j<reps;j++)
                    {
                        var owner=Calls.Owner(ids[k],true);
                        input.Fill(x);
                        long alloc=GC.GetAllocatedBytesForCurrentThread();
                        long start=Stopwatch.GetTimestamp();
                        calls[k](owner,x);
                        ticks+=Stopwatch.GetTimestamp()-start;
                        bytes+=GC.GetAllocatedBytesForCurrentThread()-alloc;
                        owner.DisposeAsync().GetAwaiter().GetResult();
                        x.Verify();
                    }
                    if(r>=0)output.WriteLine($"{name},{ids[k]},{r},{ticks*1e9/Stopwatch.Frequency/reps:F5},{bytes}");
                }
            }
        }
        break;
    case "grid":
        ApiGrid.Run(dir,args[4],args[5]=="1");
        break;
    case "writers":
        Writers.Run(dir);
        break;
    default: throw new ArgumentException(stage);
}
