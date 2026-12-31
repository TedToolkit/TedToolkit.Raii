using TedToolkit.Raii;

internal sealed record Pattern(string Family, string Order, int Hits, int N=32, string Shape="Array")
{
    internal uint? Bits { get; init; }
    internal string Name => $"{Family}_{Order}_{Hits}_{N}_{Shape}";
    // One immutable schedule per case. No policy sees a different shuffle.
    internal bool[] Schedule()
    {
        if(Bits is uint bits)
        {
            var selected=Enumerable.Range(0,N).Select(i=>(bits & (1u << (i%32)))!=0).ToArray();
            if(selected.Count(x=>x)!=Hits) throw new InvalidOperationException(Name);
            return selected;
        }
        bool[] mask = new bool[N];
        for (int i=0; i<N; i++)
            mask[i]=Order switch
            {
                "Back" => i>=N-Hits,
                "Even" or "Reverse" => (i+1)*Hits/N != i*Hits/N,
                _ => i<Hits
            };
        if (Order=="Reverse") Array.Reverse(mask);
        if (Order.StartsWith("Random",StringComparison.Ordinal))
        {
            uint seed=unchecked((uint)(Order[^1]-'0')*268582165U+17U);
            for(int i=N-1;i>0;i--)
            {
                seed=unchecked(seed*1664525U+1013904223U);
                int j=(int)(((ulong)seed*(uint)(i+1))>>32);
                (mask[i],mask[j])=(mask[j],mask[i]);
            }
        }
        if(mask.Count(x=>x)!=Hits) throw new InvalidOperationException(Name);
        return mask;
    }
    internal static IEnumerable<Pattern> Matrix()
    {
        yield return new("Plain","All",32);
        foreach(string family in new[]{"State","From","Custom"})
        {
            yield return new(family,"None",0);
            foreach(int hits in new[]{4,8,16,24,28})
                foreach(string order in new[]{"Front","Back","Even","Reverse","Random1","Random2","Random3"})
                    yield return new(family,order,hits);
            yield return new(family,"Back",31);
            yield return new(family,"Front",31);
        }
        foreach(int n in new[]{1,2,3,4,8,16,32})
        {
            yield return new("Plain","All",n,n,"Mixed");
            yield return new("State","None",0,n,"Mixed");
            if(n>1) yield return new("State","Random1",n/2,n,"Mixed");
        }
        yield return new("Plain","All",32,32,"Sync");
        yield return new("Plain","All",32,32,"Async");
        foreach(int n in new[]{31,33,64,128,4096})
            yield return new("Custom","Random1",n/2,n);
        foreach (string shape in new[]{"Sync100","Sync75","Sync25","Sync0"})
        foreach (string family in new[]{"Plain","State","From","Custom"})
            yield return new(family, family=="Plain" ? "All" : "None", family=="Plain" ? 32 : 0,32,shape);
        foreach (var pattern in Schedules.Extra()) yield return pattern;
        yield return new("Plain","Repeat",32);
    }
}

internal sealed partial class Data
{
    private sealed class Derived : RaiiGuard { internal Derived():base(false){} protected override void Exit(){} }
    private sealed class DerivedAsync : AsyncRaiiGuard
    {
        internal DerivedAsync():base(false){}
        protected override ValueTask ExitAsync()=>default;
    }
    internal void Fill(Pattern input,bool[] mask,bool typed)
    {
        for(int i=0;i<Items.Length;i++)
        {
            bool sync = input.Shape switch
            {
                "Sync" or "Sync100" => true,
                "Async" or "Sync0" => false,
                "Sync75" => i%4!=3,
                "Sync25" => i%4==0,
                _ => i%2==0
            };
            // Equal includes four families, each with both sync and async guards.
            string family=input.Family=="Equal"
                ? (((i/2)%4) switch {0=>"Plain",1=>"State",2=>"From",_=>"Custom"})
                : input.Family;
            if(family=="Poly")
            {
                Items[i]=S[i]=CustomAt(i);
                continue;
            }
            if(sync)
            {
                Items[i]=S[i]=mask[i] || family=="Plain" ? RaiiGuard.Defer(static ()=>{}) : family switch
                {
                    "Erased"=>RaiiGuard.From<IDisposable>(new Resource(),false),
                    "Long"=>RaiiGuard.Defer((long)i,static _=>{}),
                    "State"=>RaiiGuard.Defer(i,static _=>{}),
                    "From"=>RaiiGuard.From(new Resource(),false),
                    "Custom"=>new Derived(),
                    _=>throw new InvalidOperationException()
                };
                if(typed) Typed[i]=S[i];
            }
            else
            {
                Items[i]=A[i]=mask[i] || family=="Plain" ? AsyncRaiiGuard.Defer(static ()=>default) : family switch
                {
                    "Erased"=>AsyncRaiiGuard.From<IAsyncDisposable>(new Resource(),false),
                    "Long"=>AsyncRaiiGuard.Defer((long)i,static _=>default),
                    "State"=>AsyncRaiiGuard.Defer(i,static _=>default),
                    "From"=>AsyncRaiiGuard.From(new Resource(),false),
                    "Custom"=>new DerivedAsync(),
                    _=>throw new InvalidOperationException()
                };
                if(typed) Typed[i]=A[i];
            }
        }
    }
}
