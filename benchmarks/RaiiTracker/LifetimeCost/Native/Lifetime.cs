using System.Diagnostics;
using TedToolkit.Raii;
using static System.Diagnostics.Stopwatch;

internal static partial class Program
{
    sealed class Plain : RaiiGuard { protected override void Exit() { } }
    static readonly int[] Sizes = [0,1,4,16,32,33,64,128,256,512,1024,2048,4096,8192,16384];
    static readonly double Ns = 1e9 / Frequency;

    // Reverse adjacent rounds, rotate the first subject and use the same children type.
    static IEnumerable<Subject> Order(Subject[] subjects, int r)
    {
        for (int i = 0; i < subjects.Length; i++)
            yield return subjects[((r % 2 == 0 ? i : subjects.Length - 1 - i) + (r + 100) / 2) % subjects.Length];
    }

    static void Cycle(string dir, Subject[] subjects, int rounds)
    {
        using var file = File.CreateText(Path.Combine(dir, "cycle.csv"));
        file.WriteLine("size,policy,round,ns,track,dispose,bytes");
        foreach (int n in Sizes)
        {
            int groups = Math.Clamp(16384 / Math.Max(n, 1), 2, 2048);
            var guards = new RaiiGuard[groups * n];
            for (int r = -5; r < rounds; r++)
            foreach (var s in Order(subjects, r))
            {
                for (int i = 0; i < guards.Length; i++) guards[i] = new Plain();
                long track = 0, release = 0, bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = GetTimestamp();
                for (int i = 0; i < groups; i++)
                {
                    var owner = s.Create();
                    long t = GetTimestamp();
                    if (n != 0) s.Add(owner, guards, i * n, (i + 1) * n);
                    long d = GetTimestamp();
                    owner.DisposeAsync().GetAwaiter().GetResult();
                    track += d - t;
                    release += GetTimestamp() - d;
                }
                long ticks = GetTimestamp() - start;
                bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                foreach (var g in guards) if (!g.IsDisposed) throw new Exception(s.Id);
                if (r >= 0)
                    file.WriteLine($"{n},{s.Id},{r},{ticks*Ns/groups:F3},{track*Ns/groups:F3},{release*Ns/groups:F3},{(double)bytes/groups:F3}");
            }
        }
    }

    static void Drain()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // Include child construction, handle churn and natural collections. Keep one
    // array alive at a time. Charge forced end-of-window reclamation separately.
    static void Stress(string dir, Subject[] subjects, int windows, int items)
    {
        using var file = File.CreateText(Path.Combine(dir, "stress.csv"));
        file.WriteLine("size,policy,round,ns,drainedNs,bytes,gen0,gen1,gen2,retained,workingSet");
        using var process = Process.GetCurrentProcess();
        foreach (int n in new[]{32,128,4096,16384})
        {
            var guards = new RaiiGuard[n];
            for (int r = -1; r < windows; r++)
            foreach (var s in Order(subjects, r))
            {
                Drain();
                long heap = GC.GetTotalMemory(false);
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = GetTimestamp();
                for (int j = 0; j < items; j += n)
                {
                    var owner = s.Create();
                    for (int k = 0; k < n; k++) guards[k] = new Plain();
                    s.Add(owner, guards, 0, n);
                    owner.DisposeAsync().GetAwaiter().GetResult();
                    if (!guards[0].IsDisposed || !guards[^1].IsDisposed) throw new Exception(s.Id);
                }
                long ticks = GetTimestamp() - start;
                bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                g0 = GC.CollectionCount(0) - g0;
                g1 = GC.CollectionCount(1) - g1;
                g2 = GC.CollectionCount(2) - g2;
                Array.Clear(guards);
                Drain();
                long drained = GetTimestamp() - start;
                long retained = GC.GetTotalMemory(false) - heap;
                process.Refresh();
                if (r >= 0)
                    file.WriteLine($"{n},{s.Id},{r},{ticks*Ns/items:F3},{drained*Ns/items:F3},{(double)bytes/items:F3},{g0},{g1},{g2},{retained},{process.WorkingSet64}");
            }
        }
    }

    static void Grid(string dir, Subject[] subjects, int rounds)
    {
        using var file = File.CreateText(Path.Combine(dir, "grid.csv"));
        file.WriteLine("input,policy,round,ns,bytes");
        foreach (string shape in new[]{"Plain","P16x1","P1x4","P16x4","P16x32","ABCCCC","Period3"})
        foreach (var api in Enum.GetValues<Api>())
        {
            string name = $"{api}_{shape}";
            var runs = subjects.Where(s => s.Id != "Development").ToArray();
            var grid = runs.ToDictionary(s => s.Id, s => new Registration(name,s.Id));
            for (int r = -3; r < rounds; r++)
            foreach (var s in Order(runs, r))
            {
                var (ticks, bytes) = grid[s.Id].Block();
                if (r >= 0) file.WriteLine($"{name},{s.Id},{r},{ticks*Ns/Registration.N:F4},{bytes/(double)Registration.N:F3}");
            }
        }
    }
}
