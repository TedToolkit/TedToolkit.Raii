using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using TedToolkit.Raii;

if (GCSettings.IsServerGC!=(args[0]=="server")) throw new Exception("GC");
using var report=File.CreateText(Path.Combine(args[1],"layout.csv"));
report.WriteLine("policy,object,round,allocations,bytes,expected,unloaded");
var library=typeof(RaiiGuard).Assembly;
foreach(string id in args[2].Split(','))
{
    var type=library.GetType("TedToolkit.Raii."+(id=="B"?"Raii":id)+"Tracker",true)!;
    var owner=type.GetField("_entries",BindingFlags.NonPublic|BindingFlags.Instance)!.FieldType;
    var weak=Probe(type);
    for(int attempt=0;attempt<12 && weak.IsAlive;attempt++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
    if(weak.IsAlive)throw new Exception("Load context retained by "+id);
    foreach(var t in new[]{type,owner})
    {
        int expected=t==type?(IntPtr.Size==8?40:24):4*IntPtr.Size;
        int matches=0;
        for(int round=0;round<7;round++)
        {
            long bytes=Measure(t);
            report.WriteLine($"{id},{(t==type?"Tracker":"Owner")},{round},4096,{bytes},{4096*expected},true");
            if(bytes<4096*expected)throw new Exception("Layout "+id);
            if(bytes==4096*expected)matches++;
        }
        // A real field increase would be present on every independent sample.
        if(matches<5) throw new Exception($"Layout {id} exact samples {matches}");
    }
}

[MethodImpl(MethodImplOptions.NoInlining)]
static long Measure(Type type)
{
    long start=GC.GetAllocatedBytesForCurrentThread();
    for(int i=0;i<4096;i++)GC.SuppressFinalize(RuntimeHelpers.GetUninitializedObject(type));
    return GC.GetAllocatedBytesForCurrentThread()-start;
}

[MethodImpl(MethodImplOptions.NoInlining)]
static WeakReference Probe(Type type)
{
    var context=new AssemblyLoadContext("guard",isCollectible:true);
    var loaded=context.LoadFromAssemblyPath(Assembly.GetExecutingAssembly().Location);
    var guardType=loaded.GetType(nameof(TransientGuard),true)!;
    var tracker=(AsyncRaiiGuard)Activator.CreateInstance(type)!;
    var register=type.GetMethod("TryTrackRange")!.CreateDelegate<Range>(tracker);
    var values=Enumerable.Range(0,64).Select(_=>(IRaiiGuard)Activator.CreateInstance(guardType)!).ToArray();
    if(!register(values,out int count)||count!=64)throw new Exception(type.Name);
    tracker.DisposeAsync().GetAwaiter().GetResult();
    if(values.Any(g=>!g.IsDisposed))throw new Exception("Missing cleanup");
    context.Unload();
    return new WeakReference(context);
}

internal delegate bool Range(ReadOnlySpan<IRaiiGuard> values,out int count);
public sealed class TransientGuard : RaiiGuard
{
    protected override void Exit() { }
}
