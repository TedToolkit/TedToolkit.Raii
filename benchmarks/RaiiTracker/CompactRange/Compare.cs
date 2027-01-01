// Independent executables within each GC lane run in sequence. Pair by launch block, GC and input.
// Collapse the two replicas symmetrically, keeping both A/A deltas visible.
internal static class Dual
{
    private sealed record Time(int Trial,string Mode,string Id,string Test,string Input,double Ns,double Bytes);
    private sealed record Pair(int Trial,string Mode,string Id,string Test,string Input,double Ns,
        double Reference,double Legacy,double AA,double BB,double Bytes,double LegacyAA,double G5,double G5AA)
    {
        public double Ratio => Ns/Reference;
    }

    static double Median(IEnumerable<double> values)
    {
        var a=values.Order().ToArray();
        return (a[(a.Length-1)/2]+a[a.Length/2])/2;
    }
    static double Geo(IEnumerable<double> values) => Math.Exp(values.Average(x=>Math.Log(x)));
    static string Percent(double ratio) => (ratio*100-100).ToString("F2");
    static string[][] Read(string file) => File.ReadLines(file).Skip(1).Select(l=>l.Split(',')).ToArray();

    public static void Report(string dest,string stage,int trials)
    {
        string PathOf(string suffix) => Path.Combine(dest,stage+suffix+".csv");
        IEnumerable<Time> Times(string phase,int offset=0) =>
            Read(Path.Combine(dest,phase+"Cells.csv")).Select(a=>new Time(offset+int.Parse(a[0]),a[1],a[2],a[3],a[4],
                double.Parse(a[6]),double.Parse(a[7])));
        // Reuse each measured launch once, preserving its own controls and both image layouts.
        var raw=stage=="Combined" ? Times("Shipping").Concat(Times("Fresh",trials/2)).ToArray() : Times(stage).ToArray();
        bool shared=stage=="Trials";
        string[] modes=shared?["workstation-off","workstation-on","server-off","server-on","workstation-native","server-native"]:
            ["workstation-native","server-native"];
        var ids=raw.Select(t=>t.Id).Distinct().Order().ToArray();
        bool registers=ids.Contains("LegacyTwin");
        bool triple=ids.Contains("G5Twin");
        var controls=triple ? new[]{"Before","Legacy","G5"} : new[]{"Before","Legacy"};
        var policies=ids.Where(id=>!controls.Contains(id) && id is not ("Twin" or "LegacyTwin" or "Replica" or "G5Twin") && !id.StartsWith("Copy_")).ToArray();
        string Copy(string id)=>id=="Package"?"Replica":"Copy_"+id;
        if(ids.Length!=(triple?6:registers?4:3)+2*policies.Length || policies.Length==0 || stage=="Isolated" && policies.Length!=(triple?22:28))
            throw new InvalidDataException("Incomplete policy set");
        var pairs=new List<Pair>();
        foreach(var group in raw.GroupBy(t=>(t.Trial,t.Mode,t.Test,t.Input)))
        {
            var map=group.ToDictionary(t=>t.Id);
            var key=group.Key;
            if(map.Count!=ids.Length || map.Values.Any(m=>m.Ns<=0))throw new InvalidDataException(key.ToString());
            double Ns(string id)=>map[id].Ns;
            double mix1=registers?Math.Sqrt(Ns("Legacy")*Ns("LegacyTwin")):Ns("Legacy");
            foreach(string id in policies)
            {
                string copy=Copy(id);
                pairs.Add(new(key.Trial,key.Mode,id,key.Test,key.Input,Math.Sqrt(Ns(id)*Ns(copy)),
                    Math.Sqrt(Ns("Before")*Ns("Twin")),mix1,Ns("Twin")/Ns("Before"),
                    Ns(copy)/Ns(id),Math.Max(map[id].Bytes,map[copy].Bytes),registers?Ns("LegacyTwin")/Ns("Legacy"):1,
                    triple?Math.Sqrt(Ns("G5")*Ns("G5Twin")):1,triple?Ns("G5Twin")/Ns("G5"):1));
            }
        }

        using var detail=File.CreateText(PathOf("Comparison"));
        string control=triple?"L2":registers?"G5":"C4";
        detail.WriteLine($"mode,id,test,input,controlNs,candidateNs,vs{control}Pct,minPct,maxPct,vsMix1Pct,controlAAPct,candidateAAPct,bytes"+
            (registers?$",mix1Ns,mix1AAPct,winBlocksVs{control},winBlocksVsMix1":"")+
            (triple?",g5Ns,vsG5Pct,g5AAPct,winBlocksVsG5":""));
        foreach(var g in pairs.GroupBy(p=>(p.Mode,p.Id,p.Test,p.Input)).OrderBy(g=>g.Key))
        {
            var k=g.Key;
            if(!g.Select(x=>x.Trial).Order().SequenceEqual(Enumerable.Range(1,trials)))throw new InvalidDataException(k.ToString());
            detail.WriteLine($"{k.Mode},{k.Id},{k.Test},{k.Input},{Median(g.Select(p=>p.Reference)):F3},{Median(g.Select(p=>p.Ns)):F3},"+
                $"{Percent(Median(g.Select(p=>p.Ratio)))},{Percent(g.Min(p=>p.Ratio))},{Percent(g.Max(p=>p.Ratio))},"+
                $"{Percent(Median(g.Select(p=>p.Ns/p.Legacy)))},{Percent(Median(g.Select(p=>p.AA)))},{Percent(Median(g.Select(p=>p.BB)))},{Median(g.Select(p=>p.Bytes)):F3}"+
                (registers?$",{Median(g.Select(p=>p.Legacy)):F3},{Percent(Median(g.Select(p=>p.LegacyAA)))},{g.Count(p=>p.Ratio<1)},{g.Count(p=>p.Ns<p.Legacy)}":"")+
                (triple?$",{Median(g.Select(p=>p.G5)):F3},{Percent(Median(g.Select(p=>p.Ns/p.G5)))},{Percent(Median(g.Select(p=>p.G5AA)))},{g.Count(p=>p.Ns<p.G5)}":""));
        }

        if(!shared && stage!="Combined")
        {
            var memory=Read(PathOf("Memory"));
            using var sizes=File.CreateText(PathOf("Footprint"));
            sizes.WriteLine("mode,id,ownerBytes,heap,workingSet,privateBytes,rangeBytes,trackerBytes");
            foreach(string mode in modes)
            foreach(string id in policies.Concat(controls))
            {
                string other=id switch {"G5" when triple=>"G5Twin","Legacy" when registers=>"LegacyTwin","Legacy"=>"Legacy","Before"=>"Twin",_=>Copy(id)};
                var rows=memory.Where(r=>r[1]==mode&&(r[2]==id || r[2]==other)).ToArray();
                if(rows.Length!=(id==other?1:2)*trials || rows.Any(r=>r[3]!="72") ||
                    rows.Select(r=>r[9]).Distinct().Count()!=1 || rows.Select(r=>r[8]).Distinct().Count()!=1)
                    throw new InvalidDataException($"Replica mismatch {id} {mode}");
                sizes.WriteLine($"{mode},{id},"+string.Join(',',Enumerable.Range(3,6).Select(i=>Median(rows.Select(r=>double.Parse(r[i]))))));
            }
        }
        RankCore(PathOf("Rank"),pairs,modes,policies,trials,shared);
        if(triple)
            RankCore(PathOf("RankVsG5"),pairs.Select(p=>p with {Reference=p.G5, AA=p.G5AA}).ToList(),modes,policies,trials,shared);
        if(registers)
            RankCore(PathOf("RankVsMix1"),pairs.Select(p=>p with {Reference=p.Legacy, AA=p.LegacyAA}).ToList(),modes,policies,trials,shared);
    }

    private static void RankCore(string file,List<Pair> pairs,string[] modes,string[] policies,int trials,bool shared)
    {
        using var summary=File.CreateText(file);
        summary.WriteLine("mode,id,first,syncFirst,asyncFirst,tail31,plain,poly,deep,shift,period3,backToPlain,mixed,warm,cold,score,controlAA,candidateAA");
        foreach(string mode in modes.Append(shared?"all":"both"))
        foreach(string id in policies)
        {
            bool combined=mode is "both" or "all";
            var data=pairs.Where(x=>(x.Mode==mode||combined) && x.Id==id).ToArray();
            if(data.Length!=54*trials*(combined?modes.Length:1))throw new InvalidDataException($"{mode} {id}");
            var rows=data.GroupBy(x=>x.Trial).Select(g=>
            {
                double Group(string test,params string[] names)=>Geo(g.Where(x=>x.Test==test&&(names.Length==0||names.Contains(x.Input))).Select(x=>x.Ratio));
                double first=Group("split","Sync/1/0","Async/1/0"), plain=Group("warm","Plain");
                double hot=Group("warm"), cold=Group("cold");
                double mixed=Group("warm","P16x32","P32x2","DeepPair","ABThenPair");
                return new[]{first,Group("split","Sync/1/0"),Group("split","Async/1/0"),Group("split","Plain/31/1"),
                    plain,Group("warm","P16x32"),Group("warm","DeepPair"),Group("warm","ABThenPair"),Group("warm","Period3"),
                    Group("warm","BackToPlain"),mixed,hot,cold,Geo([first,plain,mixed,hot,cold]),
                    Geo(g.Where(x=>x.Test=="warm").Select(x=>x.AA)),Geo(g.Where(x=>x.Test=="warm").Select(x=>x.BB))};
            }).ToArray();
            summary.WriteLine($"{mode},{id},"+string.Join(',',Enumerable.Range(0,rows[0].Length).Select(j=>Percent(Median(rows.Select(row=>row[j]))))));
        }
    }
}
