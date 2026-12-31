using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var root=Path.GetFullPath(args[0]);
bool pilot=args.Contains("pilot");
#if SHARED
bool shared=true;
#else
bool shared=false;
#endif
#if JOINED || SHARED
bool joined=true;
#else
bool joined=false;
#endif
int policyCount=shared?9:joined?8:43;
int regressionCount=shared?7:joined?6:37;
string reference=joined?"K3":"X04", second=shared?"L2":joined?"K1":"BX";
string shiftReference=joined?"K3":"H34", shiftSecond=shared?"L2":joined?"I41":"H52";
var trials=new List<Row>();
var results=new List<Result>();
var tests=new List<string>{"tfm,gc,mode,profile,official,regression,races,boundaries,schedules"};
var bytesByMethod=new List<string>{"engine,environment,policy,owner,method,size,flags"};
var code=new List<Footprint>();
var hashes=new List<string>{"environment,policy,coreBytes,mapHash"};
var memory=new List<Memory>();
var bdn=new List<BDN>();

var transitions=new List<string>{"environment,policy,position,alive,attempts"};
var header=$"engine,settings,input,policy,ns,p25,p75,bytesMax,vsB,vs{reference},vs{second},pairedVsB";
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
    if(pilot)
    {
        if(!File.Exists(PathOf("Pairs.csv")))continue;
        try { if(File.ReadLines(PathOf("Pairs.csv")).Count()!=1+384*9*policyCount)continue; }
        catch(IOException) { continue; } // A live process still owns the file.
    }
    string meta=File.ReadAllText(PathOf("Pairs.env")).Trim();
    Need(meta.Contains($"X64 {gc} heaps={(gc=="server"?4:1)} {mode} native={native}"),meta);
    var here=File.ReadAllLines(PathOf("Masks.csv"));
    masks??=here;
    Need(here.SequenceEqual(masks) && here.Length==385,"Schedules "+env);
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
    Need(policies.Length==policyCount && indexed.Count==384*policies.Length,env);
    foreach(string input in masks.Skip(1).Select(x=>x.Split(',')[0]))
    {
        var baseline=indexed[(input,"B")];
        var b=Median(baseline.Select(x=>x.Ns));
        var f=Median(indexed[(input,reference)].Select(x=>x.Ns));
        var bx=Median(indexed[(input,second)].Select(x=>x.Ns));
        var spec=input.Split('_');
        foreach(string id in policies)
        {
            var xs=indexed[(input,id)];
            Need(xs.Count==9,env+" "+input);
            var ns=xs.Select(x=>x.Ns).Order().ToArray();
            var alloc=xs.Max(x=>x.Bytes);
            var change=100*(ns[4]/b-1);
            var paired=Median(xs.Zip(baseline,(v,w)=>100*(v.Ns/w.Ns-1)));
            detail.WriteLine($"{engine},{env},{input},{id},{ns[4]:F5},{ns[2]:F5},{ns[6]:F5},{alloc:F4},{change:F4},{100*(ns[4]/f-1):F4},{100*(ns[4]/bx-1):F4},{paired:F4}");
            trials.Add(new(engine,env,input,id,spec[0],spec[1],int.Parse(spec[2]),int.Parse(spec[3]),spec[4],ns[4],change,alloc,100*(ns[4]/f-1),100*(ns[4]/bx-1)));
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
        Need(checks.Contains($"Schedules {id} passed=235"),id+" extra inputs");
        if(!native)Need(checks.Contains($"Layout {id} tracker=40 owner=32 cache=32 overflow=0"),id+" memory");
    }
    tests.Add($"{tfm},{gc},{mode},{meta},{CountTests("Tests",116)},{CountTests("Regression",116*regressionCount)},{p.Length*24},{p.Length*152},{p.Length*235}");
    if(!native && gc=="workstation")
    {
        var probe=File.ReadAllLines(PathOf("Transitions.csv")).Skip(1).ToArray();
        Need(probe.Length==10*p.Length,"Probe");
        transitions.AddRange(probe.Select(x=>env+","+x));
    }
    if(!args.Contains("training") && !native && tfm=="net11.0")
    {
        var bdnGroups=File.ReadLines(PathOf("Bdn.csv")).Skip(1).Select(x=>x.Split(',')).GroupBy(x=>(x[0],x[1],x[2])).ToArray();
        Need(bdnGroups.Length==29*p.Length,env+" benchmark count");
        foreach(var group in bdnGroups)
        {
            var (suite,id,input)=group.Key;
            Need(group.Count()==12 && group.All(v=>double.Parse(v[4])>0),env+" BDN");
            bdn.Add(new(env,suite,input,id,Median(group.Select(v=>double.Parse(v[4]))),group.First()[5]));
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
var focus=trials.Where(x=>x.Shape is "Periodic" or "Special" or "Boundary" && x.Id!="C")
    .GroupBy(x=>(x.Engine,x.Input,x.Id)).Select(group=>
    {
        var r=group.First();
        return new Phase(r.Engine,r.Input,r.Shape,r.Order,r.Id,r.Hits,
            Median(group.Select(x=>x.Change)),Median(group.Select(x=>x.VsX)),Median(group.Select(x=>x.VsBX)),
            Median(group.Select(x=>x.Ns)),group.Count(x=>x.Change<0),group.Count());
    }).ToArray();
File.WriteAllLines(FileAt("Stress.csv"),focus.Select(x=>
    $"{x.Engine},{x.Input},{x.Id},{x.Change:F4},{x.X:F4},{x.BX:F4},{x.Ns:F5},{x.Wins},{x.Count}")
    .Prepend($"engine,input,policy,vsB,vs{reference},vs{second},ns,wins,total"));
var tails=new List<string>{$"engine,shape,policy,median,p95,max,slowestRelativeToB,worstVs{reference},slowestRelativeTo{reference}"};
foreach(var group in focus.GroupBy(x=>(x.Engine,x.Shape,x.Id)))
{
    var ordered=group.OrderBy(x=>x.Change).ToArray();
    var worstX=group.MaxBy(x=>x.X)!;
    var x=ordered[^1];
    tails.Add($"{x.Engine},{x.Shape},{x.Id},{Median(ordered.Select(y=>y.Change)):F4},{ordered[(int)Math.Ceiling(.95*ordered.Length)-1].Change:F4},{x.Change:F4},{x.Input},{worstX.X:F4},{worstX.Input}");
}
File.WriteAllLines(FileAt("Tails.csv"),tails);
// Contrast phase changes within a family, period and polarity. Some periods
// do not divide 32. Equal-hit groups separate alignment from frequency.
var gaps=new List<string>{"engine,policy,family,period,polarity,hits,phases,min,fastestPhase,max,slowestPhase,spreadPoints"};
var periodicOnly=focus.Where(x=>x.Shape=="Periodic").ToArray();
foreach(bool byHits in new[]{true,false})
foreach(var group in periodicOnly.GroupBy(x=>(x.Engine,x.Id,Family:x.Input.Split('_')[0],Period:x.Order[1],Polarity:x.Order[2],Hits:byHits?x.Hits:-1)))
{
    var (engine,id,family,period,polarity,hits)=group.Key;
    var best=group.MinBy(x=>x.Change)!;
    var worst=group.MaxBy(x=>x.Change)!;
    gaps.Add($"{engine},{id},{family},{period},{polarity},{hits},{group.Count()},{best.Change:F4},{best.Order[3..]},{worst.Change:F4},{worst.Order[3..]},{worst.Change-best.Change:F4}");
}
File.WriteAllLines(FileAt("Phases.csv"),gaps);

if(pilot)return;

File.WriteAllLines(FileAt("NativeCores.csv"),hashes);
File.WriteAllLines(FileAt("Methods.csv"),bytesByMethod);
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
Need(code.Count==24*candidates.Length && (args.Contains("training") || memory.Count==code.Count),"matrix incomplete");
File.WriteAllLines(FileAt("Validation.csv"),tests);
File.WriteAllLines(FileAt("Liveness.csv"),transitions);
var matched=bdn.Select(x=>(Input:x,Change:100*(x.Ns/bdn.Single(y=>y.Suite==x.Suite && y.Input==x.Input && y.Env==x.Env && y.Id=="B").Ns-1))).ToArray();
File.WriteAllLines(FileAt("Benchmarks.csv"),matched.Select(x=>
    $"{x.Input.Env},{x.Input.Suite},{x.Input.Input},{x.Input.Id},{x.Input.Ns:F4},{x.Change:F4},{x.Input.Bytes}").Prepend("env,suite,input,policy,nsPerBatch,vsB,bytes"));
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

var allocRounds=new List<string>{"run,env,train,actual,policy,round,bytes"};
// Match every policy to the baseline in the same process before pooling environments.
string[] trains=["Plain","State","From","Custom","Equal","Poly","Blend"];
string[] actuals=[..trains,"Erased","Long","Alternate"];
string[] modes=["on","off","native"];
string[] highlight=joined?candidates:["B","H34","H52","I11","I12","I21","I22","I23","I35","I52","J12","J31","J32","J42","K1","K2","K3","K4","K5","K6","K7"];
var changes=new List<Change>();
var rawShift=new List<string>{$"run,environment,train,actual,policy,ns,p25,p75,vsB,vs{shiftReference},vs{shiftSecond},pairedVsB,maxBytesInRound"};
foreach(int run in args.Contains("first") ? new[]{0}:new[]{0,1})
foreach(string tfm in new[]{"net11.0","net10.0","net9.0","net8.0"})
foreach(string gc in new[]{"workstation","server"})
foreach(string mode in modes)
foreach(string train in trains)
{
    string folder=FileAt($"shift{run}/{tfm}/{gc}/{mode}/{train}");
    string env=$"{tfm}-{gc}-{mode}";
    var profile=File.ReadAllText(Path.Combine(folder,"Shift.env")).Trim();
    Need(profile.Contains($"X64 {gc} heaps={(gc=="server"?4:1)} {mode} native={mode=="native"}"),env);
    var groups=File.ReadLines(Path.Combine(folder,"Shift.csv")).Skip(1).Select(x=>x.Split(','))
        .GroupBy(x=>(x[1],x[2])).ToDictionary(g=>g.Key,g=>
        {
            var xs=g.ToArray();
            foreach(var x in xs.Where(r=>r[5]!="0"))allocRounds.Add($"{run},{env},{train},{x[1]},{x[2]},{x[3]},{x[5]}");
            Need(xs.Length==13 && xs.Select((x,i)=>x[0]==train && int.Parse(x[3])==i && double.Parse(x[4])>0).All(x=>x),env+" "+train);
            return (Ns:xs.Select(x=>double.Parse(x[4])).ToArray(),Allocation:xs.Max(x=>long.Parse(x[5])));
        });
    Need(groups.Count==actuals.Length*candidates.Length,"input grid "+env);
    foreach(string target in actuals)
    {
        var b=groups[(target,"B")].Ns;
        var basis=Median(b);
        var h34=Median(groups[(target,shiftReference)].Ns);
        var h52=Median(groups[(target,shiftSecond)].Ns);
        foreach(string id in candidates)
        {
            var (series,alloc)=groups[(target,id)];
            var ns=series.Order().ToArray();
            double diff=100*(ns[6]/basis-1);
            changes.Add(new(run,env,mode,train,target,id,ns[6],diff));
            var paired=Median(series.Zip(b,(v,w)=>100*(v/w-1)));
            rawShift.Add($"{run},{env},{train},{target},{id},{ns[6]:F6},{ns[3]:F6},{ns[9]:F6},{diff:F4},{100*(ns[6]/h34-1):F4},{100*(ns[6]/h52-1):F4},{paired:F4},{alloc}");
        }
    }
}
File.WriteAllLines(FileAt("Training.csv"),rawShift);
#if JOINED
Effects.Write(FileAt("Effects.csv"),changes);
#endif
File.WriteAllLines(FileAt("Allocations.csv"),allocRounds);
var cells=changes.SelectMany(x=>x.Env.StartsWith("net11.") ?
    new[]{(x.Run==0?"all":"repeat",x),(x.Run==0?"first11":"repeat11",x)} : new[]{(x.Run==0?"all":"repeat",x)})
    .GroupBy(t=>(Scope:t.Item1,t.x.Run,t.x.Mode,t.x.Train,t.x.Actual,t.x.Id)).Select(g=>
    {
        var (scope,run,mode,train,actual,id)=g.Key;
        return new Cell(run,scope,mode,train,actual,id,Median(g.Select(v=>v.x.Ratio)),Median(g.Select(v=>v.x.Ns)),g.Count());
    }).ToArray();
var pointsByKey=cells.ToDictionary(x=>(x.Scope,x.Mode,x.Id,x.Train,x.Actual));
File.WriteAllLines(FileAt("Cells.csv"),cells.Select(c=>
    $"{c.Scope},{c.Mode},{c.Train},{c.Actual},{c.Id},{c.Ratio:F4},{c.Ns:F6},{c.Count}")
    .Prepend("scope,mode,train,actual,policy,vsB,ns,configurations"));
var summaryRows=new List<string>{"scope,mode,policy,matched,mismatch,p95,max,worstTrain,worstActual,plain,state,from,custom,equal,poly,blend,erased,long,alternate"};
foreach(var group in cells.GroupBy(x=>(x.Scope,x.Mode,x.Id)))
{
    var (scope,mode,id)=group.Key;
    var same=group.Where(c=>c.Train==c.Actual).ToArray();
    var other=group.Where(c=>c.Train!=c.Actual && trains.Contains(c.Actual)).OrderBy(x=>x.Ratio).ToArray();
    Need(other.Length==42 && same.Length==7 && group.Count()==70,"cell coverage");
    var high=other[^1];
    string inputs=string.Join(",",actuals.Select(a=>Median(group.Where(x=>x.Actual==a && x.Train!=a).Select(x=>x.Ratio)).ToString("F4")));
    summaryRows.Add($"{scope},{mode},{id},{Median(same.Select(x=>x.Ratio)):F4},{Median(other.Select(x=>x.Ratio)):F4},{other[39].Ratio:F4},{high.Ratio:F4},{high.Train},{high.Actual},{inputs}");
}
File.WriteAllLines(FileAt("Mismatch.csv"),summaryRows);
if(args.Contains("first"))return;
var pairedShift=new List<string>{"scope,mode,policy,train,actual,first,repeat,firstWorst,repeatWorst"};
foreach(var (initial,later) in new[]{("all","repeat"),("first11","repeat11")})
foreach(string mode in modes)
foreach(string id in candidates)
{
    var set=cells.Where(x=>x.Mode==mode && x.Id==id && x.Scope==initial && x.Train!=x.Actual && trains.Contains(x.Actual)).ToArray();
    var first=set.MaxBy(c=>c.Ratio)!;
    var again=set.Select(x=>pointsByKey[(later,mode,id,x.Train,x.Actual)]).MaxBy(c=>c.Ratio)!;
    foreach(var x in set)
        pairedShift.Add($"{initial},{mode},{id},{x.Train},{x.Actual},{x.Ratio:F4},{pointsByKey[(later,mode,id,x.Train,x.Actual)].Ratio:F4},{x==first},{x.Train==again.Train && x.Actual==again.Actual}");
}
File.WriteAllLines(FileAt("Repeat.csv"),pairedShift);
Console.WriteLine($"{changes.Count*13:N0} shift measurements, {changes.Count:N0} medians");

// A different training distribution also moves B. Normalize both measurements
// to the local B before comparing them for the same actual input.
var lookup=changes.ToDictionary(x=>(x.Run,x.Env,x.Train,x.Actual,x.Id));
var penalties=new List<string>{"run,mode,policy,train,actual,relativeDelta,absoluteDelta,bDelta,settings"};
foreach(var g in changes.Where(x=>x.Train!=x.Actual && trains.Contains(x.Actual))
    .GroupBy(x=>(x.Run,x.Mode,x.Id,x.Train,x.Actual)))
{
    var (run,mode,id,t,a)=g.Key;
    Change Matched(Change x)=>lookup[(run,x.Env,a,a,id)];
    var effect=Median(g.Select(x=>100*((100+x.Ratio)/(100+Matched(x).Ratio)-1)));
    var absolute=Median(g.Select(x=>100*(x.Ns/Matched(x).Ns-1)));
    var b=Median(g.Select(x=>100*(lookup[(run,x.Env,t,a,"B")].Ns/lookup[(run,x.Env,a,a,"B")].Ns-1)));
    penalties.Add($"{run},{mode},{id},{t},{a},{effect:F4},{absolute:F4},{b:F4},{g.Count()}");
}
File.WriteAllLines(FileAt("Penalty.csv"),penalties);
var totalsCsv = new List<string>{"mode,policy,zero,half,full,matched,different,p95,worst,core,all,versions,wsMiB,pairedKiB,spreadKiB,adjustedKiB,privateMiB,managedKiB"};
foreach(var mode in modes)
foreach(var id in candidates)
{
    var pool=main.Where(x=>x.Id==id && x.Env.EndsWith("-"+mode)).ToArray();
    var entries=code.Where(x=>x.Id==id && x.Env.EndsWith("-"+mode)).ToArray();
    var reads=memory.Where(x=>x.Id==id && x.Env.EndsWith("-"+mode)).ToArray();
    double Diff(Memory x)=>x.Working-memory.Single(b=>b.Id=="B" && b.Env==x.Env).Working;
    double Adjusted(Memory x)=>x.Growth-memory.Single(b=>b.Id=="B" && b.Env==x.Env).Growth;
    string history=string.Join(",",summaryRows.Single(row=>row.StartsWith($"all,{mode},{id},",StringComparison.Ordinal)).Split(',')[3..7]);
    string measurements=string.Join(",",new double[]{
        Median(entries.Select(x=>(double)x.Core)),Median(entries.Select(x=>(double)x.Total)),Median(entries.Select(x=>(double)x.Versions)),
        Median(reads.Select(x=>x.Working))/1048576,Median(reads.Select(Diff))/1024,Median(reads.Select(x=>x.Spread))/1024,
        Median(reads.Select(Adjusted))/1024,Median(reads.Select(x=>x.Private))/1048576,Median(reads.Select(x=>x.Managed))/1024
    }.Select(x=>x.ToString("F3")));
    string ratesByMode=string.Join(",",new[]{0,16,32}.Select(k=>Rate(pool.Where(x=>x.Hits==k)).ToString("F4")));
    totalsCsv.Add($"{mode},{id},{ratesByMode},{history},{measurements}");
}
File.WriteAllLines(FileAt("Summary.csv"),totalsCsv);
Console.WriteLine($"Warm registration, n<=32: {trials.Count(x=>x.N<=32 && x.Alloc!=0)} nonzero in {trials.Count(x=>x.N<=32)}. Nonzero shift cells: {rawShift.Skip(1).Count(x=>!x.EndsWith(",0",StringComparison.Ordinal))}.");
if(args.Contains("training"))return;
var finalists=highlight;
var images=new List<string>{"policy,exeBytes,PECodeBytes,sha256"};
foreach(var id in candidates)
{
    var path=FileAt($"images/{id}/net11.0/Smoke");
    string type=id=="B"?"RaiiTracker":id+"Tracker";
    Need(File.ReadAllText(Path.Combine(path,"test.log")).Trim()==type+" 3","Wrong image");
    images.Add(File.ReadAllText(Path.Combine(path,"image.csv")).Trim());
}
File.WriteAllLines(FileAt("Images.csv"),images);
var markdown=new StringBuilder("# Inlining, training mismatch and memory\n\n");
var html=new StringBuilder("""
<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<title>RaiiTracker · I1–K7</title><style>
body{margin:0 auto;padding:2rem;max-width:1300px;color:#172e40;background:#f5f7fa;font:15px system-ui,sans-serif}
h1{font-size:2rem;margin:0}small{letter-spacing:.15em;font-weight:bold;color:#14726d}
summary{cursor:pointer;font-size:1.1rem;font-weight:650;margin:.5rem}
details{margin:1rem 0;background:white;padding:.6rem;border-radius:.6rem;border:1px solid #d5dee7}
section{overflow:auto;max-height:72vh}table{border-spacing:0;width:100%;font:14px/1.45 Consolas,monospace}
td,th{text-align:right;padding:.4rem .65rem;border-bottom:1px solid #e5ecf0;white-space:nowrap}
thead th{position:sticky;top:0;background:#173a52;color:white;z-index:2}tbody th{position:sticky;left:0;background:#f0f4f6}
tr:hover td,tr:hover th{outline:1px solid #456274}strong{color:#00655d}em{color:#a44123;font-style:normal}
</style><small>TEDTOOLKIT · RAII / WINDOWS X64</small><h1>预热与实际输入不一致时的注册性能</h1>
<p>以 B32 为基准。<strong>绿色表示耗时减少</strong>，<em>橙色表示耗时增加</em>。单元格为各配置配对变化的中位数。
命中表示普通 Defer。点击标题展开，滚动查看全部版本。on 和 off 表示 Tiered PGO 开关。Same 代表同分布，Different 为 42 个不匹配组合的中位数。p95 和 Max 按这 42 个组合统计。</p>
<p>Equal 为四类均分，Poly 为 32 种同步派生类，Blend 为普通和带状态各半。工作集差值用 KiB 表示，极差为同配置三次进程测量的最大值减最小值，再跨配置取中位数。代码大小单位为字节。</p>
""");
// The heatmap embeds only aggregated timing cells. No external dependencies or network access.
html.Append("""
<style>
#scan{background:white;padding:1rem;border-radius:.7rem;border:1px solid #d5dee7;margin:1rem 0}
select{margin:.3rem 1rem .3rem .3rem;font:inherit;padding:.45rem;border:1px solid #99b4c6;border-radius:.35rem}
#grid .same{box-shadow:inset 0 0 0 2px #275377}
#scan small{letter-spacing:normal}
</style>
<div id="scan">
<label>实现<select id="candidate"></select></label>
<label>环境<select id="mode"><option value="on">JIT · PGO 开</option><option value="off">JIT · PGO 关</option><option value="native">Native AOT</option></select></label>
<label>轮次<select id="scope"><option value="all">.NET 8–11 首轮</option><option value="repeat">.NET 8–11 逆序复测</option><option value="first11">.NET 11 首轮</option><option value="repeat11">.NET 11 逆序复测</option></select></label>
<p><small>行是预热类型，列是实际类型。蓝框代表相同分布。悬停查看每项耗时中位数。最后三列只参加实测。</small></p>
<section><table id="grid"></table></section>
<p>Plain 为普通 Defer，State 为 Defer&lt;int&gt;，Custom 为自定义派生类。Erased 按接口类型调用 From，Long 为 Defer&lt;long&gt;，Alternate 交替使用普通 Defer 与自定义派生类。</p>
</div><script>
const rows=
""");
html.Append(System.Text.Json.JsonSerializer.Serialize(cells.Select(x=>new object[]{
    x.Scope,x.Mode,x.Id,x.Train,x.Actual,Math.Round(x.Ratio,3),Math.Round(x.Ns,3),x.Count})));
html.Append("""
;
const byId = id=> document.getElementById(id);
const items = n=>[...new Set(rows.map(r=>r[n]))];
const strategies=items(2),trains=items(3),inputs=items(4);
for (const id of strategies) byId('candidate').add(new Option(id,id));
byId('candidate').value='K3';
function renderGrid(){
 const list=rows.filter(r=>r[0]===byId('scope').value && r[1]===byId('mode').value && r[2]===byId('candidate').value);
 const table=byId('grid');
 table.replaceChildren();
 const tr=table.createTHead().insertRow();
 for(const label of ['预热 ↓ / 实测 →',...inputs])tr.appendChild(document.createElement('th')).textContent=label;
 const body=table.createTBody();
 for (const t of trains) {
   const row=body.insertRow();
   row.appendChild(document.createElement('th')).textContent=t;
   for(const a of inputs) {
     const r=list.find(x=>x[3]===t && x[4]===a);
     const v=r[5], td=row.insertCell();
     td.textContent=(v>0?'+':'')+v.toFixed(2)+'%';
     td.title=r[6].toFixed(2)+' ns/项 · '+r[7]+' 组环境';
     if(t===a) td.className='same';
     td.style.background='rgba('+(v<0?'14,158,129':'233,103,53')+','+Math.min(.55,Math.abs(v)*.018)+')';
   }
 }
}
for(const s of document.querySelectorAll('#scan select'))s.addEventListener('change',renderGrid);
renderGrid();
</script>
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
Paragraph("Periodic covers 174 inputs. H means one hit per period and M means one miss. The suffix is the zero-based phase. For each input the matched change is the median across environments. The observed maximum selects the largest of these medians. It is sensitive to noise and differs from the exact minimum number of fast hits. Special includes aligned and avoided positions and dynamic-programming examples for 8, 16 and 24 hits.");
Paragraph("Seven training profiles each run in a new process. The matching grid has 7 diagonal cells and 42 different train/actual cells. Erased, Long and Alternate are extra holdouts. Compare per-input ratios inside each process before taking the median over the eight GC/framework settings for each mode. The p95 and maximum describe those 42 medians. They are not latency bounds. The repeat reverses the target and policy lists. Native AOT and JIT without dynamic PGO act as controls for noise and non-PGO warmup effects.");
Paragraph("The paired training effect holds the actual input fixed. Compare each change of training with matching training, dividing the candidate/B ratio in the first process by its counterpart in the matching process. This controls for B moving too. Use the AOT and PGO-off rows as noise controls.");
foreach(string mode in modes)
{
    var effects=penalties.Skip(1).Select(x=>x.Split(',')).Where(x=>x[0]=="0" && x[1]==mode).ToArray();
    Table(mode+" / changing training with the same target",["ID","Median","p95","Max","Train","Target","Candidate Δ","B Δ"],candidates.Select(id=>
    {
        var ordered=effects.Where(x=>x[2]==id).OrderBy(x=>double.Parse(x[5])).ToArray();
        var top=ordered[^1];
        return new[]{id,Pct(Median(ordered.Select(x=>double.Parse(x[5])))),Pct(double.Parse(ordered[39][5])),Pct(double.Parse(top[5])),top[3],top[4],Pct(double.Parse(top[6])),Pct(double.Parse(top[7]))};
    }));
    var rows=summaryRows.Skip(1).Select(x=>x.Split(',')).Where(x=>x[0]=="all" && x[1]==mode).ToArray();
    Table(mode+" / different training and actual input",["ID","Same","Different","p95","Max","Training","Actual",..actuals],
        rows.OrderBy(r=>double.Parse(r[5])).Select(r=>new[]{r[2]}.Concat(r[3..7].Select(a=>Pct(double.Parse(a))))
            .Concat(r[7..9]).Concat(r[9..].Select(a=>Pct(double.Parse(a)))).ToArray()),mode=="on");
    Table(mode+" / change by training and target",["Train → actual",..highlight],trains.SelectMany(t=>actuals.Select(a=>
        new[]{t+" → "+a}.Concat(highlight.Select(id=>Pct(pointsByKey[("all",mode,id,t,a)].Ratio))).ToArray())));
    foreach(var (initial,later) in new[]{("all","repeat"),("first11","repeat11")})
    {
    var repeat=summaryRows.Skip(1).Select(row=>row.Split(',')).Where(x=>(x[0]==initial || x[0]==later) && x[1]==mode).ToDictionary(x=>(x[0],x[2]));
    Table(mode+(initial=="all"?" / full independent repeat":" / .NET 11 independent repeat"),["ID","Median","Again","p95","Again","Max","Again","First worst pair","Same pair again"],
        candidates.Select(id=>
        {
            var a=repeat[(initial,id)];var b=repeat[(later,id)];
            return new[]{id}.Concat(new[]{4,5,6}.SelectMany(k=>new[]{Pct(double.Parse(a[k])),Pct(double.Parse(b[k]))}))
                .Append(a[7]+" → "+a[8]).Append(Pct(pointsByKey[(later,mode,id,a[7],a[8])].Ratio)).ToArray();
        }));
    }
    Table(mode+" / size and resident memory",["ID","Core B","Total B","All versions B","MiB","Δ KiB","Spread KiB","Private MiB","Managed KiB"],
        candidates.Select(id=>
        {
            var body=code.Where(x=>x.Env.EndsWith("-"+mode) && x.Id==id).ToArray();
            var mem=memory.Where(x=>x.Env.EndsWith("-"+mode) && x.Id==id).ToArray();
            double Diff(Memory m)=>m.Working-memory.Single(x=>x.Env==m.Env && x.Id=="B").Working;
            return new[]{id,N(Median(body.Select(x=>(double)x.Core))),N(Median(body.Select(x=>(double)x.Total))),
                N(Median(body.Select(x=>(double)x.Versions))),N(Median(mem.Select(x=>x.Working))/1048576),
                N(Median(mem.Select(Diff))/1024),N(Median(mem.Select(x=>x.Spread))/1024),
                N(Median(mem.Select(x=>x.Private))/1048576),N(Median(mem.Select(x=>x.Managed))/1024)};
        }));
}
var observed=allocRounds.Skip(1).Select(x=>x.Split(',')).ToArray();
Paragraph("Allocations counts all positive managed allocation readings. A round covers 32 calls with 32 guards each. Guard construction and cleanup lie outside the measured interval. Unlisted rounds had zero measured managed bytes.");
Table("Nonzero allocations at target transitions",["Scope","Mode","Round (zero based)","Policy-rounds","B rounds","Largest bytes"],observed
    .GroupBy(x=>(x[0],x[1],x[5])).OrderBy(x=>x.Key).Select(group=>new[]{
        group.Key.Item1=="0"?"First":"Repeat",group.Key.Item2,group.Key.Item3,group.Count().ToString(),
        group.Count(x=>x[4]=="B").ToString(),group.Max(x=>long.Parse(x[6])).ToString()}));
var highlights=highlight;
foreach(var engine in engines)
{
    var here=focus.Where(x=>x.Engine==engine).ToArray();
    foreach(string shape in new[]{"Periodic","Special"})
    {
        var summary=here.Where(x=>x.Shape==shape).GroupBy(x=>x.Id).Select(group=>
        {
            var sorted=group.OrderBy(x=>x.Change).ToArray();
            var high=sorted[^1];
            return new[]{group.Key,Pct(Median(sorted.Select(x=>x.Change))),
                Pct(sorted[(int)Math.Ceiling(.95*sorted.Length)-1].Change),Pct(high.Change),high.Input,
                Pct(Median(group.Select(x=>x.X))),Pct(group.Max(x=>x.X))};
        });
        Table(engine+" / "+shape+" tails",["ID","Median","p95","Max","Max input vs B",$"Median vs {reference}",$"Max vs {reference}"],summary,false);
    }
    var periodic=here.Where(x=>x.Shape=="Periodic").ToArray();
    foreach(char kind in new[]{'H','M'})
    {
        var periods=new[]{2,3,4,5,7,8};
        Table(engine+" / "+(kind=='H'?"one hit":"one miss")+" per period, worst phase across families",
            ["ID",..periods.Select(x=>"k="+x)],candidates.Select(id=>new[]{id}.Concat(periods.Select(k=>
                Pct(periodic.Where(x=>x.Id==id && x.Order.StartsWith($"P{k}{kind}")).GroupBy(x=>x.Order)
                    .Max(a=>Median(a.Select(x=>x.Change)))))).ToArray()));
    }
    foreach(string shape in new[]{"Periodic","Special","Boundary"})
    {
        var rows=here.Where(x=>x.Shape==shape).GroupBy(x=>x.Order+" / "+x.Hits+" hits / "+x.Input.Split('_')[3]).Select(group=>
            new[]{group.Key}.Concat(highlights.Select(id=>Pct(Median(group.Where(x=>x.Id==id).Select(x=>x.Change))))).ToArray());
        Table(engine+" / "+shape+" by order, median over miss families",["Order",..highlights],rows);
    }
}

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
string[] confirmIds=joined?candidates:["B","H34","H52","I12","I22","I33","J31","J41","K1","K2","K3","K4","K5","K6","K7"];
var confirm=new List<string>{"gc,mode,suite,input,policy,ns,vsB,bytes"};
foreach(string gc in new[]{"workstation","server"})
foreach(string mode in new[]{"on","off"})
{
    var dir=FileAt($"confirm/net11.0/{gc}/{mode}");
    var again=File.ReadLines(Path.Combine(dir,"Bdn.csv")).Skip(1).Select(x=>x.Split(','))
        .GroupBy(x=>(x[0],x[2],x[1])).ToDictionary(g=>g.Key,g=>
        {
            Need(g.Count()==12 && g.All(v=>double.Parse(v[4])>0),"BDN confirmation");
            return (Ns:Median(g.Select(v=>double.Parse(v[4]))),Bytes:g.First()[5]);
        });
    Need(again.Count==29*confirmIds.Length,"BDN shortlist "+dir);
    foreach(var ((suite,input,id),run) in again)
        confirm.Add($"{gc},{mode},{suite},{input},{id},{run.Ns:F6},{100*(run.Ns/again[(suite,input,"B")].Ns-1):F4},{run.Bytes}");
}
File.WriteAllLines(FileAt("Confirm.csv"),confirm);
var secondary=confirm.Skip(1).Select(x=>x.Split(',')).ToArray();
Table("BenchmarkDotNet / first and repeat",["Batch",..confirmIds.Skip(1).SelectMany(x=>new[]{x,x+" again"})],
    matched.GroupBy(x=>(x.Input.Suite,x.Input.Input)).Select(group=>
    {
        var (suite,input)=group.Key;
        return new[]{suite+" / "+input}.Concat(confirmIds.Skip(1).SelectMany(id=>new[]{
            Pct(Median(group.Where(x=>x.Input.Id==id).Select(x=>x.Change))),
            Pct(Median(secondary.Where(x=>x[2]==suite && x[3]==input && x[4]==id).Select(x=>double.Parse(x[6]))))})).ToArray();
    }));
Table(".NET 11 separate Native AOT programs",["ID","File B","PE SizeOfCode B"],images.Skip(1).Select(line=>line.Split(',')[..3]));
foreach(var engine in engines)
{
    var scoped=main.Where(x=>x.Engine==engine && finalists.Contains(x.Id)).ToArray();
    var rows=new List<string[]>();
    foreach(int hit in new[]{4,8,16,24,28,31})
    foreach(var order in scoped.Where(x=>x.Hits==hit).GroupBy(x=>x.Order.StartsWith("Random")?"Random":x.Order))
        rows.Add([$"{hit}/32 {order.Key}",..finalists.Skip(1).Select(id=>Pct(Rate(order.Where(x=>x.Id==id))))]);
    Table(engine+" / placement",["Input",..finalists.Skip(1)],rows);
    var controls=trials.Where(x=>x.Engine==engine && finalists.Contains(x.Id) && (x.Shape is not ("Special" or "Periodic") && (x.N!=32 || x.Shape!="Array" || x.Order=="Repeat")));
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
if(shared)html.Replace("I1–K7","K3 / L2 / M1–M5").Replace(".value='K3'",".value='M2'");
else if(joined)html.Replace("I1–K7","K1 / K3 / I4.1 / L").Replace(".value='K3'",".value='L1'");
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
            var core=latest.Single(x=>x[1]==(id=="I22"?"TryTrackRange":"TryTrackRangeCore"));
            foreach(var x in latest)bytesByMethod.Add($"{engine},{env},{id},{x[0]},{x[1]},{x[4]},{x[5]}");
            Need(core[5]=="520",env+" tier "+id);
            Need(latest.Any(x=>x[1]=="MoveNext") && latest.Any(x=>x[1]=="AddOverflow"),env+" helpers "+id);
            code.Add(new(engine,env,id,int.Parse(core[4]),latest.Sum(x=>int.Parse(x[4])),all.Sum(x=>int.Parse(x[4])),latest.Length));
        }
    }
    else
    {
        // C shares the baseline's type. Exclude the typed control's dedicated methods.
        var methods=System.Xml.Linq.XDocument.Load(Path.Combine(folder,"Native.map.xml"))
            .Root!.Elements("MethodCode").Select(x=>(Name:(string)x.Attribute("Name")!,Size:(int)x.Attribute("Length")!,Hash:(string?)x.Attribute("Hash") ?? ""))
            .Where(x=>!x.Name.Contains("TrackEntries")).ToArray();
        foreach(var id in ids)
        {
            string prefix="Variants_TedToolkit_Raii_"+(id=="B"?"Raii":id)+"Tracker_";
            var all=methods.Where(x=>x.Name.StartsWith(prefix,StringComparison.Ordinal)).ToArray();
            var range=all.Single(x=>x.Name.EndsWith(id=="I22"?"__TryTrackRange":"__TryTrackRangeCore"));
            int core=range.Size;
            foreach(var x in all)bytesByMethod.Add($"{engine},{env},{id},{prefix},{x.Name[prefix.Length..]},{x.Size},");
            hashes.Add($"{env},{id},{core},{range.Hash}");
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
record Row(string Engine,string Env,string Input,string Id,string Family,string Order,int Hits,int N,string Shape,double Ns,double Change,double Alloc,double VsX=0,double VsBX=0);
record Result(string Engine,string Id,int Hits,double Change);
record Footprint(string Engine,string Env,string Id,int Core,int Total,int Versions,int Count);
record Memory(string Engine,string Env,string Id,double Working,double Spread,double Private,double Managed,double Growth);
record BDN(string Env,string Suite,string Input,string Id,double Ns,string Bytes);
// Input-only representation consumed by the same schedule generator as the benchmark.
internal sealed record Pattern(string Family,string Order,int Hits,int N,string Shape)
{
    public uint? Bits {get;init;}
}
record Phase(string Engine,string Input,string Shape,string Order,string Id,int Hits,
    double Change,double X,double BX,double Ns,int Wins,int Count);
record Change(int Run,string Env,string Mode,string Train,string Actual,string Id,double Ns,double Ratio);
record Cell(int Run,string Scope,string Mode,string Train,string Actual,string Id,double Ratio,double Ns,int Count);
