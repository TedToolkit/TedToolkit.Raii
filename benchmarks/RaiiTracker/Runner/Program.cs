using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime;
using System.Runtime.Loader;

using Measurement = System.Func<string, int, int, bool, (long, long, long, long, long, long)>;

var tfm = args[0];
var gc = args[1];
if (GCSettings.IsServerGC != (gc == "server")) throw new Exception("GC mode");
// Each round includes all variants. Rotate all six orders to distribute GC and scheduling effects.
var names = args[2].Split(',');
var quick = args[3] == "Quick";
var factories = args[3] == "Factories";
var sync = args[3] == "Sync";
var parallelOnly = args[3] == "Parallel";
var pin = args[4] == "True";
if (names.Length != 3 || names.Distinct().Count() != 3) throw new ArgumentException("Expected three distinct variants");
Console.Error.WriteLine($"OS={RuntimeInformation.OSDescription} CPU count={Environment.ProcessorCount} Arch={RuntimeInformation.ProcessArchitecture} Pin={pin} Profile={args[3]}");
var probes = names.Select(name =>
{
    var ctx = new AssemblyLoadContext(name);
    var lib = ctx.LoadFromAssemblyPath(Path.GetFullPath($"{name}/{tfm}.dll"));
    var p = ctx.LoadFromAssemblyPath(Path.GetFullPath(args[5])).GetType("Probe")!;
    if ((Guid)p.GetProperty("Target")!.GetValue(null)! != lib.ManifestModule.ModuleVersionId)
        throw new Exception("Probe bound to wrong library");
    Console.Error.WriteLine($"{RuntimeInformation.FrameworkDescription} {name} {lib.ManifestModule.ModuleVersionId} ServerGC={GCSettings.IsServerGC} Heaps={GC.GetConfigurationVariables()["HeapCount"]}");
    return (worker: p.GetMethod("Worker")!.CreateDelegate<Action<int, int, bool>>(), measure: p.GetMethod("Measure")!.CreateDelegate<Measurement>());
}).ToArray();
Console.WriteLine("tfm,gc,mode,scenario,size,round,version,ns,bytes,gen0");
var order = new[] { new[] { 0, 1, 2 }, new[] { 2, 1, 0 }, new[] { 1, 2, 0 }, new[] { 0, 2, 1 }, new[] { 2, 0, 1 }, new[] { 1, 0, 2 } };
int samples = parallelOnly ? 60 : tfm == "net11.0" ? 24 : 12;
void Report(int id, bool flag, string mode, int n, int r, int count, long ticks, long bytes, int gen)
{
    if (r >= 0) Console.WriteLine(FormattableString.Invariant($"{tfm},{gc},{(flag ? "on" : "off")},{mode},{n},{r},{names[id]},{ticks * 1e9 / Stopwatch.Frequency / count:F4},{(double)bytes / count:F4},{gen}"));
}
var prev = pin ? Native.Pin(4) : 0;
var sizes = quick ? new[] { 1, 8, 16, 31, 32, 33, 37, 64 } : new[] { 1, 4, 8, 16, 24, 31, 32, 33, 34, 36, 37, 40, 48, 64, 65, 96, 128, 129, 256, 512, 4096 };
var scenarios = factories
    ? new[] { "deferCycle", "fromCycle", "asyncTryCycle", "cycle" }
    : new[] { "cycle", "phase", "leaf", "async", "share4", "churn", "retry", "fallback" };
foreach (bool flag in new[] { true, false }) foreach (string mode in scenarios)
{
    if (parallelOnly || (mode == "leaf" && !sync)) continue;
    if (quick && mode is not ("cycle" or "phase")) continue;
    int[] scan = factories ? new[] { 1, 8, 32, 33, 64, 4096 } : mode switch { "cycle" or "phase" or "leaf" => sizes, "churn" => new[] { 32 }, "fallback" => new[] { 65 }, _ => new[] { 32, 33, 37, 65 } };
    foreach (int size in scan)
    {
        int reps = mode switch { "retry" => 32, "share4" => Math.Max(1, 4096 / size), "fallback" => 64, _ => Math.Max(2, 8192 / size) };
        for (int r = -6; r < (mode == "fallback" ? 6 : samples); r++)
        {
            foreach (int v in order[(r + 6) % 6])
            {
                int gen = GC.CollectionCount(0);
                var (dt, b, reg, rb, rel, db) = probes[v].measure(mode, size, reps, flag);
                gen = GC.CollectionCount(0) - gen;
                int count = reps * size;
                if (mode is "phase" or "leaf")
                {
                    Report(v, flag, mode == "leaf" ? "leafTrack" : "track", size, r, count, reg, rb, gen);
                    Report(v, flag, mode == "leaf" ? "leafDispose" : "dispose", size, r, count, rel, db, gen);
                }
                else Report(v, flag, mode, size, r, mode == "retry" ? reps : mode == "share4" ? 4 * count : count, dt, b, gen);
            }
        }
    }
}
if (pin) Native.Restore(prev);
if (factories) return;
// Run full lifetimes on dedicated threads. A single barrier pair covers one batch per worker.
using var barrier = new Barrier(5);
int slot = -1, n = 0, repeat = 0;
bool enabled = false;
var threads = Enumerable.Range(0, 4).Select(id => new Thread(() =>
{
    var saved = pin ? Native.Pin(2 + 2 * id) : 0;
    while (true)
    {
        barrier.SignalAndWait();
        if (slot < 0) break;
        probes[slot].worker(n, repeat, enabled);
        barrier.SignalAndWait();
    }
    if (pin) Native.Restore(saved);
})
{ IsBackground = true }).ToArray();
foreach (var t in threads) t.Start();
foreach (bool flag in new[] { true, false }) foreach (int size in new[] { 32, 33, 36, 37, 64, 65, 128, 4096 })
{
    if (quick && size is not (32 or 33)) continue;
    if (parallelOnly && size is not (32 or 33 or 4096)) continue;
    // Amortize barrier and scheduling noise in the dedicated parallel rerun.
    n = size;
    repeat = Math.Max(1, (parallelOnly ? 16384 : 4096) / n);
    enabled = flag;
    for (int r = -6; r < samples; r++) foreach (var id in order[(r + 6) % 6])
    {
        slot = id;
        int g0 = GC.CollectionCount(0);
        long mem = GC.GetTotalAllocatedBytes(true), start = Stopwatch.GetTimestamp();
        barrier.SignalAndWait(); barrier.SignalAndWait();
        long dt = Stopwatch.GetTimestamp() - start, bytes = GC.GetTotalAllocatedBytes(true) - mem;
        Report(id, flag, "parallel", n, r, 4 * n * repeat, dt, bytes, GC.CollectionCount(0) - g0);
    }
}
slot = -1; barrier.SignalAndWait(); foreach (var t in threads) t.Join();
static class Native
{
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] static extern UIntPtr SetThreadAffinityMask(IntPtr t, UIntPtr mask);
    internal static UIntPtr Pin(int cpu) { var prev = SetThreadAffinityMask(GetCurrentThread(), (UIntPtr)(1 << cpu)); if (prev == UIntPtr.Zero) throw new Exception("pin"); return prev; }
    internal static void Restore(UIntPtr prev) => SetThreadAffinityMask(GetCurrentThread(), prev);
}
