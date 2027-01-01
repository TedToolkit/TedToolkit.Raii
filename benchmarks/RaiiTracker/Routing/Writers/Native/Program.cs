using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.CompilerServices;
using TedToolkit.Raii;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var (gc,mode,path)=(args[0],args[1],args[2]);
if (GCSettings.IsServerGC!=(gc=="server") || (mode=="native")==RuntimeFeature.IsDynamicCodeSupported ||
    (mode!="native" && Environment.GetEnvironmentVariable("DOTNET_TieredPGO")!=(mode=="on"?"1":"0")))
    throw new InvalidOperationException("Runtime configuration");
const int lanes=4, batches=128, size=32;
var policies=Enum.GetValues<Policy>().Where(x=>x!=Policy.C).ToArray();
using var output=File.CreateText(path);
output.WriteLine("gc,mode,input,round,policy,nsPerBatch,overlap");
using var barrier=new Barrier(lanes+1);
var data=Enumerable.Range(0,batches).Select(_=>new Data("Array",size)).ToArray();
var begin=new long[lanes];
var end=new long[lanes];
AsyncRaiiGuard? owner=null;
Register? register=null;
var workers=Enumerable.Range(0,lanes).Select(i=>new Thread(()=>Write(i)){IsBackground=true}).ToArray();
foreach(var thread in workers)thread.Start();
try
{
    foreach(string name in new[]{"Blend","Plain","State","From","Custom","RoundRobin","ABCC","FamilyLast","HTrap","Deep","PairsDeep","PairsTrap","Revert","DeepBurst"})
    {
        var input=name switch
        {
            "Blend"=>new Pattern("State","Random1",16),
            "Plain"=>new Pattern("Plain","All",32),
            "SyncOnly"=>new Pattern("Custom","None",0,32,"Sync100"),
            "AsyncOnly"=>new Pattern("Custom","None",0,32,"Sync0"),
            _=>new Pattern(name,"None",0)
        };
        var mask=input.Schedule();
        for(int round=-6;round<32;round++)
        for(int j=0;j<policies.Length;j++)
        {
            // Rotate all positions, then reverse the next block to balance order.
            int k=((j+7*round)%policies.Length+policies.Length)%policies.Length;
            var id=policies[(round%2==0)?k:policies.Length-1-k];
            if (Sequences.Cases.TryGetValue(name, out string? seq) || name=="Deep")
                foreach(var sample in data)Sequences.Fill(sample.Items,seq??"Ee");
            else
                foreach(var sample in data)sample.Fill(input,mask,false);
            owner=Calls.Owner(id,true);
            register=data[0].Select(id);
            barrier.SignalAndWait();
            barrier.SignalAndWait();
            double ns=(end.Max()-begin.Min())*1e9/Stopwatch.Frequency/batches;
            bool overlap=begin.Max()<end.Min();
            owner.DisposeAsync().GetAwaiter().GetResult();
            foreach(var sample in data)sample.Verify();
            if(round>=0)output.WriteLine($"{gc},{mode},{name},{round},{id},{ns:F5},{overlap}");
        }
    }
}
finally
{
    owner=null;
    barrier.SignalAndWait();
    foreach(var worker in workers)worker.Join();
}

GetterChecks.Run(policies);
Worst.Run(args[3],Path.ChangeExtension(path,"worst.csv"),policies);

void Write(int lane)
{
    while(true)
    {
        barrier.SignalAndWait();
        var tracker=owner;
        if(tracker is null)return;
        var call=register!;
        begin[lane]=Stopwatch.GetTimestamp();
        for(int i=lane;i<batches;i+=lanes)call(tracker,data[i]);
        end[lane]=Stopwatch.GetTimestamp();
        barrier.SignalAndWait();
    }
}


