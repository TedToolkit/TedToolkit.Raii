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
    [ParamsAllValues] public Policy Policy {get;set;}
    [Params("Plain_All_32_32_Array","State_None_0_32_Array","From_Front_16_32_Array",
        "Custom_Back_16_32_Array","State_Even_16_32_Array","Custom_Random1_28_32_Array")]
    public string Input {get;set;}="";
    private Pattern pattern=null!;
    private Data data=null!;
    private Register call=null!;
    private bool[] mask=null!;
    private const int Count=32768;
    [GlobalSetup]
    public void Setup()
    {
        pattern=Pattern.Matrix().Single(x=>x.Name==Input);
        data=new Data(pattern.Shape,pattern.N);
        mask=pattern.Schedule();
        call=data.Select(Policy);
    }
    [Benchmark(OperationsPerInvoke=Count)]
    public void Batch()
    {
        for(int i=0;i<Count;i+=32)
        {
            var owner=Calls.Owner(Policy,true);
            data.Fill(pattern,mask,Policy==Policy.C);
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
        // Prime shared helpers before the first BDN control.
        foreach(var p in Enum.GetValues<Policy>())
        {
            var test=new Lifetime{Policy=p,Input="State_Even_16_32_Array"};
            test.Setup();
            test.Batch();
            test.Verify();
        }
        Thread.Sleep(120);
        var job=Job.Default.WithToolchain(InProcessEmitToolchain.Instance)
            .WithStrategy(RunStrategy.Monitoring).WithInvocationCount(1).WithUnrollFactor(1)
            .WithWarmupCount(5).WithIterationCount(12).WithGcForce(false)
            .WithOutlierMode(OutlierMode.DontRemove);
        var result=BenchmarkRunner.Run<Lifetime>(ManualConfig.Create(DefaultConfig.Instance)
            .WithArtifactsPath(Path.Combine(dir,"artifacts")).AddJob(job).AddDiagnoser(MemoryDiagnoser.Default));
        if(result.Reports.Length!=72) throw new Exception("BDN count");
        using var output=File.CreateText(Path.Combine(dir,"Bdn.csv"));
        output.WriteLine("case,policy,round,ns,bytes");
        foreach(var report in result.Reports)
        {
            var samples=report.GetResultRuns().ToArray();
            if(!report.Success || samples.Length!=12) throw new Exception("BDN samples");
            object Param(string name)=>report.BenchmarkCase.Parameters.Items.Single(x=>x.Name==name).Value!;
            long? bytes=report.GcStats.GetBytesAllocatedPerOperation(report.BenchmarkCase);
            for(int i=0;i<samples.Length;i++)
                output.WriteLine($"{Param("Input")},{Param("Policy")},{i},{samples[i].Nanoseconds/samples[i].Operations:F6},{bytes}");
        }
    }
}
