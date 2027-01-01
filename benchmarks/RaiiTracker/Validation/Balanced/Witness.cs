using System.Runtime.CompilerServices;
using TedToolkit.Raii;

// Exceptional usage probe. The original guard loses its last caller root while an
// interface getter runs inside a chunk. No timing or GC outcome is asserted here.
internal static class Witness
{
    private sealed class Probe : RaiiGuard, IRaiiGuard
    {
        internal Action? Getter;
        bool IRaiiGuard.IsDisposed { get { Getter?.Invoke(); return IsDisposed; } }
        protected override void Exit() { }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Fill(IRaiiGuard[] items)
    {
#pragma warning disable TAL004 // Deliberately remove the last owner to observe collection inside the call.
        var first = new Probe();
#pragma warning restore TAL004
        items[0] = first;
        return new WeakReference(first);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Retained(Policy p)
    {
        using var second = new Probe();
        using var last = new Probe();
        IRaiiGuard[] input = [last, second, last];
        WeakReference weak = Fill(input);
        bool? alive = null;
        second.Getter = () =>
        {
            input[0] = last;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            alive = weak.IsAlive;
        };
        AsyncRaiiGuard owner = p switch
        {
            Policy.B => new RaiiTracker(false),
            Policy.E1 => new E1Tracker(false),
            Policy.E21 => new E21Tracker(false),
            Policy.E22 => new E22Tracker(false),
            Policy.E23 => new E23Tracker(false),
            Policy.E3 => new E3Tracker(false),
            Policy.E5 => new E5Tracker(false),
            Policy.E6 => new E6Tracker(false),
            _ => throw new ArgumentOutOfRangeException()
        };
        switch (owner)
        {
            case RaiiTracker t: t.TrackRange(input); break;
            case E1Tracker t: t.TrackRange(input); break;
            case E21Tracker t: t.TrackRange(input); break;
            case E22Tracker t: t.TrackRange(input); break;
            case E23Tracker t: t.TrackRange(input); break;
            case E3Tracker t: t.TrackRange(input); break;
            case E5Tracker t: t.TrackRange(input); break;
            case E6Tracker t: t.TrackRange(input); break;
        }
        second.Getter = null;
        owner.DisposeAsync().GetAwaiter().GetResult();
        return alive ?? throw new Exception("Getter missing");
    }

    internal static void Run(string dir)
    {
        using var file = File.CreateText(Path.Combine(dir, "Witness.csv"));
        file.WriteLine("policy,alive,attempts");
        foreach (Policy p in Enum.GetValues<Policy>().Where(x=>x is not (Policy.C or Policy.D4)))
        {
            int count=0;
            for(int i=0;i<5;i++) if(Retained(p)) count++;
            file.WriteLine($"{p},{count},5");
        }
    }
}
