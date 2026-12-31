using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Perfolizer.Mathematics.OutlierDetection;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 3)
{
    BenchmarkSwitcher.FromAssembly(typeof(Cycles).Assembly).Run(args);
    return;
}

var (stage, mode, folder) = (args[0], args[1], args[2]);
var heaps = Convert.ToInt32(GC.GetConfigurationVariables()["HeapCount"]);
if (GCSettings.IsServerGC != (mode == "server") || heaps != (mode == "server" ? 4 : 1))
    throw new Exception("GC configuration mismatch");
File.WriteAllText(Path.Combine(folder, stage + ".env"),
    $"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} {mode} heaps={heaps} MVID={typeof(Cycles).Module.ModuleVersionId}");
if (stage != "Bdn")
{
    Experiments.Run(stage, folder);
    return;
}

var job = Job.Default.WithToolchain(InProcessEmitToolchain.Instance)
    .WithStrategy(RunStrategy.Monitoring).WithInvocationCount(1).WithUnrollFactor(1)
    .WithWarmupCount(4).WithIterationCount(12).WithGcForce(false)
    .WithOutlierMode(OutlierMode.DontRemove);
var config = ManualConfig.Create(DefaultConfig.Instance)
    .WithArtifactsPath(Path.Combine(folder, "artifacts"))
    .AddJob(job).AddDiagnoser(MemoryDiagnoser.Default);
using var writer = new StreamWriter(Path.Combine(folder, "Bdn.csv"));
writer.WriteLine("scenario,size,finalizer,policy,round,ns,bytes");
foreach (var type in new[] { typeof(Cycles), typeof(Contention) })
{
    var summary = BenchmarkRunner.Run(type, config);
    if (summary.Reports.Length != 48) throw new Exception("Incomplete BDN suite");
    foreach (var report in summary.Reports)
    {
        var test = report.BenchmarkCase;
        var samples = report.GetResultRuns().ToArray();
        if (!report.Success || samples.Length != 12) throw new Exception(test.DisplayInfo);
        var size = test.Parameters.Items.Single(p => p.Name == "Size").Value;
        var policy = test.Parameters.Items.Single(p => p.Name == "Policy").Value;
        var bytes = report.GcStats.GetBytesAllocatedPerOperation(test);
        for (int i = 0; i < samples.Length; i++)
        {
            var ns = samples[i].Nanoseconds / samples[i].Operations;
            writer.WriteLine($"{test.Descriptor.WorkloadMethod.Name},{size},on,{policy},{i},{ns:F5},{bytes}");
        }
    }
    writer.Flush();
}
