using System.Diagnostics;
using System.Runtime.InteropServices;
using BenchmarkDotNet.Attributes;
using TedToolkit.Raii;

public enum Choice { Single, B, C, D3, D4 }
public enum Shape { Sync, Async, Mixed, Array, Span, Collection, Interface, Try }
internal delegate void Register(AsyncRaiiGuard tracker, Children items);

internal sealed class Children(int size)
{
    internal readonly RaiiGuard[] Sync = new RaiiGuard[size];
    internal readonly AsyncRaiiGuard[] Async = new AsyncRaiiGuard[size];
    internal readonly IRaiiGuard[] Guards = new IRaiiGuard[size];

    internal void Prepare(Shape shape)
    {
        for (int i = 0; i < Guards.Length; i++)
        {
            if (shape == Shape.Sync || (shape != Shape.Async && i % 2 == 0))
                Guards[i] = Sync[i] = RaiiGuard.Defer(static () => { });
            else
                Guards[i] = Async[i] = AsyncRaiiGuard.Defer(static () => default);
        }
    }

    internal void Verify()
    {
        foreach (var guard in Guards)
            if (!guard.IsDisposed) throw new Exception("Missing cleanup");
    }

    internal static AsyncRaiiGuard Owner(Choice choice, bool enabled) => choice switch
    {
        Choice.D3 => new D3Tracker(enabled),
        Choice.D4 => new D4Tracker(enabled),
        _ => new RaiiTracker(enabled)
    };
}

public class DirectCalls
{
    public const int Count = 24576; // Divisible by every arity including three.
    [Params(1,2,3,4,8,16,32)] public int Arity { get; set; }
    [Params(Shape.Sync,Shape.Async,Shape.Mixed)] public Shape Kind { get; set; }
    [ParamsAllValues] public Choice Policy { get; set; }
    private Register call = null!;
    private Children children = null!;

    [GlobalSetup]
    public void Setup()
    {
        call = Direct.Select(Kind, Arity, Policy);
        children = new(Arity);
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public void Lifetime()
    {
        for (int i = 0; i < Count; i += Arity)
        {
            var owner = Children.Owner(Policy, true);
            children.Prepare(Kind);
            call(owner, children);
            owner.DisposeAsync().GetAwaiter().GetResult();
        }
        GC.KeepAlive(children);
    }

    [GlobalCleanup]
    public void Verify() => children.Verify();
}

internal static class Timing
{
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern UIntPtr SetThreadAffinityMask(IntPtr thread, UIntPtr mask);
    internal static void Pin()
    {
        if (OperatingSystem.IsWindows() && Environment.ProcessorCount > 4 &&
            SetThreadAffinityMask(GetCurrentThread(), (UIntPtr)16) == 0)
            throw new InvalidOperationException("Unable to pin CPU 4");
    }

    internal static void Pairs(string folder)
    {
        Pin();
        using var file = File.CreateText(Path.Combine(folder,"Pairs.csv"));
        file.WriteLine("shape,arity,finalizer,policy,round,ns,bytes,cycle");
        foreach (bool enabled in new[] { true, false })
        foreach (var kind in Enum.GetValues<Shape>())
        {
            int[] sizes = kind <= Shape.Mixed ? [1,2,3,4,8,16,32] : [4,32];
            Choice[] choices = kind <= Shape.Mixed ? Enum.GetValues<Choice>() :
                kind == Shape.Interface ? [Choice.B, Choice.D4] : [Choice.B, Choice.D3, Choice.D4];
            foreach (int n in sizes)
            {
                int iterations = kind == Shape.Interface ? 16 : 15;
                for (int round = -5; round < iterations; round++)
                for (int j = 0; j < choices.Length; j++)
                {
                    var choice = choices[(round + j + 30) % choices.Length];
                    var call = Direct.Select(kind, n, choice);
                    var input = new Children(n);
                    long ticks = 0, bytes = 0;
                    const int count = 3072;
                    long cycle = Stopwatch.GetTimestamp();
                    for (int i = 0; i < count; i += n)
                    {
                        var owner = Children.Owner(choice, enabled);
                        input.Prepare(kind);
                        long b = GC.GetAllocatedBytesForCurrentThread();
                        long start = Stopwatch.GetTimestamp();
                        call(owner, input);
                        ticks += Stopwatch.GetTimestamp() - start;
                        bytes += GC.GetAllocatedBytesForCurrentThread() - b;
                        owner.DisposeAsync().GetAwaiter().GetResult();
                        input.Verify();
                    }
                    cycle = Stopwatch.GetTimestamp() - cycle;
                    if (round >= 0)
                    {
                        double scale = 1e9 / Stopwatch.Frequency / count;
                        file.WriteLine($"{kind},{n},{enabled},{choice},{round},{ticks * scale:F6},{bytes / (double)count:F6},{cycle * scale:F6}");
                    }
                }
                file.Flush();
            }
        }
    }
}
