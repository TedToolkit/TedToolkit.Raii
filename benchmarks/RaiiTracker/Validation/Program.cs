using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TedToolkit.Raii;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 4) throw new ArgumentException("stage mode profile output");
var (stage, mode, profile, dir) = (args[0],args[1],args[2],args[3]);
bool native = !RuntimeFeature.IsDynamicCodeSupported;
if (native != (profile == "native") || GCSettings.IsServerGC != (mode == "server")) throw new Exception("Bad execution mode");
var cfg = GC.GetConfigurationVariables();
var heaps = cfg.TryGetValue("HeapCount", out var count) ? Convert.ToInt32(count) : 0;
if (!native && heaps != (mode == "server" ? 4 : 1)) throw new Exception("Unexpected heap count");
if (!native && (Environment.GetEnvironmentVariable("DOTNET_TieredPGO") != (profile == "on" ? "1" : "0") ||
    Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != (profile == "flat" ? "0" : "1"))) throw new Exception("Wrong JIT flags");
var info = $"{Environment.Version} {RuntimeInformation.ProcessArchitecture} {mode} heaps={heaps} {profile} native={native}";
Console.WriteLine(info);
File.WriteAllText(Path.Combine(dir,stage+".env"),info);
switch(stage)
{
    case "Pairs": Study.Run(dir); break;
    case "Check": Checks.Run(); break;
#if !NATIVE
    case "Bdn": Bdn.Run(dir); break;
#endif
    default: throw new ArgumentException(stage);
}

internal static class Study
{
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern UIntPtr SetThreadAffinityMask(IntPtr thread, UIntPtr mask);
    internal static IEnumerable<(string,int)> Cases()
    {
        foreach (string shape in new[]{"Sync","Async","Mixed"})
            foreach (int n in new[]{1,2,3,4,8,16,32}) yield return (shape,n);
        foreach (int n in new[]{1,2,3,4,8,16,32,33,64,128,4096}) yield return ("Array",n);
        foreach (string shape in new[]{"State","From","Random","Grouped","Types1","Types2","Types4","Types8","Types16","Types32"})
            yield return (shape,32);
    }
    internal static void Run(string dir)
    {
        if (OperatingSystem.IsWindows() && Environment.ProcessorCount > 4 &&
            SetThreadAffinityMask(GetCurrentThread(), (UIntPtr)16) == 0) throw new Exception("Affinity");
        using var log = File.CreateText(Path.Combine(dir,"Pairs.csv"));
        log.WriteLine("shape,n,enabled,policy,round,ns,bytes");
        var policies = Enum.GetValues<Policy>();
        // First registration on an empty per-thread cache, before warming any owner.
        // B and C share the tracker, so C's cold result is deliberately omitted.
        var cold = new Data("Mixed",32);
        foreach (var p in policies.Where(p => p != Policy.C))
            Measure(cold, cold.Select(p), p, "Cold",32,true,0,1,log);
        // Warm shared registration cores and allow queued Tier1 work to run.
        foreach (var p in policies)
        foreach (string shape in new[]{"Mixed","Types4","State","Array"})
        {
            var data = new Data(shape,32);
            Measure(data,data.Select(p),p,shape,32,true,-1,256,log);
        }
        Thread.Sleep(100);
        foreach (var (shape,n) in Cases())
        {
            var data = new Data(shape,n);
            var calls = policies.Select(data.Select).ToArray();
            int repeat = Math.Max(1, 1536 / n);
            foreach (bool enabled in new[]{true,false})
            {
                // Ten rotations place every policy at every position once.
                for (int round=-3; round<10; round++)
                {
                    for (int j=0;j<policies.Length;j++)
                    {
                        int k=(j+round+10)%policies.Length;
                        Measure(data,calls[k],policies[k],shape,n,enabled,round,repeat,log);
                    }
                    if (round==-1 && data.Direct && enabled) Thread.Sleep(8);
                }
            }
            log.Flush();
        }
    }
    private static void Measure(Data data, Register call, Policy p, string shape, int n, bool enabled, int round, int repeat, StreamWriter output)
    {
        long ticks=0, allocated=0;
        for(int i=0; i<repeat; i++)
        {
            var owner=Calls.Owner(p,enabled);
            data.Prepare(!data.Direct && p==Policy.C);
            long b=GC.GetAllocatedBytesForCurrentThread();
            long start=Stopwatch.GetTimestamp();
            call(owner,data);
            ticks+=Stopwatch.GetTimestamp()-start;
            allocated+=GC.GetAllocatedBytesForCurrentThread()-b;
            owner.DisposeAsync().GetAwaiter().GetResult();
            data.Verify();
        }
        if(round>=0) output.WriteLine($"{shape},{n},{enabled},{p},{round},{ticks*1e9/Stopwatch.Frequency/(n*repeat):F6},{(double)allocated/(n*repeat):F6}");
    }
}
