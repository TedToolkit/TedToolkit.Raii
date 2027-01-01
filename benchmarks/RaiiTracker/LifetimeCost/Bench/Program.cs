using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Perfolizer.Mathematics.OutlierDetection;
using System.Globalization;
using System.Runtime;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (GCSettings.IsServerGC != (args[1] == "server") ||
    Environment.GetEnvironmentVariable("DOTNET_TieredPGO") != (args[2] == "on" ? "1" : "0"))
    throw new Exception("Wrong GC or PGO");
Paired.Candidate = args[3];
#if PARTIAL_CONTROL
Paired.Reference = args[4];
if (args.Length > 5) Paired.Shapes[0] = args[5];
#endif
var job = Job.Default.WithToolchain(InProcessEmitToolchain.Instance).DontEnforcePowerPlan()
    .WithStrategy(RunStrategy.Monitoring).WithInvocationCount(1).WithUnrollFactor(1)
    .WithWarmupCount(3).WithIterationCount(9).WithGcForce(false)
    .WithOutlierMode(OutlierMode.DontRemove);
var config = ManualConfig.Create(DefaultConfig.Instance)
    .WithArtifactsPath(Path.Combine(args[0], "artifacts")).AddJob(job);
var summary = BenchmarkRunner.Run<Paired>(config);
if (summary.Reports.Length != Paired.Shapes.Length) throw new Exception("Missing reports");
using var csv = File.CreateText(Path.Combine(args[0], "paired.csv"));
csv.WriteLine("shape,round,elapsedMs,beforeNs,candidateNs,beforeBytes,candidateBytes");
foreach (var report in summary.Reports)
{
    var samples = report.GetResultRuns().ToArray();
    string name = (string)report.BenchmarkCase.Parameters.Items.Single().Value!;
    if (!report.Success || samples.Length != 9) throw new Exception(name);
    // Monitoring, no diagnostic runs. Exclude pilot/warm-up invocations from both counters.
    var pairs = Paired.Timings[name].TakeLast(samples.Length).ToArray();
    double scale = 1e9 / System.Diagnostics.Stopwatch.Frequency / Paired.Ops;
    for (int i = 0; i < samples.Length; i++)
    {
        var p = pairs[i];
        csv.WriteLine($"{name},{i},{samples[i].Nanoseconds / 1e6:F3},{p.A * scale:F4},{p.B * scale:F4},{p.X / (double)Paired.Ops:F3},{p.Y / (double)Paired.Ops:F3}");
    }
}

#if BULK_PAIR
var bulk = BenchmarkRunner.Run<BulkPairs>(config);
if (bulk.Reports.Length != BulkPairs.Cases.Length) throw new Exception("Missing bulk reports");
using var sizes = File.CreateText(Path.Combine(args[0], "bulk.csv"));
sizes.WriteLine("shape,round,elapsedMs,beforeNs,candidateNs,beforeBytes,candidateBytes");
foreach (var report in bulk.Reports)
{
    var samples = report.GetResultRuns().ToArray();
    string name = (string)report.BenchmarkCase.Parameters.Items.Single().Value!;
    var pairs = BulkPairs.Times[name].TakeLast(9).ToArray();
    if (!report.Success || samples.Length != 9 || pairs.Length != 9) throw new Exception(name);
    for (int i = 0; i < 9; i++)
    {
        var p = pairs[i];
        sizes.WriteLine($"{name},{i},{samples[i].Nanoseconds / 1e6:F3},{p.A:F4},{p.B:F4},{p.X},{p.Y}");
    }
}
#endif

public class Paired
{
    internal static string Candidate = "";
    internal static readonly Dictionary<string,List<(long A,long B,long X,long Y)>> Timings = [];
#if PARTIAL_CONTROL
    public static string Reference = "";
    public static readonly string[] Shapes = ["Partial_P16x4"];
#else
    public static readonly string[] Shapes = ["Track_Plain","Discard_Plain","Count_Plain","Partial_P16x4","Discard_ABCCCC","Discard_P16x32","Discard_Period3"];
#endif
    public IEnumerable<string> Inputs => Shapes;
    [ParamsSource(nameof(Inputs))] public string Shape { get; set; } = "";
    const int Blocks = 192;
    public const int Ops = Registration.N * Blocks;
    Registration before = null!, after = null!;

    [GlobalSetup]
    public void Setup()
    {
#if PARTIAL_CONTROL
        before = new(Shape, Reference);
#else
        before = new(Shape, "Before");
#endif
        after = new(Shape, Candidate);
        Timings[Shape] = new(32);
    }

    // The outer BDN clock includes both complete lifetimes and verification.
    // Nested timestamps isolate registration without retaining thousands of live owners.
    [Benchmark(OperationsPerInvoke = 2 * Ops)]
    public void Compare()
    {
        long a = 0, b = 0, x = 0, y = 0;
        for (int i = 0; i < Blocks; i++)
        {
            bool reverse = (i & 1) != 0;
            var first = (reverse ? after : before).Block();
            var second = (reverse ? before : after).Block();
            if (reverse) (first, second) = (second, first);
            a += first.Ticks;
            b += second.Ticks;
            x += first.Bytes;
            y += second.Bytes;
        }
        Timings[Shape].Add((a, b, x, y));
    }
}
