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

if (args.Length != 3 || args[0] is not ("server" or "workstation"))
{
    // Standard out-of-process use, including --filter, --disasm and --memory.
    BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    return;
}

var (gc, variant, output) = (args[0], args[1], args[2]);
if (GCSettings.IsServerGC != (gc == "server")) throw new InvalidOperationException("GC mode mismatch");
Directory.CreateDirectory(output);
File.WriteAllText(Path.Combine(output, "environment.log"),
    $"{RuntimeInformation.FrameworkDescription} {variant} MVID={typeof(RaiiTracker).Module.ModuleVersionId} " +
    $"ServerGC={GCSettings.IsServerGC} Heaps={GC.GetConfigurationVariables()["HeapCount"]}");

// The driver starts a fresh process for each runtime / GC / binary. Emitting in that
// process prevents a generated project from resolving the production DLL for all variants.
var job = Job.Default.WithToolchain(InProcessEmitToolchain.Instance)
    .WithStrategy(RunStrategy.Monitoring).WithInvocationCount(1).WithUnrollFactor(1)
    .WithWarmupCount(4).WithIterationCount(12).WithGcForce(false)
    .WithOutlierMode(OutlierMode.DontRemove);
var config = ManualConfig.Create(DefaultConfig.Instance)
    .WithArtifactsPath(Path.Combine(output, "artifacts"))
    .AddJob(job).AddDiagnoser(MemoryDiagnoser.Default);
Workers.ContentionFile = Path.Combine(output, "monitor.csv");
File.WriteAllText(Workers.ContentionFile, "scenario,size,finalizer,contentions" + Environment.NewLine);
using var writer = new StreamWriter(Path.Combine(output, "samples.csv"));
writer.WriteLine("scenario,size,finalizer,round,ns,bytes");
foreach (var type in new[] { typeof(Lifetimes), typeof(Workers), typeof(Primitives) })
{
    var summary = BenchmarkRunner.Run(type, config);
    if (summary.Reports.Length == 0) throw new InvalidOperationException("No reports for " + type);
    foreach (var report in summary.Reports)
    {
        var test = report.BenchmarkCase;
        var samples = report.GetResultRuns().ToArray();
        if (!report.Success || samples.Length != 12) throw new InvalidOperationException(test.DisplayInfo);
        var size = test.Parameters.Items.FirstOrDefault(p => p.Name == "Size")?.Value ?? 0;
        var enabled = test.Parameters.Items.FirstOrDefault(p => p.Name == "Finalizer")?.Value ?? "na";
        var bytes = report.GcStats.GetBytesAllocatedPerOperation(test);
        for (var i = 0; i < samples.Length; i++)
        {
            var ns = samples[i].Nanoseconds / samples[i].Operations;
            writer.WriteLine(FormattableString.Invariant($"{test.Descriptor.WorkloadMethod.Name},{size},{enabled},{i},{ns:F5},{bytes}"));
        }
    }
    writer.Flush();
}

