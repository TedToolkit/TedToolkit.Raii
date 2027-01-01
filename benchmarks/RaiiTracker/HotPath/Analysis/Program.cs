using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var root=Path.GetFullPath(args[0]);
bool pilot=args.Contains("pilot");
var trials=new List<Row>();
var results=new List<Result>();
var tests=new List<string>{"tfm,gc,mode,profile,official,regression,races,boundaries"};
var code=new List<Footprint>();
var memory=new List<Memory>();
var bdn=new List<BDN>();

var transitions=new List<string>{"environment,policy,position,alive,attempts"};
var header="engine,settings,input,policy,ns,p25,p75,bytesMax,vsB,vsF1,pairedVsB";
using var detail=new StreamWriter(FileAt("PerCase.csv"));
detail.WriteLine(header);
string FileAt(string filename)=>Path.Combine(root,filename);
string[] policies=[];
string[]? masks=null;
int observations=0;
foreach(string tfm in new[]{"net11.0","net10.0","net9.0","net8.0"})
foreach(string gc in new[]{"workstation","server"})
foreach(string mode in new[]{"on","off","native"})
{
    bool native=mode=="native";
    string env=$"{tfm}-{gc}-{mode}",engine=native?"Native":"JIT";
    string folder=FileAt($"{tfm}/{gc}/{mode}"+(native?"":"/blend"));
    string PathOf(string file)=>Path.Combine(folder,file);
    if(pilot && !File.Exists(PathOf("Pairs.csv")))continue;
    string meta=File.ReadAllText(PathOf("Pairs.env")).Trim();
    Need(meta.Contains($"X64 {gc} heaps={(gc=="server"?4:1)} {mode} native={native}"),meta);
    var here=File.ReadAllLines(PathOf("Masks.csv"));
    masks??=here;
    Need(here.SequenceEqual(masks) && here.Length==160,"Schedules "+env);
    var indexed=new Dictionary<(string,string),List<Sample>>();
    foreach(var line in File.ReadLines(PathOf("Pairs.csv")).Skip(1))
    {
        var x=line.Split(',');
        var key=(x[0],x[1]);
        if(!indexed.TryGetValue(key,out var samples))indexed[key]=samples=[];
        var ns=double.Parse(x[3]);
        Need(int.Parse(x[2])==samples.Count && ns>0,line);
        samples.Add(new(ns,double.Parse(x[4])));
        observations++;
    }
    if(policies.Length==0)policies=indexed.Keys.Select(x=>x.Item2).Distinct().ToArray();
    Need(policies.Length==46 && indexed.Count==159*policies.Length,env);
    foreach(string input in masks.Skip(1).Select(x=>x.Split(',')[0]))
    {
        var baseline=indexed[(input,"B")];
        var b=Median(baseline.Select(x=>x.Ns));
        var f=Median(indexed[(input,"F1")].Select(x=>x.Ns));
        var spec=input.Split('_');
        foreach(string id in policies)
        {
            var xs=indexed[(input,id)];
            Need(xs.Count==9,env+" "+input);
            var ns=xs.Select(x=>x.Ns).Order().ToArray();
            var alloc=xs.Max(x=>x.Bytes);
            var change=100*(ns[4]/b-1);
            var paired=Median(xs.Zip(baseline,(v,w)=>100*(v.Ns/w.Ns-1)));
            detail.WriteLine($"{engine},{env},{input},{id},{ns[4]:F5},{ns[2]:F5},{ns[6]:F5},{alloc:F4},{change:F4},{100*(ns[4]/f-1):F4},{paired:F4}");
            trials.Add(new(engine,env,input,id,spec[0],spec[1],int.Parse(spec[2]),int.Parse(spec[3]),spec[4],ns[4],change,alloc));
        }
    }
    if(pilot) continue;
    if(args.Contains("partial")){ReadFootprint(folder,engine,env,policies.Where(x=>x!="C").ToArray());continue;}
    var p=policies.Where(x=>x!="C").ToArray();
    string CountTests(string name,int expected)
    {
        if(native)return "";
        string s=File.ReadAllText(PathOf(name+".log"));
        Need(s.Contains("Passed!") && s.Contains("succeeded: "+expected) && s.Contains("skipped: 0") && s.Contains("failed: 0"),env+" "+name);
        return expected.ToString();
    }
    var checks=File.ReadAllText(PathOf("Check.log"));
    foreach(string id in p)
    {
        foreach(var state in new[]{true,false})Need(checks.Contains($"PASS {id} finalizer={state} races=12"),id+" race");
        Need(checks.Contains($"Boundaries {id} passed=152"),id+" prefix");
        if(!native)Need(checks.Contains($"Layout {id} tracker=40 owner=32 cache=32 overflow=0"),id+" memory");
    }
    tests.Add($"{tfm},{gc},{mode},{meta},{CountTests("Tests",116)},{CountTests("Regression",116*43)},{p.Length*24},{p.Length*152}");
    if(!native && gc=="workstation")
    {
        var probe=File.ReadAllLines(PathOf("Transitions.csv")).Skip(1).ToArray();
        Need(probe.Length==10*p.Length,"Probe");
        transitions.AddRange(probe.Select(x=>env+","+x));
    }
    if(!native && tfm=="net11.0")
    {
        var bdnGroups=File.ReadLines(PathOf("Bdn.csv")).Skip(1).Select(x=>x.Split(',')).GroupBy(x=>(x[0],x[1],x[2])).ToArray();
        Need(bdnGroups.Length==11*p.Length,env+" benchmark count");
        foreach(var group in bdnGroups)
        {
            var (suite,id,input)=group.Key;
            Need(group.Count()==12 && group.All(v=>double.Parse(v[4])>0),env+" BDN");
            bdn.Add(new(env,suite,input,id,Median(group.Select(v=>double.Parse(v[4])))));
        }
    }
    ReadFootprint(folder,engine,env,p);
}
File.WriteAllLines(FileAt("Masks.csv"),masks!);
Console.WriteLine($"{observations:N0} timed samples, {trials.Count:N0} medians");
var main=trials.Where(x=>x.Shape=="Array" && x.N==32 && x.Order!="Repeat").ToArray();
var rates=new[]{0,4,8,16,24,28,31,32};
string[] engines=["JIT","Native"];
var segments=new List<string>{"group,policy,hits,delta,ns,wins,patterns"};
foreach(var segment in main.SelectMany(x=>new[]{(Group:x.Engine,Trial:x),(Group:x.Env,Trial:x),(Group:x.Engine+"-"+x.Env[(x.Env.IndexOf('-')+1)..],Trial:x)}).GroupBy(x=>(x.Group,x.Trial.Id,x.Trial.Hits)))
{
    var (group,id,hits)=segment.Key;
    var med=Rate(segment.Select(x=>x.Trial));
    segments.Add($"{group},{id},{hits},{med:F4},{Median(segment.Select(x=>x.Trial.Ns)):F5},{segment.Count(x=>x.Trial.Change<0)},{segment.Count()}");
    if(engines.Contains(group))results.Add(new(group,id,hits,med));
}
File.WriteAllLines(FileAt("Rates.csv"),segments);
foreach(var engine in engines)
{
    Console.WriteLine(engine);
    foreach(var group in results.Where(x=>x.Engine==engine && x.Id!="C").GroupBy(x=>x.Id).OrderBy(x=>Score(x)).Take(7))
        Console.WriteLine($"{group.Key,-4} {Score(group):F2} "+string.Join(" ",group.OrderBy(x=>x.Hits).Select(x=>x.Change.ToString("F2"))));
}
if(pilot)return;

var candidates=policies.Where(id=>id!="C").ToArray();
File.WriteAllLines(FileAt("Footprint.csv"),code.Select(x=>
    $"{x.Engine},{x.Env},{x.Id},{x.Core},{x.Total},{x.Versions},{x.Count}").Prepend("engine,env,policy,coreB,totalB,allVersionsB,methods"));
var memRows=memory.Select(x=>
{
    var control=memory.Single(y=>y.Env==x.Env && y.Id=="B");
    return $"{x.Engine},{x.Env},{x.Id},{x.Working},{x.Spread},{x.Private},{x.Managed},{x.Growth},{x.Working-control.Working},{x.Growth-control.Growth}";
});
File.WriteAllLines(FileAt("Memory.csv"),memRows.Prepend("engine,env,policy,finalWS,rangeWS,privateBytes,managed,wsMinusStart,vsB,adjustedVsB"));
if(args.Contains("partial"))return;
Need(code.Count==24*candidates.Length && memory.Count==code.Count,"matrix incomplete");
File.WriteAllLines(FileAt("Validation.csv"),tests);
File.WriteAllLines(FileAt("Liveness.csv"),transitions);
var matched=bdn.Select(x=>(Input:x,Change:100*(x.Ns/bdn.Single(y=>y.Suite==x.Suite && y.Input==x.Input && y.Env==x.Env && y.Id=="B").Ns-1))).ToArray();
File.WriteAllLines(FileAt("Benchmarks.csv"),matched.Select(x=>
    $"{x.Input.Env},{x.Input.Suite},{x.Input.Input},{x.Input.Id},{x.Input.Ns:F4},{x.Change:F4}").Prepend("env,suite,input,policy,nsPerBatch,vsB"));
var orders=main.GroupBy(x=>(x.Engine,x.Family,x.Order,x.Hits,x.Id)).Select(group=>
{
    var (engine,family,order,hits,id)=group.Key;
    return $"{engine},{family},{order},{hits},{id},{Median(group.Select(x=>x.Change)):F4},{Median(group.Select(x=>x.Ns)):F4}";
});
File.WriteAllLines(FileAt("Placement.csv"),orders.Prepend("engine,family,order,hits,policy,vsB,nsPerItem"));
var others=trials.Where(x=>x.N!=32 || x.Shape!="Array" || x.Order=="Repeat")
    .GroupBy(x=>(x.Engine,x.Input,x.Id)).Select(group=>
{
    var (engine,input,id)=group.Key;
    return $"{engine},{input},{id},{Median(group.Select(x=>x.Change)):F4},{Median(group.Select(x=>x.Ns)):F4},{group.Max(x=>x.Alloc):F4}";
});
File.WriteAllLines(FileAt("Controls.csv"),others.Prepend("engine,input,policy,vsB,nsPerItem,maxB"));

var finalists=new[]{"B","F1","G12","X02","X04","X08","X10"};
var images=new List<string>{"policy,exeBytes,PECodeBytes,sha256"};
foreach(var id in finalists)
{
    var path=FileAt($"images/{id}/net11.0/Smoke");
    string type=id=="B"?"RaiiTracker":id+"Tracker";
    Need(File.ReadAllText(Path.Combine(path,"test.log")).Trim()==type+" 3","Wrong image");
    images.Add(File.ReadAllText(Path.Combine(path,"image.csv")).Trim());
}
File.WriteAllLines(FileAt("Images.csv"),images);
var check=new List<string>{"env,suite,input,policy,ns,vsB"};
var verify=new List<Row>();
foreach(string gc in new[]{"workstation","server"})
foreach(string mode in new[]{"on","off","native"})
{
    var env=gc+"-"+mode;
    string engine=mode=="native"?"Native":"JIT";
    var folder=FileAt("confirm/net11.0/"+gc+"/"+mode);
    var input=File.ReadLines(Path.Combine(folder,"Pairs.csv")).Skip(1)
        .Select(l=>l.Split(',')).GroupBy(x=>(x[0],x[1])).ToDictionary(g=>g.Key,g=>
        {
            Need(g.Count()==9,"confirmation rounds");
            return Median(g.Select(v=>double.Parse(v[3])));
        });
    Need(input.Count==159*46 && File.ReadAllLines(Path.Combine(folder,"Masks.csv")).SequenceEqual(masks!),"confirmation matrix");
    foreach(var ((pattern,id),ns) in input)
    {
        var spec=pattern.Split('_');
        var delta=100*(ns/input[(pattern,"B")]-1);
        check.Add($"{env},Pairs,{pattern},{id},{ns:F5},{delta:F4}");
        if(spec[3]=="32" && spec[4]=="Array" && spec[1]!="Repeat")
            verify.Add(new(engine,env,pattern,id,spec[0],spec[1],int.Parse(spec[2]),32,spec[4],ns,delta,0));
    }
    if(mode=="native")continue;
    var runs=File.ReadLines(Path.Combine(folder,"Bdn.csv")).Skip(1)
        .Select(l=>l.Split(',')).GroupBy(x=>(x[0],x[2],x[1])).ToDictionary(g=>g.Key,g=>
        {
            Need(g.Count()==12,"BDN confirmation rounds");
            return Median(g.Select(v=>double.Parse(v[4])));
        });
    Need(runs.Count==11*finalists.Length,"BDN confirmation count");
    foreach(var ((suite,name,id),ns) in runs)
        check.Add($"{env},{suite},{name},{id},{ns:F5},{100*(ns/runs[(suite,name,"B")]-1):F4}");
}
File.WriteAllLines(FileAt("Confirm.csv"),check);

var markdown=new StringBuilder("# Registration, code size and working set\n\n");
var html=new StringBuilder("""
<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<title>RaiiTracker · G1–G5</title><style>
body{margin:0 auto;padding:2rem;max-width:1300px;color:#172e40;background:#f5f7fa;font:15px system-ui,sans-serif}
h1{font-size:2rem;margin:0}small{letter-spacing:.15em;font-weight:bold;color:#14726d}
summary{cursor:pointer;font-size:1.1rem;font-weight:650;margin:.5rem}
details{margin:1rem 0;background:white;padding:.6rem;border-radius:.6rem;border:1px solid #d5dee7}
section{overflow:auto;max-height:72vh}table{border-spacing:0;width:100%;font:14px/1.45 Consolas,monospace}
td,th{text-align:right;padding:.4rem .65rem;border-bottom:1px solid #e5ecf0;white-space:nowrap}
thead th{position:sticky;top:0;background:#173a52;color:white;z-index:2}tbody th{position:sticky;left:0;background:#f0f4f6}
tr:hover td,tr:hover th{outline:1px solid #456274}strong{color:#00655d}em{color:#a44123;font-style:normal}
</style><small>TEDTOOLKIT · RAII / WINDOWS X64</small><h1>批量注册性能与内存</h1>
<p>以 B32 为基准。<strong>绿色表示耗时减少</strong>，<em>橙色表示耗时增加</em>。单元格为各配置配对变化的中位数。
命中表示普通 Defer。点击标题展开，滚动查看全部版本。X 为组合，Y 为仅改写 B32 慢路径的对照。</p>
<p>选择重点看 0%、50%、100% 三组。工作集差值用 KiB 表示，极差为同配置三次进程测量的最大值减最小值，再跨配置取中位数。代码大小单位为字节。</p>
""");
void Paragraph(string text)=>markdown.AppendLine(text+"\n");
string Pct(double v)=>v.ToString("+0.00'%';-0.00'%';0.00'%'");
string N(double v)=>v.ToString("0.##");
void Table(string title,string[] columns,IEnumerable<string[]> rows,bool open=false)
{
    markdown.AppendLine("## "+title+"\n").AppendLine("| "+string.Join(" | ",columns)+" |")
        .AppendLine("|"+string.Join("|",columns.Select(x=>"---:"))+"|");
    html.Append("<details"+(open?" open":"")+"><summary>"+title+"</summary><section><table><thead><tr>");
    foreach(var col in columns)html.Append("<th>"+col+"</th>");
    html.Append("</tr></thead><tbody>");
    foreach(var row in rows)
    {
        Need(row.Length==columns.Length,"Columns");
        markdown.AppendLine("| "+string.Join(" | ",row)+" |");
        html.Append("<tr><th>"+row[0]+"</th>");
        foreach(var cell in row.Skip(1))
        {
            var color="";
            if(cell.EndsWith('%') && double.TryParse(cell[..^1],out var v))
            {
                var rgb=v<0?"14,158,129":"233,103,53";
                color=$" style='background:rgba({rgb},{Math.Min(.47,Math.Abs(v)*.013):F2})'";
            }
            html.Append($"<td{color}>{cell}</td>");
        }
        html.Append("</tr>");
    }
    markdown.AppendLine();
    html.Append("</tbody></table></section></details>");
}
Paragraph("All changes refer to elapsed time relative to B32. Negative values are faster. Each engine aggregates matched measurements across .NET 8–11. Rate columns use 32-element arrays. The score is the geometric mean of the three time ratios at zero, half and full hits. Treat closely spaced scores as ties. See the [protocol](../README.md) for input order, repetitions, scope and limitations.");
foreach(var engine in engines)
{
    var groups=results.Where(x=>x.Engine==engine && x.Id!="C").GroupBy(x=>x.Id).OrderBy(group=>Score(group));
    Table(engine+" / registration",["ID","Score",..rates.Select(i=>N(i*100.0/32)+"%")],
        groups.Select(group=>new[]{group.Key,Pct(Score(group))}.Concat(group.OrderBy(x=>x.Hits).Select(x=>Pct(x.Change))).ToArray()),true);
    Table(engine+" / misses and ordinary callbacks",["ID","State","From","Custom","Plain","Plain ns/item"],
        candidates.Select(id=>
        {
            var rows=main.Where(x=>x.Engine==engine && x.Id==id && (x.Hits==0 || x.Hits==32)).ToArray();
            return new[]{id}.Concat(new[]{"State","From","Custom","Plain"}.Select(k=>Pct(Rate(rows.Where(x=>x.Family==k)))))
                .Append(N(Median(rows.Where(x=>x.Hits==32).Select(x=>x.Ns)))).ToArray();
        }));
    Table(engine+" / independent .NET 11 repeat",["ID","0%","50%","100%","Again 0%","Again 50%","Again 100%"],
        finalists.Select(id=>new[]{id}.Concat(new[]{main.Where(x=>x.Env.StartsWith("net11.")),verify.AsEnumerable()}
            .SelectMany(set=>new[]{0,16,32}.Select(h=>Pct(Rate(set.Where(x=>x.Engine==engine && x.Id==id && x.Hits==h)))))).ToArray()));
    Table(engine+" / working set and code",["ID","Core B","All B","All versions B","WS MiB","WS Δ KiB","Range KiB","Private MiB","Managed KiB"],
        candidates.Select(id=>
        {
            var body=code.Where(x=>x.Engine==engine && x.Id==id).ToArray();
            var mem=memory.Where(x=>x.Engine==engine && x.Id==id).ToArray();
            double Diff(Memory m)=>m.Working-memory.Single(x=>x.Env==m.Env && x.Id=="B").Working;
            return new[]{id,N(Median(body.Select(x=>(double)x.Core))),N(Median(body.Select(x=>(double)x.Total))),
                N(Median(body.Select(x=>(double)x.Versions))),N(Median(mem.Select(x=>x.Working))/1048576),
                N(Median(mem.Select(Diff))/1024),N(Median(mem.Select(x=>x.Spread))/1024),
                N(Median(mem.Select(x=>x.Private))/1048576),N(Median(mem.Select(x=>x.Managed))/1024)};
        }));
}
Paragraph("BenchmarkDotNet uses a different workload. Registration appends 31 guards after one real registration, except for Cold (32 with no seeded prefix) and Overflow (64 after the prefix). Contention includes parallel scheduling and registration on one shared tracker. Lifecycle includes construction and disposal. Short monitoring iterations can be noisy.");
foreach(var suite in matched.GroupBy(x=>x.Input.Suite))
{
    var names=suite.Select(x=>x.Input.Input).Distinct().Order().ToArray();
    Table(".NET 11 BenchmarkDotNet / "+suite.Key,["ID",..names],candidates.Select(id=>
        new[]{id}.Concat(names.Select(k=>Pct(Median(suite.Where(x=>x.Input.Id==id && x.Input.Input==k).Select(x=>x.Change))))).ToArray()));
}
var repeatBdn=check.Skip(1).Select(x=>x.Split(',')).Where(x=>x[1]!="Pairs").ToArray();
var crossCheck=matched.GroupBy(x=>(x.Input.Suite,x.Input.Input)).Select(group=>
{
    var (suite,input)=group.Key;
    return new[]{suite+" / "+input}.Concat(finalists.Skip(1).SelectMany(id=>
        new[]{Pct(Median(group.Where(x=>x.Input.Id==id).Select(x=>x.Change))),
        Pct(Median(repeatBdn.Where(x=>x[1]==suite && x[2]==input && x[3]==id).Select(x=>double.Parse(x[5]))))})).ToArray();
});
Table(".NET 11 BenchmarkDotNet / first and repeat",["Workload",..finalists.Skip(1).SelectMany(id=>new[]{id,id+" again"})],crossCheck);
Table(".NET 11 separate Native AOT programs",["ID","File B","PE SizeOfCode B"],images.Skip(1).Select(line=>line.Split(',')[..3]));
foreach(var engine in engines)
{
    var scoped=main.Where(x=>x.Engine==engine && finalists.Contains(x.Id)).ToArray();
    var rows=new List<string[]>();
    foreach(int hit in new[]{4,8,16,24,28,31})
    foreach(var order in scoped.Where(x=>x.Hits==hit).GroupBy(x=>x.Order.StartsWith("Random")?"Random":x.Order))
        rows.Add([$"{hit}/32 {order.Key}",..finalists.Skip(1).Select(id=>Pct(Rate(order.Where(x=>x.Id==id))))]);
    Table(engine+" / placement",["Input",..finalists.Skip(1)],rows);
    var controls=trials.Where(x=>x.Engine==engine && finalists.Contains(x.Id) && (x.N!=32 || x.Shape!="Array" || x.Order=="Repeat"));
    Table(engine+" / direct arguments, size and sync ratio",["Input",..finalists.Skip(1)],controls.GroupBy(x=>x.Input).Select(group=>
        new[]{group.Key}.Concat(finalists.Skip(1).Select(id=>Pct(Median(group.Where(x=>x.Id==id).Select(x=>x.Change))))).ToArray()));
}
foreach(var group in main.GroupBy(x=>x.Env[(x.Env.IndexOf('-')+1)..]))
{
    var points=group.GroupBy(x=>(x.Id,x.Hits)).ToDictionary(x=>x.Key,x=>Rate(x));
    Table(group.Key+" / registration",["ID",..rates.Select(i=>N(i*100.0/32)+"%")],candidates.Select(id=>
        new[]{id}.Concat(rates.Select(h=>Pct(points[(id,h)]))).ToArray()));
}
Paragraph("The attributed JIT totals include the latest body observed per method, plus a separate sum across all emitted versions. Native figures use the compiler map for tracker methods and nested types. PE sizes use a separate published smoke app. Working set includes runtime and executable pages and varies between launches.");
File.WriteAllText(FileAt("Report.md"),markdown.ToString().Replace("\r\n","\n"));
File.WriteAllText(FileAt("Report.html"),html.Append("</html>").ToString());
Console.WriteLine($"BDN {matched.Length} cases. Memory {memory.Count*3} processes. {transitions.Count-1} probe groups.");

void ReadFootprint(string folder,string engine,string env,string[] ids)
{
    if(engine=="JIT")
    {
        var lines=File.ReadLines(Path.Combine(folder,"Events.csv")).Skip(1)
            .Select(x=>x.Split(',')).DistinctBy(x=>x[3]).ToArray();
        foreach(var id in ids)
        {
            var cls="TedToolkit.Raii."+(id=="B"?"Raii":id)+"Tracker";
            var all=lines.Where(x=>x[0]==cls || x[0].StartsWith(cls+"+",StringComparison.Ordinal)).ToArray();
            var latest=all.GroupBy(x=>x[2]).Select(group=>group.Last()).ToArray();
            var core=latest.Single(x=>x[1]=="TryTrackRangeCore");
            Need(core[5]=="520",env+" tier "+id);
            Need(latest.Any(x=>x[1]=="MoveNext") && latest.Any(x=>x[1]=="AddOverflow"),env+" helpers "+id);
            code.Add(new(engine,env,id,int.Parse(core[4]),latest.Sum(x=>int.Parse(x[4])),all.Sum(x=>int.Parse(x[4])),latest.Length));
        }
    }
    else
    {
        // C shares the baseline's type. Exclude the typed control's dedicated methods.
        var methods=System.Xml.Linq.XDocument.Load(Path.Combine(folder,"Native.map.xml"))
            .Root!.Elements("MethodCode").Select(x=>(Name:(string)x.Attribute("Name")!,Size:(int)x.Attribute("Length")!))
            .Where(x=>!x.Name.Contains("TrackEntries")).ToArray();
        foreach(var id in ids)
        {
            string prefix="Variants_TedToolkit_Raii_"+(id=="B"?"Raii":id)+"Tracker_";
            var all=methods.Where(x=>x.Name.StartsWith(prefix,StringComparison.Ordinal)).ToArray();
            int core=all.Single(x=>x.Name.EndsWith("__TryTrackRangeCore")).Size;
            int sum=all.Sum(x=>x.Size);
            Need(all.Any(x=>x.Name.EndsWith("MoveNext")) && sum>core,env+" native helpers "+id);
            code.Add(new(engine,env,id,core,sum,sum,all.Length));
        }
    }
    var path=Path.Combine(folder,"Resident.csv");
    if(!File.Exists(path) && args.Contains("partial"))return;
    var rows=File.ReadLines(path).Skip(1).Select(x=>x.Split(',')).ToArray();
    foreach(string id in ids)
    {
        var values=rows.Where(x=>x[1]==id).ToArray();
        Need(values.Length==3 && values.Select(x=>x[0]).Distinct().Count()==3,"RSS "+env+" "+id);
        double Col(int i)=>Median(values.Select(x=>double.Parse(x[i])));
        var ws=values.Select(x=>double.Parse(x[4])).ToArray();
        memory.Add(new(engine,env,id,Col(4),ws.Max()-ws.Min(),Col(5),Col(6),
            Median(values.Select(x=>double.Parse(x[4])-double.Parse(x[2])))));
    }
}


static double Rate(IEnumerable<Row> source) =>
    Median(source.GroupBy(x=>(x.Env,x.Family,Order:x.Order.StartsWith("Random")?"Random":x.Order))
        .Select(group=>Median(group.Select(x=>x.Change))));
static double Score(IEnumerable<Result> group) =>
    100*(Math.Exp(group.Where(x=>x.Hits is 0 or 16 or 32).Average(x=>Math.Log(1+x.Change/100)))-1);
static void Need(bool ok,string description)
{
    if(!ok)throw new InvalidDataException(description);
}
static double Median(IEnumerable<double> source)
{
    var a=source.Order().ToArray();
    return (a[(a.Length-1)/2]+a[a.Length/2])/2;
}
record Sample(double Ns,double Bytes);
record Row(string Engine,string Env,string Input,string Id,string Family,string Order,int Hits,int N,string Shape,double Ns,double Change,double Alloc);
record Result(string Engine,string Id,int Hits,double Change);
record Footprint(string Engine,string Env,string Id,int Core,int Total,int Versions,int Count);
record Memory(string Engine,string Env,string Id,double Working,double Spread,double Private,double Managed,double Growth);
record BDN(string Env,string Suite,string Input,string Id,double Ns);
