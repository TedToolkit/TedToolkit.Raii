internal static class Fallback
{
    private static readonly string[] Policies=["B","C","E5","F1","F2","F3","F41","F42","F43","F54","F58","F516"];
    private static readonly string[] Main=Policies.Skip(2).ToArray();
    private static readonly string[] Families=["State","From","Custom"];
    private static readonly string[] Orders=["Front","Back","Even","Reverse","Random1","Random2","Random3"];

    // An independent model of the schedule, never inserted in the timed methods.
    private static (int probes,int fast) Routing(string mask,string policy)
    {
        int size=policy switch { "F54"=>4, "F58"=>8, "F516"=>16, _=>32 };
        int probes=0,fast=0,misses=0;
        bool active=false;
        for(int i=0;i<mask.Length;i++)
        {
            if(i%size==0){active=policy is not ("B" or "C");misses=0;}
            if(!active) continue;
            probes++;
            if(mask[i]=='1')
            {
                fast++;
                if(policy!="F43")misses=0;
            }
            else
            {
                misses++;
                active=policy switch
                {
                    "F1" or "E5"=>true, "F3"=>i%32!=0,
                    "F41" or "F43"=>misses<2, "F42"=>misses<4, _=>false
                };
            }
        }
        return (probes,fast);
    }

    internal static void Run(string root,bool jitOnly)
    {
        var reference=$"{root}/net11.0/workstation/on/blend/Masks.csv";
        var definitions=File.ReadAllText(reference);
        var inputs=Read(reference).ToDictionary(r=>r["case"]);
        Require(inputs.Count==143,"Missing patterns");
        List<Row> routes=[],results=[],checks=[];
        foreach(var (id,pattern) in inputs)
        {
            string mask=pattern["mask"];
            Require(mask.Length==pattern.Int("n") && mask.Count(x=>x=='1')==pattern.Int("hits") && mask.All(x=>x is '0' or '1'),id);
            foreach(string p in Policies)
            {
                var (probes,hits)=Routing(mask,p);
                routes.Add(new Row{["case"]=id,["policy"]=p,["probes"]=$"{probes}",["fastHits"]=$"{hits}",
                    ["genericChecks"]=$"{(p=="C"?0:mask.Length-hits)}"});
            }
        }
        Write(root+"/Routes.csv",routes);
        File.WriteAllText(root+"/Masks.csv",definitions);
        int total=0;
        foreach(var tfm in Frameworks)
        foreach(var gc in Gcs)
        foreach(var mode in new[]{"on","off","native"})
        {
            bool native=mode=="native";
            if(jitOnly && native)continue;
            foreach(var warm in (tfm=="net11.0" && !native ? new[]{"blend","hit","miss"} : new[]{"blend"}))
            {
                string dir=$"{root}/{tfm}/{gc}/{mode}"+(native?"":"/"+warm);
                string env=File.ReadAllText(dir+"/Pairs.env").Trim();
                Require(env.Contains($"X64 {gc} ") && env.EndsWith($" {mode} native={native}"),env);
                Require(File.ReadAllText(dir+"/Masks.csv")==definitions,"Different masks "+dir);
                if(warm=="blend" && !jitOnly)
                {
                    Require(File.ReadAllText(dir+"/Check.env").Trim()==env,"Check mode "+dir);
                    var log=File.ReadAllText(dir+"/Check.log");
                    foreach(var p in Policies.Where(x=>x!="C"))
                    {
                        foreach(bool flag in new[]{true,false}) Require(log.Contains($"PASS {p} finalizer={flag} races=12"),dir+" "+p);
                        Require(log.Contains($"Boundaries {p} passed=152"),dir+" boundaries");
                        if(!native) Require(log.Contains($"Layout {p} tracker=40 owner=32 cache=32 overflow=0"),dir+" layout");
                    }
                    string Count(string name)
                    {
                        string[] lines=File.ReadAllLines($"{dir}/{name}.log");
                        Require(lines.Any(l=>l.Trim()=="failed: 0") && lines.Any(l=>l.Trim()=="skipped: 0"),dir+" "+name);
                        return lines.Single(l=>l.Contains("succeeded:")).Split(':')[1].Trim();
                    }
                    string official=native?"":Count("Tests"), regression=native?"":Count("Regression");
                    if(!native)Require(int.Parse(regression)==9*int.Parse(official),dir+" tests");
                    checks.Add(new Row{["tfm"]=tfm,["gc"]=gc,["profile"]=mode,["runtime"]=env.Split(' ')[0],
                        ["heaps"]=env.Split(' ')[3].Split('=')[1],["official"]=official,["regression"]=regression,
                        ["races"]="264",["boundaries"]="1672"});
                }
                bool lifecycle=!jitOnly && !native && tfm=="net11.0" && warm=="blend";
                foreach(var suite in lifecycle?new[]{"Pairs","Bdn"}:new[]{"Pairs"})
                {
                    if(suite=="Bdn")Require(File.ReadAllText(dir+"/Bdn.env").Trim()==env,"BDN mode");
                    var data=Read($"{dir}/{suite}.csv").ToArray();
                    var groups=data.GroupBy(x=>x["case"]).ToArray();
                    Require(groups.Length==(suite=="Pairs"?143:6) && data.Length==groups.Length*144,"Bad count "+dir);
                    total+=data.Length;
                    foreach(var group in groups)
                    {
                        var pattern=inputs[group.Key];
                        var samples=group.ToLookup(x=>x["policy"]);
                        var series=Policies.ToDictionary(p=>p,p=>samples[p].OrderBy(x=>x.Int("round")).ToArray());
                        var med=series.ToDictionary(s=>s.Key,s=>Median(s.Value.Select(x=>x.Number("ns"))));
                        foreach(var (p,raw) in series)
                        {
                            CheckRounds(raw,12,dir+" "+group.Key+" "+p);
                            Row row=new(){["tfm"]=tfm,["gc"]=gc,["profile"]=mode,["warm"]=warm,["suite"]=suite,
                                ["case"]=group.Key,["family"]=pattern["family"],["order"]=pattern["order"],["hits"]=pattern["hits"],
                                ["n"]=pattern["n"],["shape"]=pattern["shape"],["policy"]=p};
                            Stats(row,"",raw,false);
                            foreach(string control in new[]{"B","E5","C"})row["vs"+control]=DecimalText(100*(med[p]/med[control]-1));
                            row["pairedVsB"]=suite=="Pairs"?DecimalText(100*(Median(raw.Zip(series["B"],(x,y)=>x.Number("ns")/y.Number("ns")))-1)):"";
                            row["cycleNs"]=suite=="Pairs"?DecimalText(Median(raw.Select(x=>x.Number("cycle")))):"";
                            results.Add(row);
                        }
                    }
                }
            }
        }
        string Key(Row row)=>string.Join("/",new[]{"tfm","gc","warm","suite","case","policy"}.Select(k=>row[k]));
        var off=results.Where(r=>r["profile"]=="off").ToDictionary(Key);
        foreach(var row in results) row["pgoVsOff"]=row["profile"]=="on"?DecimalText(100*(row.Number("ns")/off[Key(row)].Number("ns")-1)):"";
        Write(root+"/Fallback.csv",results);
        if(!jitOnly)Write(root+"/Evidence.csv",checks);
        Console.WriteLine($"{total} observations, {results.Count} configuration medians");
        Aggregate(root,results);
    }
    private static void Heatmap(string root,List<Row> metrics)
    {
        static string Encode(string text)=>System.Net.WebUtility.HtmlEncode(text);
        static string Name(string id)=>id switch
        {
            "F41"=>"F4.1","F42"=>"F4.2","F43"=>"F4.3","F54"=>"F5.4","F58"=>"F5.8","F516"=>"F5.16", _=>id
        };
        static string Translate(string label)=>label.Replace("by hit rate","按命中率").Replace("by placement","按排列顺序")
            .Replace("by miss family","按未命中类型").Replace("direct and size controls","直接传参和长度对照")
            .Replace("trained on","预热").Replace("lifecycle","完整生命周期").Replace("on vs off","开启相对关闭");
        using var file=File.CreateText(root+"/Fallback.html");
        file.WriteLine("""
<!doctype html>
<html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>RaiiTracker 批量注册实测</title>
<style>
*{box-sizing:border-box}body{font:15px/1.6 system-ui,sans-serif;margin:auto;max-width:1280px;background:#f5f7fa;color:#182b3c;padding:22px}
h1{font-size:clamp(21px,3vw,32px);letter-spacing:-.04em;margin:6px 0}p{margin:6px 0 10px}header{border-top:5px solid #20575b;padding:15px 0}
summary{cursor:pointer;font-weight:650;font-size:16px;padding:12px}details{margin-bottom:10px;border:1px solid #d2dfdf;background:white;border-radius:9px}
section{overflow:auto;max-height:72vh}table{border-spacing:2px;width:100%;font-variant-numeric:tabular-nums;font-size:13px;white-space:nowrap}
td,th{text-align:right;padding:6px 8px;border-radius:3px}th{background:#eef3f6}thead th{position:sticky;top:0;background:#214454;color:white;z-index:2}
th:first-child{position:sticky;left:0;text-align:left;z-index:1}thead th:first-child{z-index:3}
td:hover,tr:hover th{outline:2px solid #345}small{display:block;opacity:.77}b{border-radius:4px;padding:1px 6px}a{color:#195f68}
</style>
<header><div>TEDTOOLKIT.RAII &nbsp; / &nbsp; TRACKRANGE</div>
<h1>命中率相同，顺序会改变注册成本</h1>
<p>数值为每项耗时相对 B32 的中位变化。<b style="background:#b3e5d7">负数更快</b>　<b style="background:#ffdbbc">正数更慢</b>　下方小字为耗时更低的组数 / 总组数。PGO 专表以同方案关闭 PGO 为基准。</p>
<p>Front 把命中项放在前面，Back 放在后面。Even 从未命中开始均匀排列，Reverse 反转顺序。Random 汇总三个固定洗牌。State 为带状态 Defer，Custom 为自定义派生类。</p>
<p>点击标题展开。JIT 与 Native AOT 分开统计。注册表仅测注册，BenchmarkDotNet 包括创建和释放。颜色深浅在 ±25% 处封顶。</p></header>
""");
        foreach(var section in metrics.GroupBy(x=>x["table"]))
        {
            var open=section.Key is "JIT by hit rate" or "JIT by placement" ? " open" : "";
            file.WriteLine($"<details{open}><summary>{Encode(Translate(section.Key))}</summary><section><table><thead><tr><th>输入</th>");
            foreach(var policy in Main)file.Write($"<th>{Name(policy)}</th>");
            file.WriteLine("</tr></thead><tbody>");
            foreach(var group in section.GroupBy(x=>x["input"]))
            {
                file.Write($"<tr><th>{Encode(group.Key)}</th>");
                foreach(var cell in group)
                {
                    var delta=cell.Number("median");
                    string rgb=delta<0?"65,177,147":"241,139,64";
                    double alpha=Math.Min(1,Math.Abs(delta)/25)*0.54;
                    file.Write($"<td style='background:rgba({rgb},{alpha:F3})' title='范围 {cell["min"]}% … {cell["max"]}%'>{Signed(delta,1)}%<small>{cell["wins"]} / {cell["groups"]}</small></td>");
                }
                file.WriteLine("</tr>");
            }
            file.WriteLine("</tbody></table></section></details>");
        }
        file.WriteLine("</html>");
    }
    private static void Aggregate(string root,List<Row> results)
    {
        static string Label(string order)=>order.StartsWith("Random",StringComparison.Ordinal)?"Random":order;
        var scenarios=new List<Row>();
        foreach(var g in results.GroupBy(r=>(engine:r["profile"]=="native"?"Native":"JIT",r["warm"],r["suite"],id:r["case"],policy:r["policy"])))
        {
            var a=g.ToArray();
            var (engine,training,suite,id,p)=g.Key;
            scenarios.Add(new Row{["engine"]=engine,["warm"]=training,["suite"]=suite,["case"]=id,["policy"]=p,
                ["ns"]=DecimalText(Median(a.Select(x=>x.Number("ns")))),["B"]=DecimalText(Median(a.Select(x=>x.Number("B")))),
                ["maxB"]=DecimalText(a.Max(x=>x.Number("B"))),
                ["vsB"]=DecimalText(Median(a.Select(x=>x.Number("vsB")))),
                ["vsE5"]=DecimalText(Median(a.Select(x=>x.Number("vsE5")))),
                ["wins"]=a.Count(x=>x.Number("vsB")<0).ToString(),["groups"]=a.Length.ToString(),
                ["pairedVsB"]=suite=="Bdn"?"":DecimalText(Median(a.Select(x=>x.Number("pairedVsB"))))});
        }
        Write(root+"/Cases.csv",scenarios);
        var metrics=new List<Row>();
        var lines=new List<string>{
            "# Fallback experiments","",
            "Registration time change per guard relative to B32. Negative values favor the variant. Primary JIT tables combine four runtimes, two GC modes and two PGO settings. Native uses four runtimes and both GC modes. Each reported percentage is computed from matched configurations. Repeat is the final all-hit sentinel. The C control uses prebuilt entries for array registration.","",
            "Front places hits first. Back places them last. Even spreads hits with a miss at the start. Reverse mirrors it. At 75% and 87.5%, Reverse puts a miss at every fourth and eighth position respectively. Random uses three distinct shuffles. 31/32 isolates a single miss. The rate summaries weight the five order categories equally, then combine the miss families.",""
        };
        void Table(string name,IEnumerable<(string label,IEnumerable<Row> rows)> tests,string column="vsB")
        {
            var testsArray=tests.ToArray();
            if(testsArray.Length==0)return;
            lines.AddRange(["## "+name,"",Line(["Input",..Main]),Line(Enumerable.Repeat("---:",Main.Length+1))]);
            foreach(var (label,values) in testsArray)
            {
                var lookup=values.ToLookup(x=>x["policy"]);
                if(lookup.Count==0)continue;
                string Cell(string policy)
                {
                    var source=lookup[policy].ToArray();
                    // Collapse shuffle replicates before combining families and orders.
                    var matched=source.GroupBy(x=>(x["tfm"],x["gc"],x["profile"],x["warm"],x["family"],x["hits"],x["shape"],Label(x["order"])))
                        .Select(g=>Median(g.Select(x=>x.Number(column)))).ToArray();
                    double value=Median(matched);
                    metrics.Add(new Row{["table"]=name,["input"]=label,["policy"]=policy,["metric"]=column,
                        ["median"]=DecimalText(value),["wins"]=$"{matched.Count(x=>x<0)}",["groups"]=$"{matched.Length}",
                        ["min"]=DecimalText(matched.Min()),["max"]=DecimalText(matched.Max())});
                    return Signed(value)+"%";
                }
                lines.Add(Line([label,..Main.Select(Cell)]));
            }
            lines.Add("");
        }
        static IEnumerable<(string,IEnumerable<Row>)> Rate(IEnumerable<Row> records)=>
            records.GroupBy(x=>x.Int("hits")).OrderBy(g=>g.Key).Select(g=>($"{g.Key*100.0/32:0.###}%",g.AsEnumerable()));
        static IEnumerable<(string,IEnumerable<Row>)> Grid(IEnumerable<Row> records)=>
            records.GroupBy(x=>(x.Int("hits"),Label(x["order"]))).OrderBy(g=>g.Key.Item1)
            .Select(g=>($"{g.Key.Item1}/32 {g.Key.Item2}",g.AsEnumerable()));
        static bool Core(Row r)=>r["n"]=="32" && r["shape"]=="Array" && r["order"]!="Repeat";
        foreach(string engine in new[]{"JIT","Native"})
        {
            var main=results.Where(r=>r["suite"]=="Pairs" && r["warm"]=="blend" && (r["profile"]=="native")==(engine=="Native")).ToArray();
            if(main.Length==0) continue;
            var core=main.Where(Core).ToArray();
            Table(engine+" by hit rate",Rate(core));
            Table(engine+" by placement",Grid(core));
            foreach(var family in Families) Table(engine+" "+family+" by placement",Grid(core.Where(x=>x["family"]==family)));
            Table(engine+" by miss family",core.GroupBy(r=>(r["family"],r["hits"]))
                .Select(g=>($"{g.Key.Item1} {g.Key.Item2}/32",g.AsEnumerable())));
            Table(engine+" direct and size controls",main.Where(r=>!Core(r)).GroupBy(x=>x["case"])
                .Select(g=>(g.Key,g.AsEnumerable())));
            foreach(var env in core.GroupBy(r=>r["gc"]+" "+r["profile"]))
                Table(engine+" "+env.Key,Rate(env));
            if(engine=="JIT")
                foreach(string gc in Gcs)
                    Table("PGO on vs off "+gc,Rate(core.Where(x=>x["gc"]==gc && x["profile"]=="on")),"pgoVsOff");
        }
        foreach(string profile in new[]{"on","off"})
        foreach(string warm in new[]{"blend","hit","miss"})
            Table($".NET 11 PGO {profile} trained on {warm}",Rate(results.Where(r=>r["tfm"]=="net11.0" && r["suite"]=="Pairs"
                && r["profile"]==profile && r["warm"]==warm && Core(r))));
        Table(".NET 11 BenchmarkDotNet lifecycle",results.Where(r=>r["suite"]=="Bdn").GroupBy(x=>x["case"]).Select(g=>(g.Key,g.AsEnumerable())));
        Write(root+"/Summary.csv",metrics);
        Heatmap(root,metrics);
        File.WriteAllLines(root+"/Fallback.md",lines);
    }
}
