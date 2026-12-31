using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Perfolizer.Mathematics.OutlierDetection;
using TedToolkit.Raii;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 3 || args[0] is not ("Check" or "Pairs" or "Bdn"))
{
    BenchmarkSwitcher.FromAssembly(typeof(DirectCalls).Assembly).Run(args);
    return;
}

var (stage, mode, folder) = (args[0], args[1], args[2]);
var heaps = Convert.ToInt32(GC.GetConfigurationVariables()["HeapCount"]);
if (GCSettings.IsServerGC != (mode == "server") || heaps != (mode == "server" ? 4 : 1))
    throw new Exception("GC mismatch");
var env = $"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} {mode} heaps={heaps} " +
    $"runner={typeof(DirectCalls).Module.ModuleVersionId} variants={typeof(D3Tracker).Module.ModuleVersionId}";
File.WriteAllText(Path.Combine(folder,stage+".env"),env);
Console.WriteLine(env);
if (stage == "Check") { Checks.Run(folder); return; }
if (stage == "Pairs") { Timing.Pairs(folder); return; }

var job = Job.Default.WithToolchain(InProcessEmitToolchain.Instance)
    .WithStrategy(RunStrategy.Monitoring).WithInvocationCount(1).WithUnrollFactor(1)
    .WithWarmupCount(4).WithIterationCount(12).WithGcForce(false)
    .WithOutlierMode(OutlierMode.DontRemove);
var config = ManualConfig.Create(DefaultConfig.Instance)
    .WithArtifactsPath(Path.Combine(folder,"artifacts"))
    .AddJob(job).AddDiagnoser(MemoryDiagnoser.Default);
var summary = BenchmarkRunner.Run<DirectCalls>(config);
if (summary.Reports.Length != 105) throw new Exception("Incomplete workload matrix");
using var file = File.CreateText(Path.Combine(folder,"Bdn.csv"));
file.WriteLine("shape,arity,finalizer,policy,round,ns,bytes");
foreach (var report in summary.Reports)
{
    var test = report.BenchmarkCase;
    var samples = report.GetResultRuns().ToArray();
    if (!report.Success || samples.Length != 12) throw new Exception(test.DisplayInfo);
    object Param(string name) => test.Parameters.Items.Single(p => p.Name == name).Value!;
    var bytes = report.GcStats.GetBytesAllocatedPerOperation(test);
    for (int i = 0; i < samples.Length; i++)
    {
        var ns = samples[i].Nanoseconds / samples[i].Operations;
        file.WriteLine($"{Param("Kind")},{Param("Arity")},True,{Param("Policy")},{i},{ns:F6},{bytes}");
    }
}
