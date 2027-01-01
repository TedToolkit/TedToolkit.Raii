using System.Reflection.Emit;
using System.Reflection;
using TedToolkit.Raii;

Probe.Check(false);
using var output=File.CreateText(Path.Combine(args[0],"Probes.csv"));
using var injected=File.CreateText(Path.Combine(args[0],"Collision.csv"));
output.WriteLine("policy,input,plain,classes,parent,cache,hit,observe,exit");
injected.WriteLine("policy,family,prefix,outcome");
foreach(var id in Cases.Ids)
{
    foreach(var name in Cases.Names())
    {
        Audit.FastCount=Audit.Classes=Audit.Parents=Audit.Cache=Audit.Hits=Audit.Observed=Audit.Conflict=0;
        var input=new Cases.Input(name);
        var x=input.Create();
        input.Fill(x);
        var owner=Calls.Owner(id,false);
        x.Select(id)(owner,x);
        output.WriteLine($"{id},{name},{Audit.FastCount},{Audit.Classes},{Audit.Parents},{Audit.Cache},{Audit.Hits},{Audit.Observed},{Audit.Conflict}");
        owner.DisposeAsync().GetAwaiter().GetResult();
        x.Verify();
    }

    // A1 deliberately keeps the old owner alive. Reuse of that live
    // identity is impossible. Its liveness is measured by Loader instead.
    if(id==Policy.A1)continue;
    foreach(bool sync in new[]{true,false})
    foreach(int prefix in new[]{1,2,3})
    {
        // Use a real collectible grandchild so a parent shortcut cannot mask
        // the stale-key fault. The negative control must reproduce the bypass.
        var builder=AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Witness"),AssemblyBuilderAccess.RunAndCollect);
        var type=builder.DefineDynamicModule("m").DefineType("Child",TypeAttributes.Public,
            sync?typeof(User):typeof(Other)).CreateType();
        var value=(IRaiiGuard)Activator.CreateInstance(type)!;
        if(!type.IsCollectible || Probe.Stable(type.TypeHandle.Value,value))throw new Exception("Collectible");
        var invalid=new Bad();
        var items=Enumerable.Repeat(value,prefix).Append(invalid).ToArray();
        var owner=Calls.Owner(id,false);
        Audit.Alias=type.TypeHandle.Value;
        int n=-1;
        string outcome;
        try
        {
            Calls.Try(owner,items,out n);
            if(id!=Policy.U1R || invalid.Reads!=1)throw new Exception("Unexpected acceptance "+id);
            outcome="bypass";
        }
        catch(ArgumentException e) when(e.ParamName=="guards" && n==prefix && invalid.Reads==0 && id!=Policy.U1R)
        {
            outcome="reject";
        }
        finally{Audit.Alias=0;owner.DisposeAsync().GetAwaiter().GetResult();}
        injected.WriteLine($"{id},{(sync?"sync":"async")},{prefix},{outcome}");
    }
}

public class User : RaiiGuard { protected override void Exit() {} }
public class Other : AsyncRaiiGuard { protected override ValueTask ExitAsync()=>default; }
internal sealed class Bad : IRaiiGuard
{
    public int Reads;
    public bool IsDisposed { get {Reads++; return true;} }
}

internal static class Audit
{
    internal static nint Alias;
    internal static int FastCount,Classes,Parents,Cache,Hits,Observed,Conflict;
    internal static IRaiiGuard Fast(IRaiiGuard x){FastCount++;return x;}
    internal static bool Sync(IRaiiGuard x){Classes++;return x is RaiiGuard;}
    internal static bool Async(IRaiiGuard x){Classes++;return x is AsyncRaiiGuard;}
    internal static int Parent(nint key,object root)
    {
        int kind=Probe.Parent(key,root);
        Parents+=kind==1?1:2;
        return kind;
    }
    internal static nint Observe(nint key){Observed++;return key;}
    internal static bool Match(nint key,nint slot,object item)
    {
        Cache++;
        bool hit=(item is Bad ? Alias : key)==slot;
        if(hit) Hits++;
        return hit;
    }
}
