using System.Runtime.CompilerServices;
using TedToolkit.Raii;

// Move the last user root into an earlier slot. Observe it while reading the
// very next item, including immediately after the 2nd and 4th consecutive misses.
using var file=File.CreateText(Path.Combine(args.Single(),"Transitions.csv"));
file.WriteLine("policy,miss,alive,attempts");
foreach (var policy in Enum.GetValues<Policy>().Where(x=>x!=Policy.C))
foreach (int miss in new[]{1,2,3,4,5,8,16,31,32,33})
{
    int count=0;
    for(int i=0;i<5;i++) if(Observe(policy,miss)) count++;
    file.WriteLine($"{policy},{miss},{count},5");
}

[MethodImpl(MethodImplOptions.NoInlining)]
static WeakReference Install(IRaiiGuard[] items,int index)
{
#pragma warning disable TAL004 // The test deliberately relinquishes its last strong reference.
    var forgotten=new Probe();
#pragma warning restore TAL004
    items[index]=forgotten;
    return new WeakReference(forgotten);
}

[MethodImpl(MethodImplOptions.NoInlining)]
static bool Observe(Policy p,int miss)
{
#pragma warning disable TAL004 // Synchronously join DisposeAsync below to avoid a state machine in this liveness probe.
    var owner=Calls.Owner(p,false);
#pragma warning restore TAL004
    using var prior=new Probe();
    using var current=new Probe();
    IRaiiGuard[] items=new IRaiiGuard[miss+2];
    Array.Fill(items,prior);
    var weak=Install(items,miss-1);
    items[miss]=current;
    bool? alive=null;
    current.OnRead=()=>
    {
        items[miss-1]=prior;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        alive=weak.IsAlive;
    };
    try
    {
        if(!Calls.Try(owner,items,out int count) || count!=items.Length) throw new Exception("Bad registration");
    }
    finally
    {
        current.OnRead=null;
        owner.DisposeAsync().GetAwaiter().GetResult();
    }
    return alive ?? throw new Exception("Getter was skipped");
}

sealed class Probe : RaiiGuard, IRaiiGuard
{
    internal Action? OnRead;
    bool IRaiiGuard.IsDisposed { get { OnRead?.Invoke(); return IsDisposed; } }
    protected override void Exit() { }
}
