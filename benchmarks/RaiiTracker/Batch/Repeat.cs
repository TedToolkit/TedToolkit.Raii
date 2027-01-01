using System.Diagnostics;
using System.Runtime.InteropServices;

// Reuse the same four workers across policies. Keep both barriers inside each sample.
// These paired timings supplement BDN when process scheduling dominates short batches.
internal static class Repeat
{
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern UIntPtr SetThreadAffinityMask(IntPtr thread, UIntPtr mask);

    internal static void Pin(int cpu)
    {
        if (OperatingSystem.IsWindows() && SetThreadAffinityMask(GetCurrentThread(), (UIntPtr)(1 << cpu)) == 0)
            throw new InvalidOperationException($"CPU {cpu} unavailable");
    }

    internal static void Run(string folder)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessorCount < 9)
            throw new PlatformNotSupportedException("The pinned cross-check needs Windows CPUs 0,2,4,6,8");
        Pin(0);
        using var file = new StreamWriter(Path.Combine(folder, "Repeat.csv"));
        file.WriteLine("scenario,size,finalizer,policy,round,ns,bytes");
        var workers = new Contention { PinThreads = true };
        var cycles = new Cycles();
        var policies = Enum.GetValues<Policy>();
        workers.Start();
        try
        {
            foreach (var scenario in new[] { "Lifetime","Shared","Independent" })
            foreach (int size in new[] { 32,4096 })
            {
                cycles.Size = workers.Size = size;
                for (int round = -3; round < 12; round++)
                for (int i = 0; i < policies.Length; i++)
                {
                    var policy = policies[(i + (round + 12) * 5) % policies.Length];
                    cycles.Policy = workers.Policy = policy;
                    if (scenario != "Lifetime") workers.Prepare();
                    long bytes = GC.GetTotalAllocatedBytes(true);
                    long start = Stopwatch.GetTimestamp();
                    if (scenario == "Lifetime") cycles.Lifetime();
                    else if (scenario == "Shared") workers.Shared();
                    else workers.Independent();
                    long elapsed = Stopwatch.GetTimestamp() - start;
                    bytes = GC.GetTotalAllocatedBytes(true) - bytes;
                    if (scenario != "Lifetime") workers.Cleanup();
                    if (round >= 0)
                        file.WriteLine($"{scenario},{size},on,{policy},{round},{elapsed*1e9/Stopwatch.Frequency/16384:F5},{bytes/16384d:F5}");
                }
                file.Flush();
            }
        }
        finally { workers.Shutdown(); }
    }
}
