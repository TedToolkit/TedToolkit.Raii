using System.Numerics;

// Abstract state for the input generator only. No probe counters in the measured code.
// A positive countdown skips probes. A negative value counts consecutive misses.
internal readonly record struct Route(string Id, int Prefix, int Stride, bool Adaptive)
{
    internal static IEnumerable<Route> DistinctRules()
    {
        yield return new("H11",3,3,false);
        yield return new("H12",3,5,false);
        yield return new("H13",4,3,false);
        yield return new("H14",4,5,false);
        yield return new("H21",2,3,true);
        yield return new("H22",3,3,true);
        yield return new("H23",4,3,true);
        yield return new("H24",3,5,true);
        yield return new("H25",4,5,true);
    }

    internal (bool Probe,int Next) Step(int i,int state,bool hit)
    {
        if(!Adaptive)
        {
            bool enabled=state!=0 || i<Prefix || (i+1-Prefix)%Stride==0;
            return (enabled,state!=0 || (enabled && hit) ? 1:0);
        }
        if(state>0) return (false,state==1?1-Prefix:state-1);
        return (true,hit ? 0 : state-1<=-Prefix ? Stride-1 : state-1);
    }

    internal (int Probes,int Fast) Count(bool[] bits)
    {
        int state=0,probes=0,fast=0;
        for(int i=0;i<bits.Length;i++)
        {
            if(i%32==0) state=0;
            var (probe,next)=Step(i%32,state,bits[i]);
            if(probe) {probes++; if(bits[i]) fast++;}
            state=next;
        }
        return (probes,fast);
    }

    // Dynamic programming over position, remaining hit budget (via the prefix sum)
    // and automaton state. A tie picks the unsigned smaller mask for reproducibility.
    internal (int Fast,uint Mask)[] Worst(int n=32)
    {
        var layer=new Dictionary<(int Hits,int State),(int Fast,uint Mask)>{[(0,0)]=(0,0)};
        for(int i=0;i<n;i++)
        {
            var after=new Dictionary<(int,int),(int Fast,uint Mask)>();
            foreach(var ((hits,state),(fast,mask)) in layer)
            for(int bit=0;bit<=1;bit++)
            {
                var (probe,next)=Step(i,state,bit!=0);
                var dest=(hits+bit,next);
                int score=fast+(probe ? bit:0);
                uint value=mask|((uint)bit<<i);
                if(!after.TryGetValue(dest,out var best) || score<best.Fast ||
                    (score==best.Fast && value<best.Mask)) after[dest]=(score,value);
            }
            layer=after;
        }
        return Enumerable.Range(0,n+1).Select(h=>layer.Where(x=>x.Key.Hits==h)
            .Select(x=>x.Value).OrderBy(x=>x.Fast).ThenBy(x=>x.Mask).First()).ToArray();
    }
}

internal static class Schedules
{
    internal static uint Periodic(int period,int offset)
    {
        uint bits=0;
        for(int i=offset;i<32;i+=period) bits |= 1u<<i;
        return bits;
    }
    internal static uint ProbeSet(Route rule)
    {
        uint mask=0;
        int state=0;
        for(int i=0;i<32;i++)
        {
            var (probe,next)=rule.Step(i,state,false);
            if(probe) mask|=1u<<i;
            state=next;
        }
        return mask;
    }
    private static Pattern Case(string order,uint bits,string shape,string family="Custom")=>
        new(family,order,BitOperations.PopCount(bits),32,shape){Bits=bits};

    internal static IEnumerable<Pattern> Extra()
    {
        foreach(int k in new[]{2,3,4,5,7,8})
        for(int phase=0;phase<k;phase++)
        foreach(string family in new[]{"State","From","Custom"})
        {
            uint bits=Periodic(k,phase);
            yield return Case($"P{k}H{phase}",bits,"Periodic",family);
            yield return Case($"P{k}M{phase}",~bits,"Periodic",family);
        }

        foreach(var route in Route.DistinctRules())
        {
            uint probes=ProbeSet(route);
            yield return Case(route.Id+"Align",probes,"Special");
            yield return Case(route.Id+"Avoid",~probes,"Special");
            var worst=route.Worst();
            foreach(int n in new[]{8,16,24})
                yield return Case(route.Id+"Worst",worst[n].Mask,"Special");
        }
        foreach(int n in new[]{31,32,33,63,64,65})
        {
            uint bits=~ProbeSet(new Route("H11",3,3,false));
            int hits=Enumerable.Range(0,n).Count(i=>(bits & (1u<<(i%32)))!=0);
            yield return new Pattern("Custom","RepeatAvoid",hits,n,"Boundary"){Bits=bits};
        }
    }
}
