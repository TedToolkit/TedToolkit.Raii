internal static class Validation
{
    private static readonly string[] Policies = ["B","C","D4","E1","E21","E22","E23","E3","E5","E6"];
    private static IEnumerable<(string,int)> Scenarios(string suite)
    {
        if(suite=="Pairs")
        {
            foreach(var shape in new[]{"Mixed","Sync","Async"})
                foreach(int n in new[]{1,2,3,4,8,16,32}) yield return (shape,n);
            foreach(int n in new[]{1,2,3,4,8,16,32,33,64,128,4096}) yield return ("Array",n);
            foreach(var name in new[]{"State","From","Random","Grouped","Types1","Types2","Types4","Types8","Types16","Types32"})
                yield return (name,32);
        }
        else
        {
            foreach(var name in new[]{"Mixed","State","Types32"})
                foreach(int n in new[]{4,32}) yield return (name,n);
        }
    }

    internal static void Run(string root, bool partial)
    {
        List<Row> rows=[],cold=[],evidence=[];
        int total=0;
        foreach(string tfm in Frameworks)
        foreach(string gc in Gcs)
        foreach(string profile in new[]{"on","off","flat","native"})
        {
            if(profile is "flat" or "native" && tfm!="net11.0") continue;
            var dir=$"{root}/{tfm}/{gc}/{profile}";
            bool native=profile=="native";
            if(partial && native) continue;
            string stamp=File.ReadAllText(dir+"/Pairs.env").Trim();
            Require(stamp.Contains($"X64 {gc} ") && stamp.EndsWith($" {profile} native={native}"), stamp);
            if(!partial)
            {
                string log=File.ReadAllText(dir+"/Check.log");
                Require(File.ReadAllText(dir+"/Check.env").Trim()==stamp,"Changed environment");
                foreach(string v in Policies.Where(p=>p!="C"))
                {
                    foreach(bool f in new[]{true,false})
                        Require(log.Contains($"PASS {v} finalizer={f} races=12"),dir+" "+v);
                    if(!native) Require(log.Contains($"Layout {v} tracker=40 owner=32 cache=32 overflow=0"),"Layout "+dir);
                }
                string Passed(string name)
                {
                    var result=File.ReadAllLines($"{dir}/{name}.log");
                    Require(result.Any(l=>l.Trim()=="failed: 0") && result.Any(l=>l.Trim()=="skipped: 0"),name+" "+dir);
                    return result.Single(x=>x.Contains("succeeded:")).Split(':')[1].Trim();
                }
                var smoke=File.ReadAllText($"{root}/{tfm}/Smoke/test.log").Trim();
                Require(smoke.Contains("dynamic=False") && smoke.StartsWith("PASS "),"Smoke "+tfm);
                string tests=native?"":Passed("Tests"), regression=native?"":Passed("Regression");
                if(!native) Require(int.Parse(regression)==7*int.Parse(tests)+1,dir+" suite incomplete");
                evidence.Add(new Row{["tfm"]=tfm,["gc"]=gc,["profile"]=profile,["runtime"]=stamp.Split(' ')[0],["official"]=tests,
                    ["regression"]=regression,["races"]="216",["smoke"]=smoke.Split(' ')[1]});
            }
            string[] suites = native || partial ? ["Pairs"] : ["Pairs","Bdn","Balanced"];
            foreach(string suite in suites)
            {
                if(suite=="Balanced")
                {
                    var flags=File.ReadAllText(dir+"/Balanced.log");
                    Require(flags.Contains($"server={gc=="server"} tiered={(profile=="flat"?0:1)} PGO={(profile=="on"?1:0)}"),"Balanced mode");
                }
                if(suite=="Bdn") Require(File.ReadAllText(dir+"/Bdn.env").Trim()==stamp,"BDN mode");
                var raw=Read($"{dir}/{suite}.csv").ToArray();
                var obs=raw.ToLookup(x=>(x["shape"],x.Int("n"),x["enabled"],x["policy"]));
                int used=0;
                foreach(var (shape,n) in Scenarios(suite))
                foreach(bool flag in suite=="Pairs" ? new[]{true,false} : new[]{true})
                {
                    var samples=Policies.ToDictionary(p=>p,p=>obs[(shape,n,flag.ToString(),p)].OrderBy(x=>x.Int("round")).ToArray());
                    foreach(var (p,series) in samples)
                    {
                        CheckRounds(series,suite=="Bdn"?12:10,$"{dir} {suite} {shape} {p} {n}");
                        used+=series.Length;
                        Row row=new(){["tfm"]=tfm,["gc"]=gc,["profile"]=profile,["suite"]=suite,["shape"]=shape,
                            ["n"]=n.ToString(),["finalizer"]=flag.ToString(),["policy"]=p};
                        Stats(row,"",series,false);
                        double MedianNs(string policy)=>Median(samples[policy].Select(r=>r.Number("ns")));
                        foreach(string control in new[]{"B","C","D4"})
                            row["vs"+control]=DecimalText(100*(MedianNs(p)/MedianNs(control)-1));
                        row["pairedVsB"]=suite=="Bdn"?"":DecimalText(100*(Median(series.Zip(samples["B"],(x,y)=>x.Number("ns")/y.Number("ns")))-1));
                        rows.Add(row);
                    }
                }
                if(suite=="Pairs")
                {
                    foreach(string p in Policies.Where(p=>p!="C"))
                    {
                        var sample=obs[("Cold",32,"True",p)].Single();
                        cold.Add(new Row{["tfm"]=tfm,["gc"]=gc,["profile"]=profile,["policy"]=p,["ns"]=sample["ns"],["B"]=sample["bytes"]});
                        used++;
                    }
                }
                Require(used==raw.Length,"Unexpected samples "+dir);
                total+=used;
            }
        }
        var off=rows.Where(r=>r["profile"]=="off").ToDictionary(Key);
        foreach(var r in rows)
            r["pgoVsOff"]=r["profile"]=="on"?DecimalText(100*(r.Number("ns")/off[Key(r)].Number("ns")-1)):"";
        static string Key(Row r)=>string.Join("/",new[]{"tfm","gc","suite","shape","n","finalizer","policy"}.Select(k=>r[k]));
        List<Row> comparisons=[];
        foreach (var group in rows.GroupBy(r=>(r["profile"] switch { "on" or "off" => "tiered", var other=>other },
                     r["suite"],r["shape"],r["n"],r["policy"])))
        {
            var (scope,suite,shape,n,policy)=group.Key;
            var values=group.Select(r=>r.Number("vsB")).Order().ToArray();
            var bytes=group.Select(r=>r.Number("B")).ToArray();
            comparisons.Add(new Row{
                ["scope"]=scope,["suite"]=suite,["shape"]=shape,["n"]=n,["policy"]=policy,
                ["wins"]=values.Count(x=>x<0).ToString(),["groups"]=values.Length.ToString(),
                ["medianVsB"]=DecimalText(Median(values)),["bestVsB"]=DecimalText(values.First()),
                ["worstVsB"]=DecimalText(values.Last()),["medianBytes"]=DecimalText(Median(bytes)),
                ["maxBytes"]=DecimalText(bytes.Max()),["medianNs"]=DecimalText(Median(group.Select(r=>r.Number("ns")))),
                ["pairedVsB"]=suite=="Bdn"?"":DecimalText(Median(group.Select(r=>r.Number("pairedVsB"))))
            });
        }
        Write(root+"/Comparison.csv",comparisons);
        Write(root+"/Validation.csv",rows);

        Write(root+"/Cold.csv",cold);
        if(!partial) Write(root+"/Evidence.csv",evidence);
        Console.WriteLine($"{total} observations, {rows.Count} medians, {cold.Count} cold probes");
        List<string> lines=["# Registration and cleanup measurements","",
            "Percent change in median ns per guard relative to B32 in the same environment. Negative is faster. The baseline column gives the median of the B32 medians, in ns per guard. Each GC, runtime and measured finalizer setting has equal weight. E21, E22 and E23 are E2.1, E2.2 and E2.3.","",
            "Pairs isolates registration. Bdn measures the entire lifecycle. Balanced repeats the same lifetime method with rotating order. For array shapes, C receives a prebuilt typed buffer and D4 uses the interface overload. Types32 at length 4 uses the first four distinct types. Bdn starts with Mixed 4 B, so consult Balanced before interpreting that row.",""];
        string[] labels=["all","workstation on","workstation off","server on","server off","flat","native"];
        foreach(string label in labels)
        {
            var selected=rows.Where(r=>label switch
            {
                "all"=>r["profile"] is "on" or "off",
                "flat" or "native"=>r["profile"]==label,
                _=>r["gc"]+" "+r["profile"]==label
            }).ToArray();
            if(selected.Length==0)continue;
            lines.AddRange(["## "+label,"",Line(["Suite","Shape","N","B ns",..Policies.Skip(1)]),Line(Enumerable.Repeat("---:",13))]);
            foreach(var group in selected.GroupBy(r=>(r["suite"],r["shape"],r["n"])))
            {
                var (suite,shape,n)=group.Key;
                string Cell(string policy)
                {
                    var values=group.Where(r=>r["policy"]==policy);
                    return policy=="B" ? Median(values.Select(x=>x.Number("ns"))).ToString("F2") : Signed(Median(values.Select(x=>x.Number("vsB"))))+"%";
                }
                lines.Add(Line([suite,shape,n,..Policies.Select(Cell)]));
            }
            lines.Add("");
        }
        lines.AddRange(["## PGO on versus off","","Percent change for the same policy, runtime, GC and finalizer setting. Negative favors PGO. Both runs use tiered compilation.","",
            Line(["GC","Suite","Shape","N",..Policies]),Line(Enumerable.Repeat("---:",14))]);
        foreach(var group in rows.Where(r=>r["profile"]=="on").GroupBy(r=>(r["gc"],r["suite"],r["shape"],r["n"])))
        {
            var (gc,suite,shape,n)=group.Key;
            lines.Add(Line([gc,suite,shape,n,..Policies.Select(p=>Signed(Median(group.Where(r=>r["policy"]==p).Select(r=>r.Number("pgoVsOff"))))+"%")]));
        }
        File.WriteAllLines(root+"/Validation.md",lines);
    }
}
