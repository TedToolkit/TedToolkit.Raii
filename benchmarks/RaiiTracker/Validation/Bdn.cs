using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Perfolizer.Mathematics.OutlierDetection;

public class Lifetime
{
    [ParamsAllValues] public Policy Policy { get; set; }
    [Params(4,32)] public int N { get; set; }
    [Params("Mixed","State","Types32")] public string Shape { get; set; } = "";
    private Register call = null!;
    private Data data = null!;
    private const int Count=32768;
    [GlobalSetup]
    public void Setup()
    {
        data=new Data(Shape,N);
        call=data.Select(Policy);
    }
    [Benchmark(OperationsPerInvoke=Count)]
    public void RegisterAndRelease()
    {
        for(int i=0;i<Count;i+=N)
        {
            var owner=Calls.Owner(Policy,true);
            data.Prepare(!data.Direct && Policy==Policy.C);
            call(owner,data);
            owner.DisposeAsync().GetAwaiter().GetResult();
        }
        GC.KeepAlive(data);
    }
    [GlobalCleanup] public void Verify()=>data.Verify();
}

internal static class Bdn
{
    internal static void Run(string dir)
    {
        var job=Job.Default.WithToolchain(InProcessEmitToolchain.Instance)
            .WithStrategy(RunStrategy.Monitoring).WithInvocationCount(1).WithUnrollFactor(1)
            .WithWarmupCount(6).WithIterationCount(12).WithGcForce(false)
            .WithOutlierMode(OutlierMode.DontRemove);
        var result=BenchmarkRunner.Run<Lifetime>(ManualConfig.Create(DefaultConfig.Instance)
            .WithArtifactsPath(Path.Combine(dir,"artifacts")).AddJob(job).AddDiagnoser(MemoryDiagnoser.Default));
        if(result.Reports.Length!=60) throw new Exception("BDN count");
        using var output=File.CreateText(Path.Combine(dir,"Bdn.csv"));
        output.WriteLine("shape,n,enabled,policy,round,ns,bytes");
        foreach(var report in result.Reports)
        {
            var samples=report.GetResultRuns().ToArray();
            if(!report.Success || samples.Length!=12) throw new Exception("BDN samples");
            object Param(string name)=>report.BenchmarkCase.Parameters.Items.Single(x=>x.Name==name).Value!;
            long? bytes=report.GcStats.GetBytesAllocatedPerOperation(report.BenchmarkCase);
            for(int i=0;i<samples.Length;i++)
                output.WriteLine($"{Param("Shape")},{Param("N")},True,{Param("Policy")},{i},{samples[i].Nanoseconds/samples[i].Operations:F6},{bytes}");
        }
    }
}
