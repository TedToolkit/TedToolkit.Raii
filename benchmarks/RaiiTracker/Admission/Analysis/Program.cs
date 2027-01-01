using System.Globalization;
using System.Reflection.PortableExecutable;


CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var root=Path.GetFullPath(args[0]);
var results=Directory.CreateDirectory(args[1]).FullName;
bool transitions=args.Contains("--transitions");
int policies=transitions?26:20, patterns=transitions?103:53, subset=transitions?16:8;
StreamWriter Csv(string name,string columns)
{
    var f=File.CreateText(Path.Combine(results,name+".csv"));
    f.WriteLine(columns);
    return f;
}
static string[][] Rows(string path)=>File.ReadLines(path).Skip(1).Select(x=>x.Replace("\"","").Split(',')).ToArray();
static double Median(IEnumerable<double> series)
{
    var a=series.Order().ToArray();
    return (a[(a.Length-1)/2]+a[a.Length/2])/2;
}
static double Percent(double r)=>100*(r-1);
static double Score(IEnumerable<double> r)=>Percent(Math.Exp(r.Average(x=>Math.Log(x))));
var ids=Rows($"{results}/Probes.csv").Select(x=>x[0]).Distinct().ToArray();
if(ids.Length!=policies)throw new Exception("Missing policies");
using var timing=Csv("Timings","gc,mode,suite,policy,input,ns,pct,firstPct,secondPct,medianBytes,overlapRuns");
using var status=Csv("Checks","gc,mode,policy,tracker,entries,cached,overflow,races,boundaries,patterns");
using var unload=Csv("Loader","gc,mode,policy,shape,during,after");
using var raw=Csv("Bdn","gc,mode,input,policy,round,ns,bytes");
var ratios=new List<(string gc,string mode,string suite,string id,string input,double ratio)>();
foreach(var gc in new[]{"workstation","server"})
foreach(var mode in new[]{"off","on","native"})
{
    string dir=$"{root}/net11.0/{gc}/{mode}/blend";
    var logs=File.ReadAllLines($"{dir}/check.log");
    if(!logs[^1].StartsWith($"PASS {policies} policies, {patterns} patterns"))throw new Exception(dir);
    foreach(var id in ids)
    {
        bool jit=mode!="native";
        if(jit && !logs.Contains($"Layout {id} tracker=40 owner=32 cache=32 overflow=0"))throw new Exception("Layout");
        if(logs.Count(s=>s.StartsWith($"PASS {id} finalizer=") && s.EndsWith("races=12"))!=2 ||
            !logs.Contains($"Boundaries {id} passed=152"))throw new Exception("Coverage");
        status.WriteLine($"{gc},{mode},{id},{(jit?"40,32,32,0":",,,")},24,152,{patterns}");
    }
    if(mode!="native")
    {
        var cases=Rows($"{dir}/loader.csv");
        if(cases.Length!=3*policies || cases.Any(r=>r[3]!="True"))throw new Exception("Retained loader");
        foreach(var row in cases)unload.WriteLine($"{gc},{mode},{string.Join(',',row)}");
    }
    foreach(var suite in new[]{"pairs","writers","bench"})
    {
        if(mode=="native" && suite=="bench")continue;
        var data=suite=="pairs"?Rows($"{dir}/pairs0.csv").Concat(Rows($"{dir}/pairs1.csv")).ToArray():Rows($"{dir}/{suite}.csv");
        if(suite=="bench")foreach(var row in data)raw.WriteLine($"{gc},{mode},{string.Join(',',row)}");
        var inputs=data.GroupBy(x=>x[0]).ToArray();
        if(inputs.Length!=(suite=="pairs"?patterns:subset))throw new Exception(suite);
        foreach(var input in inputs)
        {
            var byId=input.ToLookup(x=>x[1]);
            double[] Values(string id)=>byId[id].Select(x=>double.Parse(x[3])).ToArray();
            var baseline=Values("B");
            foreach(var id in ids)
            {
                var v=Values(id);
                if(v.Length!=(suite=="bench"?12:32) || v.Any(x=>x<=0))throw new Exception("Rounds "+id);
                var paired=v.Zip(baseline,(x,y)=>x/y).ToArray();
                double ratio=suite=="bench"?Median(v)/Median(baseline):Median(paired);
                string passes=suite=="pairs"?$"{Percent(Median(paired[..16])):F3},{Percent(Median(paired[16..])):F3}":",";
                string extra=suite=="writers"?","+byId[id].Count(x=>x[4]=="True"):Median(byId[id].Select(x=>double.Parse(x[4])/(suite=="pairs"?24:1))).ToString("F3")+",";
                timing.WriteLine($"{gc},{mode},{suite},{id},{input.Key},{Median(v):F3},{Percent(ratio):F3},{passes},{extra}");
                ratios.Add((gc,mode,suite,id,input.Key,ratio));
            }
        }
    }
}
string extras=transitions?",abThenPair,periodic,recover,burst,cross,fourAB,bdnAB":"";
using var summary=Csv("Summary",$"gc,mode,policy,plain,depth16,poly1,polyAll,mono,changes,all{patterns},fourDeep,fourPoly,fourAll,bdn,worst,worstPct{extras}");
foreach(var gc in new[]{"all","workstation","server"})
foreach(var mode in new[]{"all","on","off","native"})
foreach(var id in ids)
{
    var rows=ratios.Where(x=>x.id==id && (mode=="all" || mode==x.mode) && (gc=="all" || gc==x.gc)).ToArray();
    var pairs=rows.Where(x=>x.suite=="pairs").ToArray();
    double Group(Func<string,bool> match,string suite="pairs")=>Score(rows.Where(x=>x.suite==suite && match(x.input)).Select(x=>x.ratio));
    bool Grid(string s)=>s[0]=='P' && char.IsDigit(s[1]);
    bool Periodic(string s)=>s.StartsWith("Period") || s.StartsWith("Rotate");
    var worst=pairs.GroupBy(x=>x.input).Select(x=>(x.Key,Value:Score(x.Select(z=>z.ratio)))).MaxBy(x=>x.Value);
    var columns=new[]{
        Group(s=>s=="Plain"),Group(s=>s is "P16x1" or "DeepPair" or "DeepAsync"),
        Group(s=>s.StartsWith("P1x") && s!="P1x1"), Group(s=>Grid(s) && !s.EndsWith("x1")),
        Group(s=>Grid(s) && s.EndsWith("x1")),Group(s=>!Grid(s) && !Periodic(s) && s is not ("Plain" or "State" or "From" or "DeepPair" or "DeepAsync")),
        Group(_=>true),Group(s=>s=="DeepPair","writers"),Group(s=>s is "P1x32" or "P16x32","writers"),Group(_=>true,"writers")};
    string bdn=mode=="native"?"":Group(_=>true,"bench").ToString("F3");
    string extra="";
    if(transitions)
    {
        double AB(string suite)=>Group(s=>s=="ABThenPair",suite);
        extra=$",{AB("pairs"):F3},{Group(Periodic):F3},{Group(s=>s.StartsWith("Recover")):F3},"+
            $"{Group(s=>s.StartsWith("Burst")):F3},{Group(s=>s.StartsWith("Cross")):F3},{AB("writers"):F3},"+
            (mode=="native"?"":AB("bench").ToString("F3"));
    }
    summary.WriteLine($"{gc},{mode},{id},{string.Join(',',columns.Select(x=>x.ToString("F3")))},{bdn},{worst.Key},{worst.Value:F3}{extra}");
}

using var memory=Csv("Memory","gc,mode,policy,idleManaged,idleWorking,idlePrivate,warmPlain,stablePoly,stable512,stable512Alloc,lowManaged,highManaged");
using var samples=Csv("Samples","gc,mode,policy,run,phase,batches,bytes,maxBytes,ns,managed,working,private,collections");
using var code=Csv("Code","gc,mode,policy,core,tracker,methods,allTiers,textVirtual,imageBytes");
using var traces=Csv("Instructions","gc,mode,policy,input,inline,helperCalls,insideHelper,nativeParent");
foreach(var gc in new[]{"workstation","server"})
foreach(var mode in new[]{"off","on","native"})
foreach(var id in ids)
{
    string prefix=$"{gc},{mode},{id}";
    string path=$"{root}/solo/{id}";
    string detail=$"{path}/detail/{gc}/{mode}";
    var mem=Enumerable.Range(0,5).Select(i=>Rows($"{path}/checks/{gc}/{mode}/mem{i}.csv")).ToArray();
    for(int i=0;i<mem.Length;i++)
    {
        if(mem[i].Length!=12)throw new Exception(prefix);
        foreach(var x in mem[i])samples.WriteLine($"{prefix},{i},{string.Join(',',x)}");
    }
    double[] Field(string phase,int n)=>mem.Select(list=>double.Parse(list.Single(r=>r[0]==phase)[n])).ToArray();
    var idle=Field("Idle",5);
    memory.WriteLine($"{prefix},{Median(idle)},{Median(Field("Idle",6))},{Median(Field("Idle",7))},{Median(Field("WarmPlain",5))},{Median(Field("StablePoly",5))},{Median(Field("Stable512",5))},{Median(Field("Stable512",2))},{idle.Min()},{idle.Max()}");
    string type=id=="B"?"RaiiTracker":id+"Tracker";
    if(mode=="native")
    {
        string bin=$"{path}/net11.0/{gc}/native";
        using var stream=File.OpenRead($"{bin}/Native.exe");
        using var pe=new PEReader(stream);
        var text=pe.PEHeaders.SectionHeaders.Single(s=>s.Name==".text");
        var methods=File.ReadLines($"{bin}/Native.map.xml")
            .Where(s=>s.Contains("<MethodCode Name=\"Variants_TedToolkit_Raii_"+type+"_"))
            .Select(s=>(name:s.Split('"')[1],bytes:int.Parse(s.Split('"')[3]))).ToArray();
        int core=methods.Single(x=>x.name.EndsWith("__TryTrackRangeCore")).bytes;
        code.WriteLine($"{prefix},{core},{methods.Sum(x=>x.bytes)},{methods.Length},,{text.VirtualSize},{stream.Length}");
    }
    if(!File.Exists($"{detail}/counts.csv") && args.Contains("partial"))continue;
    var sections=Rows($"{detail}/counts.csv").GroupBy(x=>x[3]).ToArray();
    if(sections.Length!=(transitions?25:21))throw new Exception("Trace "+prefix);
    foreach(var input in sections)
    {
        int Count(string kind)=>input.Where(x=>x[4]==kind).Sum(x=>int.Parse(x[6]));
        if(!input.Any(x=>x[4]=="ancestry"))throw new Exception("Missing helper trace");
        traces.WriteLine($"{prefix},{input.Key},{Count("type")},{Count("class")},{Count("ancestry")},{Count("parent")}");
    }
    if(mode!="native")
    {
        var events=Rows($"{detail}/Events.csv").Where(x=>x[0].StartsWith("TedToolkit.Raii."+type)).ToArray();
        var latest=events.GroupBy(x=>x[2]).Select(g=>g.Last()).ToArray();
        int core=int.Parse(latest.Single(x=>x[1]=="TryTrackRangeCore")[4]);
        code.WriteLine($"{prefix},{core},{latest.Sum(x=>int.Parse(x[4]))},{latest.Length},{events.Sum(x=>int.Parse(x[4]))},,");
    }
}

