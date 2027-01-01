using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Perfolizer.Mathematics.OutlierDetection;
using System.Globalization;
using System.Runtime;
using TedToolkit.Raii;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
Probe.Check(false);
if(GCSettings.IsServerGC!=(args[1]=="server") ||
    Environment.GetEnvironmentVariable("DOTNET_TieredPGO")!=(args[2]=="on"?"1":"0"))
    throw new Exception("Invalid mode");
string dir=args[3];
// BDN groups parameters by policy. Promote the shared disposal code and
// all API paths before it measures the first policy.
for(int round=0;round<4;round++)
{
    foreach(var id in Cases.Ids)
    foreach(string shape in Registration.Shapes)
    {
        var api=Enum.Parse<Api>(shape.Split('_')[0]);
        var input=new Cases.Input(shape.Split('_')[1]);
        var x=input.Create();
        var call=Dispatch.Select(id,api);
        for(int i=0;i<32;i++)
        {
            input.Fill(x);
            var owner=Calls.Owner(id,true);
            ApiGrid.Prepare(owner,x,api);
            ApiGrid.Finish(owner,x,api,call(owner,x.Items));
        }
    }
    Thread.Sleep(150);
}
var job=Job.Default.WithToolchain(InProcessEmitToolchain.Instance).DontEnforcePowerPlan()
    .WithStrategy(RunStrategy.Monitoring).WithInvocationCount(1).WithUnrollFactor(1)
    .WithWarmupCount(6).WithIterationCount(12).WithGcForce(false)
    .WithOutlierMode(OutlierMode.DontRemove);
var config=ManualConfig.Create(DefaultConfig.Instance)
    .WithArtifactsPath(Path.Combine(dir,"artifacts")).AddJob(job).AddDiagnoser(MemoryDiagnoser.Default);
var summary=BenchmarkRunner.Run<Registration>(config);
using var output=File.CreateText(Path.Combine(dir,"bench.csv"));
output.WriteLine("input,policy,round,ns,bytes");
if(summary.Reports.Length!=Cases.Ids.Length*Registration.Shapes.Length)throw new Exception("Missing BDN report");
foreach(var report in summary.Reports)
{
    var samples=report.GetResultRuns().ToArray();
    if(!report.Success || samples.Length!=12)throw new Exception(report.BenchmarkCase.DisplayInfo);
    object Param(string key)=>report.BenchmarkCase.Parameters.Items.Single(x=>x.Name==key).Value!;
    long? bytes=report.GcStats.GetBytesAllocatedPerOperation(report.BenchmarkCase);
    for(int i=0;i<samples.Length;i++)
        output.WriteLine($"{Param("Name")},{Param("Strategy")},{i},{samples[i].Nanoseconds/samples[i].Operations:F6},{bytes}");
}

public class Registration
{
    private const int N=128;
    public static readonly string[] Shapes=(
        from api in Enum.GetValues<Api>()
#if SPECIALIZATION
        from input in Cases.BenchInputs
#else
        from input in new[]{"Plain","ABThenPair","Period3","Recover16"}
#endif
        select $"{api}_{input}").ToArray();
    public IEnumerable<Policy> Strategies=>Cases.Ids;
    public IEnumerable<string> Inputs=>Shapes;
    [ParamsSource(nameof(Strategies))] public Policy Strategy {get;set;}
    [ParamsSource(nameof(Inputs))] public string Name {get;set;}="";
    private readonly AsyncRaiiGuard[] owners=new AsyncRaiiGuard[N];
    private readonly Data[] data=new Data[N];
    private readonly int[] counts=new int[N];
    private Api api;
    private Entry register=null!;

    [IterationSetup]
    public void Setup()
    {
        api=Enum.Parse<Api>(Name.Split('_')[0]);
        var input=new Cases.Input(Name.Split('_')[1]);
        for(int i=0;i<N;i++)
        {
            owners[i]=Calls.Owner(Strategy,true);
            data[i]=input.Create();
            input.Fill(data[i]);
            ApiGrid.Prepare(owners[i],data[i],api);
        }
        register=Dispatch.Select(Strategy,api);
    }

    [Benchmark(OperationsPerInvoke=N)]
    public void RegisterBatch()
    {
        for(int i=0;i<N;i++)counts[i]=register(owners[i],data[i].Items);
    }

    [IterationCleanup]
    public void Cleanup()
    {
        for(int i=0;i<N;i++)ApiGrid.Finish(owners[i],data[i],api,counts[i]);
    }
}
