using TedToolkit.Raii;

Probe.Check(false);
TransitionChecks.Run(args[0]);
using var output=File.CreateText(Path.Combine(args[0],"Probes.csv"));
output.WriteLine("policy,input,plain,classes,getType,cache,hit,observe,route");
foreach(bool dynamicCode in new[]{true,false})
foreach(var id in Cases.Ids)
foreach(var name in Cases.Names())
{
    Audit.Dynamic=dynamicCode;
    Audit.FastCount=Audit.Classes=Audit.Reads=Audit.Cache=Audit.Hits=Audit.Observed=0;
    var input=new Cases.Input(name);
    var data=input.Create();
    input.Fill(data);
    var owner=Calls.Owner(id,false);
    data.Select(id)(owner,data);
    output.WriteLine($"{id},{name},{Audit.FastCount},{Audit.Classes},{Audit.Reads},{Audit.Cache},{Audit.Hits},{Audit.Observed},{(dynamicCode?"jit":"aot")}");
    if(name=="Plain" && Audit.Reads!=0)throw new Exception("GetType on Defer");
    if(!dynamicCode && (id is Policy.H2 or Policy.J8) && Audit.Reads!=0)throw new Exception("AOT identity access");
    if(name=="ABThenPair" && (id is Policy.J2 or Policy.J3 or Policy.J4 or Policy.J5) &&
        (Audit.Classes!=4 || Audit.Hits!=29))throw new Exception("Unexpected reseed "+id);
    if(name=="P1x32" && id==Policy.J2 && Audit.Reads!=4)throw new Exception("Exit moved");
    owner.DisposeAsync().GetAwaiter().GetResult();
    data.Verify();
}

internal static class Audit
{
    internal static bool Dynamic;
    internal static int FastCount,Classes,Reads,Cache,Hits,Observed;
    internal static IRaiiGuard Fast(IRaiiGuard x){FastCount++;return x;}
    internal static bool Sync(IRaiiGuard x){Classes++;return x is RaiiGuard;}
    internal static bool Async(IRaiiGuard x){Classes++;return x is AsyncRaiiGuard;}
    internal static Type Read(IRaiiGuard x){Reads++;return x.GetType();}
    internal static bool Same(Type? x, Type y){Observed++;return ReferenceEquals(x,y);}
    private static bool Record(bool match){Cache++;if(match)Hits++;return match;}
    internal static bool Match(nint key,nint slot)=>Record(key==slot);
    internal static bool Match(Type key,Type? slot)=>Record(ReferenceEquals(key,slot));
    internal static bool Match(RuntimeTypeHandle key,RuntimeTypeHandle slot)=>Record(key.Equals(slot));
}
