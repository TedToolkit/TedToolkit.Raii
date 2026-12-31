using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Perfolizer.Mathematics.OutlierDetection;
using TedToolkit.Raii;
using System.Globalization;
using System.Runtime;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var (stage,gc,profile,dir) = (args[0],args[1],args[2],args[3]);
if (GCSettings.IsServerGC != (gc=="server") ||
    Environment.GetEnvironmentVariable("DOTNET_TieredPGO") != (profile=="on"?"1":"0"))
    throw new Exception("Unexpected runtime");
if (stage=="Events")
{
    using var trace = new MethodSizes();
    CodeWorkload.Run();
#if ADAPTIVE
    // Force the post-exit loop and its outlined body into the code totals.
    var data = new Data("Types32",32);
    for (int round=0;round<3;round++)
    {
        foreach(var policy in Enum.GetValues<Policy>().Where(p=>p!=Policy.C))
        {
            var call=data.Select(policy);
            for(int i=0;i<256;i++)
            {
                data.Prepare();
                var owner=Calls.Owner(policy,true);
                call(owner,data);
                owner.DisposeAsync().GetAwaiter().GetResult();
                data.Verify();
            }
        }
        Thread.Sleep(160);
    }
#endif
    trace.Save(dir);
    return;
}

var job=Job.Default.WithToolchain(InProcessEmitToolchain.Instance)
#if ADAPTIVE
    .DontEnforcePowerPlan()
#endif
    .WithStrategy(RunStrategy.Monitoring).WithInvocationCount(1).WithUnrollFactor(1)
    .WithWarmupCount(5).WithIterationCount(12).WithGcForce(false)
    .WithOutlierMode(OutlierMode.DontRemove);
var config=ManualConfig.Create(DefaultConfig.Instance)
    .WithArtifactsPath(Path.Combine(dir,"artifacts")).AddJob(job).AddDiagnoser(MemoryDiagnoser.Default);
using var output=File.CreateText(Path.Combine(dir,"Bdn.csv"));
output.WriteLine("suite,policy,input,round,ns,bytes");
foreach(var suite in new[]{typeof(Registration),typeof(Lifecycle),typeof(Contention),typeof(ProbeOnly)})
{
    var result=BenchmarkRunner.Run(suite,config);
    if(result.Reports.Length==0) throw new Exception("Empty BDN report");
    foreach(var report in result.Reports)
    {
        var samples=report.GetResultRuns().ToArray();
        if(!report.Success || samples.Length!=12) throw new Exception(report.BenchmarkCase.DisplayInfo);
        object Param(string key)=>report.BenchmarkCase.Parameters.Items.Single(x=>x.Name==key).Value!;
        long? bytes=report.GcStats.GetBytesAllocatedPerOperation(report.BenchmarkCase);
        for(int i=0;i<samples.Length;i++)
            output.WriteLine($"{suite.Name},{Param("Strategy")},{Param("Input")},{i},{samples[i].Nanoseconds/samples[i].Operations:F6},{bytes}");
    }
    output.Flush();
}

public abstract class Matrix
{
    [ParamsSource(nameof(Candidates))] public Policy Strategy {get;set;}
    public IEnumerable<Policy> Candidates => Enum.GetValues<Policy>().Where(x => x!=Policy.C &&
        (Environment.GetEnvironmentVariable("RAII_SET")?.Split(',').Contains(x.ToString()) ?? true));
    internal static Pattern Make(string family,int n) =>
        new(family=="Blend"?"State":family, family=="Plain"?"All":family=="Blend"?"Random1":"None",
            family=="Plain"?n:family=="Blend"?n/2:0,n);
}

// The thread cache owns only one array. To keep a whole bank warm using public
// operations, seed it again before taking the first slot of each new tracker.
public class Registration : Matrix
{
    [Params("Plain","State","From","Custom","Blend","Overflow","Cold","Erased","Poly","Long","Equal"
#if REUSE_STUDY
#if ADAPTIVE
        ,"AB","ABCC","HTrap","StableLast","FamilyLast","BudgetEdge","Noise","LateSame"
#endif
        ,"S1","S2","S4","S8","S16","A1","A2","A4","A8","A16"
#endif
    )] public string Input {get;set;}="";
    private const int Repeats=256;
    private readonly Data[] samples=new Data[Repeats];
    private readonly AsyncRaiiGuard[] owners=new AsyncRaiiGuard[Repeats];
    private readonly Data seed=new("Array",32);
    private readonly Data[] prefix=new Data[Repeats];
    private Register call=null!;

    [GlobalSetup]
    public void Setup()
    {
        int n=Input=="Overflow"?64:Input=="Cold"?32:31;
        for(int i=0;i<Repeats;i++)
        {
            samples[i]=new("Array",n);
            prefix[i]=new("Array",1);
        }
        call=samples[0].Select(Strategy);
    }

    [IterationSetup]
    public void Fill()
    {
        var input=Make(Input is "Overflow" or "Cold"?"Blend":Input,samples[0].Items.Length);
        var mask=input.Schedule();
        for(int i=0;i<Repeats;i++)
        {
            if(Input!="Cold")
            {
                seed.Prepare();
                var donor=Calls.Owner(Strategy,true);
                call(donor,seed);
                donor.DisposeAsync().GetAwaiter().GetResult();
                seed.Verify();
            }
            owners[i]=Calls.Owner(Strategy,true);
            if(Input!="Cold")
            {
                prefix[i].Prepare();
                call(owners[i],prefix[i]);
            }
#if REUSE_STUDY
#if ADAPTIVE
            if (Sequences.Cases.TryGetValue(Input,out var sequence))
            {
                Sequences.Fill(samples[i].Items,sequence);
                continue;
            }
#endif
            if (char.IsDigit(Input[^1]))
            {
                int depth=int.Parse(Input.AsSpan(1));
                for(int j=0;j<samples[i].Items.Length;j++)
                    samples[i].Items[j]=Depth.Create(depth,Input[0]=='S');
                continue;
            }
#endif
            samples[i].Fill(input,mask,false);
        }
    }

    // One reported operation is a complete batch. Keep the owner roots alive.
    [Benchmark(OperationsPerInvoke=Repeats)]
    public void Register()
    {
        for(int i=0;i<Repeats;i++) call(owners[i],samples[i]);
    }

    [IterationCleanup]
    public void Cleanup()
    {
        for(int i=0;i<Repeats;i++)
        {
            owners[i].DisposeAsync().GetAwaiter().GetResult();
            samples[i].Verify();
            if(Input!="Cold") prefix[i].Verify();
        }
    }
}

public class Lifecycle : Matrix
{
    [Params("Plain","Blend","Custom","P3H0","P3H2","H11Avoid","H22Worst16")] public string Input {get;set;}="";
    private readonly Data data=new("Array",32);
    private Register call=null!;
    private Pattern pattern=null!;
    private bool[] mask=null!;
    [GlobalSetup] public void Setup()
    {
        call=data.Select(Strategy);
        pattern=Workload.Select(Input);
        mask=pattern.Schedule();
    }

    [Benchmark(OperationsPerInvoke=512)]
    public void Complete()
    {
        for(int i=0;i<512;i++)
        {
            var tracker=Calls.Owner(Strategy,true);
            data.Fill(pattern,mask,false);
            call(tracker,data);
            tracker.DisposeAsync().GetAwaiter().GetResult();
        }
        GC.KeepAlive(data);
    }
    [GlobalCleanup] public void Verify()=>data.Verify();
}

public class Contention : Matrix
{
#if ADAPTIVE
    [Params("Blend","Plain","ABCC","FamilyLast","RoundRobin")]
#else
    [Params("Blend")]
#endif
    public string Input {get;set;}="";
    private readonly Data[] data=Enumerable.Range(0,128).Select(_=>new Data("Array",32)).ToArray();
    private Register call=null!;
    private AsyncRaiiGuard owner=null!;
    [GlobalSetup] public void Setup()=>call=data[0].Select(Strategy);
    [IterationSetup] public void Fill()
    {
        owner=Calls.Owner(Strategy,true);
#if ADAPTIVE
        if(Sequences.Cases.TryGetValue(Input,out var sequence))
        {
            foreach(var item in data) Sequences.Fill(item.Items,sequence);
            return;
        }
#endif
        var pattern=Workload.Select(Input);
        var mask=pattern.Schedule();
        foreach(var item in data) item.Fill(pattern,mask,false);
    }
    [Benchmark(OperationsPerInvoke=128)]
    public void FourWriters()
    {
        Parallel.For(0,4,worker=>
        {
            for(int i=worker;i<data.Length;i+=4) call(owner,data[i]);
        });
    }
    [IterationCleanup] public void Verify()
    {
        owner.DisposeAsync().GetAwaiter().GetResult();
        foreach(var item in data) item.Verify();
    }
}

// A separate real TrackRange workload checks the branch cost when every
// target is already disposed. There is no allocation, append or reset in the
// timed loop. It includes the monitor and the actual public range method.
public class ProbeOnly : Matrix
{
    [Params("Plain","Custom","P3H0","P3H2","P5H0","P5H2",
        "H11Avoid","H12Avoid","H22Worst16","H25Worst16")]
    public string Input {get;set;}="";
    private readonly Data data=new("Array",32);
    private Register call=null!;
    private AsyncRaiiGuard owner=null!;

    [GlobalSetup]
    public void Setup()
    {
        call=data.Select(Strategy);
        var pattern=Workload.Select(Input);
        data.Fill(pattern,pattern.Schedule(),false);
        var donor=Calls.Owner(Strategy,false);
        call(donor,data);
        donor.DisposeAsync().GetAwaiter().GetResult();
        data.Verify();
        owner=Calls.Owner(Strategy,false);
    }

    [Benchmark(OperationsPerInvoke=2048)]
    public void Disposed()
    {
        for(int i=0;i<2048;i++) call(owner,data);
    }

    [GlobalCleanup] public void Cleanup()=>owner.DisposeAsync().GetAwaiter().GetResult();
}

internal static class Workload
{
    internal static Pattern Select(string input)
    {
        if(input is "Plain" or "Custom" or "Blend")return Matrix.Make(input,32);
        return Schedules.Extra().Single(x=>x.Family=="Custom" &&
            (x.Order.EndsWith("Worst",StringComparison.Ordinal)?x.Order+x.Hits:x.Order)==input);
    }
}
