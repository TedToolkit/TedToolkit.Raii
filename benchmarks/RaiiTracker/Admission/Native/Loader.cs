#if !NATIVE
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using TedToolkit.Raii;

public sealed class Plugin : RaiiGuard
{
    public Plugin() : base(false) {}
    protected override void Exit() {}
}
public sealed class PluginAsync : AsyncRaiiGuard
{
    public PluginAsync() : base(false) {}
    protected override ValueTask ExitAsync()=>default;
}

internal static class Loader
{
    private sealed class Generic<T> : RaiiGuard
    {
        public Generic() : base(false) {}
        protected override void Exit() {}
    }
    private sealed class Bad : IRaiiGuard
    {
        public bool IsDisposed => throw new InvalidOperationException("Invalid getter");
    }
    private sealed class Callback(Action action) : AsyncRaiiGuard, IRaiiGuard
    {
        bool IRaiiGuard.IsDisposed { get { action(); return true; } }
        protected override ValueTask ExitAsync()=>default;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Load(IRaiiGuard[] items,string name)
    {
        var ctx=new AssemblyLoadContext("lab",true);
        var assembly=ctx.LoadFromAssemblyPath(typeof(Plugin).Assembly.Location);
        var type=assembly.GetType(name=="async"?nameof(PluginAsync):nameof(Plugin),true)!;
        if(name=="generic")type=typeof(Generic<>).MakeGenericType(type);
        var guard=(IRaiiGuard)Activator.CreateInstance(type)!;
        if(!type.IsCollectible || Probe.Stable(type.TypeHandle.Value,guard))throw new Exception("Invalid flag "+name);
        items[0]=items[1]=guard;
        var weak=new WeakReference(ctx,true);
        ctx.Unload();
        return weak;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Collect(WeakReference ctx)
    {
        for(int j=0;j<8 && ctx.IsAlive;j++){GC.Collect();GC.WaitForPendingFinalizers();}
        return !ctx.IsAlive;
    }

    internal static void Run(string dir)
    {
        using var file=File.CreateText(Path.Combine(dir,"loader.csv"));
        file.WriteLine("policy,shape,during,after");
        foreach(var id in Cases.Ids)
        {
        // Force the validation loop through tier promotion before observing liveness.
        var warm=new Cases.Input("DeepPair");
        var x=warm.Create();
        var call=x.Select(id);
        for(int i=0;i<768;i++)
        {
            var w=Calls.Owner(id,false);
            warm.Fill(x);
            call(w,x);
            w.DisposeAsync().GetAwaiter().GetResult();
            if(i==511)Thread.Sleep(45);
        }
        foreach(var shape in new[]{"sync","async","generic"})
        {
            var items=new IRaiiGuard[4];
            var weak=Load(items,shape);
            bool during=false;
            var owner=Calls.Owner(id,false);
            void Replace()
            {
                items[0]=items[1]=items[3]=new Bad();
                during=Collect(weak);
                if(!Calls.Try(owner,[owner],out int n) || n!=1)throw new Exception("Reentry");
            }
            // Use the opposite family so that the callback cannot evict the entry.
            items[2]=shape=="async"?new SyncCallback(Replace):new Callback(Replace);
            int count=-1;
            try{Calls.Try(owner,items,out count);throw new Exception("Accepted invalid");}
            catch(ArgumentException ex) when(ex.ParamName=="guards" && count==3){}
            owner.DisposeAsync().GetAwaiter().GetResult();
            bool after=Collect(weak);
            file.WriteLine($"{id},{shape},{during},{after}");
            if(!after)throw new Exception($"Retained {id}/{shape}");
        }
        }
    }
    private sealed class SyncCallback(Action action) : RaiiGuard, IRaiiGuard
    {
        bool IRaiiGuard.IsDisposed { get { action(); return true; } }
        protected override void Exit() {}
    }
}
#endif
