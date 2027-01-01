using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.CompilerServices;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
if(args is ["witness",var dir]) { Witness.Run(dir); return; }
var path=args.Single();
bool server=path.Split(Path.DirectorySeparatorChar,'/').Contains("server");
if(server!=GCSettings.IsServerGC) throw new Exception("GC mismatch");
Console.WriteLine($"{Environment.Version} server={server} tiered={Environment.GetEnvironmentVariable("DOTNET_TieredCompilation")} PGO={Environment.GetEnvironmentVariable("DOTNET_TieredPGO")}");
using var log=File.CreateText(Path.Combine(path,"Balanced.csv"));
log.WriteLine("shape,n,enabled,policy,round,ns,bytes");
foreach(string shape in new[]{"Mixed","State","Types32"})
foreach(int n in new[]{4,32})
{
    var instances=Enum.GetValues<Policy>().Select(p=>new Lifetime { Policy=p, N=n, Shape=shape }).ToArray();
    foreach(var instance in instances) instance.Setup();
    // Use the identical already compiled BenchmarkDotNet workload with rotating policy order.
    for(int round=-5;round<10;round++)
    {
        for(int i=0;i<10;i++)
        {
            var instance=instances[(i+round+10)%10];
            var start=GC.GetAllocatedBytesForCurrentThread();
            long t=Stopwatch.GetTimestamp();
            instance.RegisterAndRelease();
            long ticks=Stopwatch.GetTimestamp()-t;
            long allocated=GC.GetAllocatedBytesForCurrentThread()-start;
            instance.Verify();
            if(round>=0)
                log.WriteLine($"{shape},{n},True,{instance.Policy},{round},{ticks*1e9/Stopwatch.Frequency/32768:F6},{allocated/32768.0:F6}");
        }
        if(round==-1) Thread.Sleep(100);
    }
}
