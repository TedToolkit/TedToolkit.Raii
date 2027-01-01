using TedToolkit.Raii;
using static System.Diagnostics.Stopwatch;

internal static partial class Program
{
    static void Pulse(string dir, Subject[] subjects, int rounds, bool extended)
    {
        using var csv = File.CreateText(Path.Combine(dir, "pulse.csv"));
        csv.WriteLine("input,id,round,ns,bytes");
        string[] patterns = ["A","B","AB","BA","AABB","AAAB","ABBB","AAB","ABBAA","AAABBAB",
            "AABABBAB","AABBBABABABAABB","AAAAAAAABBBBBBBB","ABBABABBAABABBAABBBABABABBAABAA","Shuffle"];
        foreach (var subject in subjects)
        {
            var call = Dispatch.Select(Enum.Parse<Policy>(subject.Id),Api.Count);
            foreach (string pattern in patterns) Time(pattern, 32, false);
            if (extended)
                for (int length = 1; length < 32; length++) Time("BA",length,true);

            void Time(string pattern, int n, bool prefix)
            {
                string shape = prefix ? "Tail"+n : pattern;
                var items = new IRaiiGuard[n];
                var head = new IRaiiGuard[1];
                var rng = new Random(173);
                for (int round = -5; round < rounds; round++)
                {
                    long elapsed = 0, bytes = 0;
                    const int reps = 48;
                    for (int j = 0; j < reps; j++)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            bool sync = pattern == "Shuffle" ? i < 16 : pattern[i % pattern.Length] == 'A';
                            items[i] = sync ? RaiiGuard.Defer(static () => {}) : AsyncRaiiGuard.Defer(static () => default);
                        }
                        if (pattern == "Shuffle") rng.Shuffle(items);
                        var owner = subject.Create();
                        if (prefix)
                        {
                            head[0] = RaiiGuard.Defer(static () => {});
                            if (call(owner,head) != 1) throw new Exception("Prefix");
                        }
                        long a = GC.GetAllocatedBytesForCurrentThread();
                        long start = GetTimestamp();
                        int count = call(owner, items);
                        elapsed += GetTimestamp() - start;
                        bytes += GC.GetAllocatedBytesForCurrentThread() - a;
                        owner.DisposeAsync().GetAwaiter().GetResult();
                        if (count != n || (prefix && !head[0].IsDisposed)) throw new Exception(shape);
                        foreach (var guard in items) if (!guard.IsDisposed) throw new Exception(shape);
                    }
                    if (round >= 0) csv.WriteLine($"{shape},{subject.Id},{round},{elapsed*Ns/reps:F4},{bytes/(double)reps:F4}");
                }
            }
        }
    }
}
