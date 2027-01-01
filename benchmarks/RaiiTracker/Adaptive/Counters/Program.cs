using TedToolkit.Raii;

// Measure executed source decisions on a separate build. JIT guards are counted
// independently by the debugger against the unmodified benchmark assembly.
Directory.SetCurrentDirectory(args[0]);
using var rows=File.CreateText("Decisions.csv");
rows.WriteLine("policy,input,plainTests,keyTests,extraKeyTests,keyHits,syncTests,asyncTests,total,sequence");
using var worst=File.CreateText("Search.csv");
worst.WriteLine("policy,alphabet,tested,maxKeyMisses,missSequence,maxKeyAndBaseTests,testSequence");
var cases=new Dictionary<string,string>(Sequences.Cases)
{
    ["Plain"]="Xx", ["DeepS16"]="E", ["DeepA16"]="e", ["DeepMix"]="Ee"
};
var pool="ABCDEabcdeXx".ToDictionary(x=>x,Sequences.Create);
foreach(var value in pool.Values)Dispose(value);
var items=new IRaiiGuard[32];
var poly=Slot<int>.Make().Concat(Slot<long>.Make()).ToArray();
if(poly.Select(x=>x.GetType()).Distinct().Count()!=32)throw new Exception("Diversity");
foreach(var item in poly)Dispose(item);
cases.Add("Poly","32 distinct sync classes");
foreach(var (name,create,register) in Matrix.All)
{
    var tracker=create();
    void Test(string word)
    {
        if(word==cases["Poly"])poly.CopyTo(items,0);
        else for(int i=0;i<32;i++)items[i]=pool[word[i%word.Length]];
        Meter.Reset();
        if(!register(tracker,items,out int count)||count!=32)throw new Exception(name);
        if(name!="B" && Meter.Exact!=64-items.Count(x=>ReferenceEquals(x,pool['X'])))throw new Exception("Skipped ordinary "+name);
        if(name!="B" && Meter.S+Meter.Hits!=items.Count(x=>x!=pool['X']&&x!=pool['x']))throw new Exception("Lost classification "+name);
    }
    foreach(var (label,word) in cases)
    {
        Test(word);
        rows.WriteLine($"{name},{label},{Meter.Exact},{Meter.Keys},{Meter.Extra},{Meter.Hits},{Meter.S},{Meter.A},{Meter.Exact+Meter.Keys+Meter.Extra+Meter.S+Meter.A},{word}");
        if(label=="Poly" && Meter.Hits!=0)throw new Exception("False hit");
        if(label=="AB" && (name is "Q44" or "T6" or "T9") && Meter.Hits!=30)throw new Exception(name);
        if(label=="ABCC" && name=="T2" && (Meter.Hits!=1||Meter.S!=31||Meter.Keys!=11))throw new Exception("Credit");
    }
    foreach(string alphabet in new[]{"ABC","ABa","ABX"})
    {
        int maxMiss=-1,maxTests=-1,tested=0;
        string miss="",tests="";
        // Cover every phase, including non-primitive words and shorter periods.
        for(int length=1, limit=3;length<=8;length++,limit*=3)
        for(int code=0;code<limit;code++)
        {
            int n=code;
            var word=new char[length];
            for(int i=0;i<length;i++,n/=3)word[i]=alphabet[n%3];
            string seq=new(word);
            Test(seq);
            // A failed *pair* of probes is one miss. Q54/55 can skip a slot.
            int score=Meter.Keys+Meter.Extra+Meter.S+Meter.A;
            if(score>maxTests){maxTests=score;tests=seq;}
            if(Meter.Misses>maxMiss){maxMiss=Meter.Misses;miss=seq;}
            tested++;
        }
        worst.WriteLine($"{name},{alphabet},{tested},{maxMiss},{miss},{maxTests},{tests}");
    }
    Dispose(tracker);
    foreach(int index in new[]{4,7,8,9,15,31,32,36,47,63,64,68,75})
    foreach(int mode in Enumerable.Range(0,5))
    {
        var owner=create();
        int reads=0;
        using var probe=new Probe(()=>{reads++;return reads==2?throw new ProbeError():true;});
        var data=new IRaiiGuard[78];
        Sequences.Fill(data,"ABCD");
        Dispose(data[index]);
        data[index]=mode switch{0=>null!,1=>new Invalid(),2=>probe,3=>owner,_=>pool['A']};
        if(mode==2){Dispose(data[index+1]);data[index+1]=probe;}
        int processed=-1;
        try
        {
            if(!register(owner,data,out processed)||mode<3||processed!=78)throw new Exception(name);
        }
        catch(ArgumentNullException ex) when(mode==0&&ex.ParamName=="guards"&&processed==index){}
        catch(ArgumentException ex) when(mode==1&&ex.ParamName=="guards"&&processed==index){}
        catch(ProbeError) when(mode==2&&processed==index+1&&reads==2){}
        finally{Dispose(owner);}
        if(probe.IsDisposed)throw new Exception("Getter bypass");
        for(int i=0;i<data.Length;i++)
        {
            if(i==index||mode==2&&i==index+1)continue;
            if(data[i].IsDisposed!=(i<processed))throw new Exception("Prefix "+name);
            Dispose(data[i]);
        }
    }
    Console.WriteLine($"{name} passed 65 prefix probes");
}
static void Dispose(IRaiiGuard item)
{
    if(item is RaiiGuard g)g.Dispose();else ((AsyncRaiiGuard)item).DisposeAsync().GetAwaiter().GetResult();
}
internal static class Slot<T>
{
    private sealed class Item<U> : RaiiGuard { protected override void Exit(){} }
    internal static IRaiiGuard[] Make() =>
    [
        new Item<int>(), new Item<long>(), new Item<float>(), new Item<double>(),
        new Item<bool>(), new Item<byte>(), new Item<short>(), new Item<uint>(),
        new Item<ulong>(), new Item<ushort>(), new Item<sbyte>(), new Item<char>(),
        new Item<string>(), new Item<object>(), new Item<Guid>(), new Item<DateTime>()
    ];
}
internal sealed class Invalid : IRaiiGuard { public bool IsDisposed=>throw new Exception("Unsupported getter"); }
internal sealed class ProbeError : Exception;
internal sealed class Probe(Func<bool> read) : RaiiGuard,IRaiiGuard
{
    bool IRaiiGuard.IsDisposed=>read();
    protected override void Exit(){}
}
internal static class Meter
{
    internal static int Extra,Exact,Keys,Hits,S,A,Misses;
    private static bool tried;
    internal static void Reset(){Extra=Exact=Keys=Hits=S=A=Misses=0;tried=false;}
    internal static IRaiiGuard Plain(IRaiiGuard g){Exact++;tried=false;return g;}
    internal static bool Update(Type t, Type? prior){Extra++;return t==prior;}
    internal static bool Key(Type? actual,Type? cached)
    {
        Keys++; tried=true;
        if(actual!=cached)return false;
        Hits++;return true;
    }
    internal static bool Sync(IRaiiGuard g){S++;if(tried)Misses++;return g is RaiiGuard;}
    internal static bool Async(IRaiiGuard g){A++;return g is AsyncRaiiGuard;}
}
