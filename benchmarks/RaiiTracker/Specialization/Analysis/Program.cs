using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Text.Json;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var root=Path.GetFullPath(args[0]);
var results=Directory.CreateDirectory(args[1]).FullName;
var modes=new[]{"off","on","native"};
var collectors=new[]{"workstation","server"};
var pairs=collectors.SelectMany(gc=>modes.Select(mode=>(gc,mode))).ToArray();
string Dir(string gc,string mode)=>$"{root}/net11.0/{gc}/{mode}/blend";
string Out(string name)=>Path.Combine(results,name+".csv");
static double Median(IEnumerable<double> values)
{
    var v=values.Order().ToArray();
    return (v[(v.Length-1)/2]+v[v.Length/2])/2;
}
static double Percent(double ratio)=>100*(ratio-1);
static double Geo(IEnumerable<double> ratios)=>Math.Exp(ratios.Average(x=>Math.Log(x)));
static IEnumerable<string[]> Read(string file)=>File.ReadLines(file).Skip(1).Select(line=>line.Replace("\"","").Split(','));
static void Require(bool ok,string reason){if(!ok)throw new InvalidDataException(reason);}
StreamWriter Csv(string name,string header)
{
    var output=File.CreateText(Out(name));
    output.WriteLine(header);
    return output;
}
var ids=Read(Dir("workstation","on")+"/Transitions.csv").Select(x=>x[0]).Distinct().ToArray();
var expected=args.FirstOrDefault(x=>x.StartsWith("--policies="))?.Substring(11).Split(',');
Require(expected==null ? ids.Length==46 : ids.SequenceEqual(expected),"Candidates");
if(args.Contains("recheck"))
{
    bool server=args.Contains("--server");
    string collector=server?"server":"workstation";
    string folder=server?"recheck-server":"recheck";
    using var file=Csv(server?"ServerRecheck":"Recheck","trial,order,input,policy,ns,pct");
    for(int trial=0;trial<3;trial++)
    for(int pass=0;pass<2;pass++)
    {
        var dir=trial==0?Dir(collector,"on"):$"{root}/{folder}/{trial}";
        Require(File.Exists(dir+"/pairs.ok"),dir);
        var groups=Read($"{dir}/pairs{pass}.csv").GroupBy(x=>x[0]).ToArray();
        Require(groups.Length==171,"Recheck inputs");
        foreach(var g in groups){
            var rows=g.ToLookup(x=>x[1]);
            double[] Times(string id){
                var sorted=rows[id].OrderBy(x=>int.Parse(x[2])).ToArray();
                Require(sorted.Select(x=>int.Parse(x[2])).SequenceEqual(Enumerable.Range(0,16)),id);
                return sorted.Select(x=>double.Parse(x[3])).ToArray();
            }
            var b=Times("B");
            foreach(var id in ids){
                var ns=Times(id);
                var ratio=Median(ns.Zip(b,(x,y)=>x/y));
                file.WriteLine($"{trial},{(pass==0?"forward":"reverse")},{g.Key},{id},{Median(ns):F3},{Percent(ratio):F3}");
            }
        }
    }
    return;
}
var scores=new List<Score>();
var apiRows=new List<Sample>();
if(!args.Contains("diagnostics")){
using(var checks=Csv("Checks","gc,mode,policy,tracker,entries,races,boundaries,patterns,trackEvents,tryEvents"))
using(var loaders=Csv("Loader","gc,mode,policy,input,during,after"))
using(var grid=Csv("Grid","gc,mode,policy,api,warm,input,ns,pct,forward,reverse"))
{
    foreach(var (gc,mode) in pairs)
    {
        string dir=Dir(gc,mode);
        var logs=File.ReadAllLines(dir+"/check.log");
        Require(logs.Last().StartsWith($"PASS {ids.Length} policies, 171 patterns"),dir);
        var events=Read(dir+"/Transitions.csv").ToLookup(x=>x[0]);
        if(mode!="native"){
            var loader=Read(dir+"/loader.csv").ToArray();
            Require(loader.Length==3*ids.Length && loader.All(x=>x[3]=="True"),"Unload");
            foreach(var x in loader)loaders.WriteLine($"{gc},{mode},{string.Join(',',x)}");
        }
        foreach(string id in ids)
        {
            bool jit=mode!="native";
            if(jit)Require(logs.Contains($"Layout {id} tracker=40 owner=32 cache=32 overflow=0"),"Layout");
            Require(logs.Count(x=>x.StartsWith($"PASS {id} finalizer=") && x.EndsWith("races=12"))==2 &&
                logs.Contains($"Boundaries {id} passed=152"),"Boundaries");
            Require(events[id].Select(x=>x[1]).Distinct().Count()==2 && events[id].All(x=>x[2]=="150"),"Events");
            checks.WriteLine($"{gc},{mode},{id},{(jit?"40,32":",")},24,152,171,150,150");
        }
        var warmups=mode=="on"?new[]{"Mixed","Plain","DeepPair","P16x32","P16x1","Period3","ABThenPair","Recover16","Async3","Mix3","Defer3"}:["Mixed"];
        foreach(string warm in warmups)
        {
            var raw=Enumerable.Range(0,2).SelectMany(pass=>{
                string prefix=$"{dir}/grid-{warm}-{pass}";
                Require(File.Exists(prefix+".ok"),prefix);
                return Read(prefix+".csv").Select(x=>(api:x[0],input:x[1],id:x[2],round:10*pass+int.Parse(x[3]),ns:double.Parse(x[4])));
            }).GroupBy(x=>(x.api,x.input)).ToArray();
            Require(raw.Length==64,"API inputs");
            foreach(var series in raw){
                var (api,input)=series.Key;
                var lookup=series.ToLookup(x=>x.id);
                double[] Ns(string id){
                    var order=lookup[id].OrderBy(x=>x.round).ToArray();
                    Require(order.Select(x=>x.round).SequenceEqual(Enumerable.Range(0,20)) && order.All(x=>x.ns>0),id);
                    return order.Select(x=>x.ns).ToArray();
                }
                var baseline=Ns("B");
                foreach(string id in ids){
                    var ns=Ns(id);
                    var ratios=ns.Zip(baseline,(x,y)=>x/y).ToArray();
                    var r=Median(ratios);
                    grid.WriteLine($"{gc},{mode},{id},{api},{warm},{input},{Median(ns):F3},{Percent(r):F3},{Percent(Median(ratios[..10])):F3},{Percent(Median(ratios[10..])):F3}");
                    apiRows.Add(new(gc,mode,id,api,warm,input,r));
                }
            }
        }
    }
}
using(var api=Csv("Api","gc,mode,policy,warm,Track,Discard,Count,Partial,all,worstApi,worstInput,worstPct"))
{
    foreach(string gc in collectors.Append("all"))
    foreach(string mode in modes.Append("all"))
    foreach(var group in apiRows.Where(x=>(mode=="all"||x.Mode==mode)&&(gc=="all"||x.Gc==gc)).GroupBy(x=>x.Id))
    {
        void Write(string warm,IEnumerable<Sample> source)
        {
            var cases=source.GroupBy(x=>(x.Api,x.Input)).Select(g=>(g.Key.Api,g.Key.Input,R:Geo(g.Select(t=>t.R)))).ToArray();
            double G(string a)=>Percent(Geo(cases.Where(t=>t.Api==a).Select(t=>t.R)));
            var worst=cases.MaxBy(t=>t.R);
            api.WriteLine($"{gc},{mode},{group.Key},{warm},{G("Track"):F3},{G("Discard"):F3},{G("Count"):F3},{G("Partial"):F3},{Percent(Geo(cases.Select(x=>x.R))):F3},{worst.Api},{worst.Input},{Percent(worst.R):F3}");
        }
        foreach(var warm in group.Where(x=>mode!="all"||x.Warm=="Mixed").GroupBy(x=>x.Warm))Write(warm.Key,warm);
        if(mode=="on"){
            Write("Mismatch",group.Where(x=>x.Warm!="Mixed"&&x.Warm!=x.Input));
            var common=group.Where(x=>x.Warm==x.Input).Select(x=>x.Input).ToHashSet();
            Require(common.Count==10,"Matched training set");
            Write("Mismatch10",group.Where(x=>common.Contains(x.Input)&&x.Warm!="Mixed"&&x.Warm!=x.Input));
            Write("Matched",group.Where(x=>x.Warm==x.Input));
        }
    }
}
using(var table=Csv("Sensitivity","gc,mode,policy,api,input,matchedPct,otherPct,ratioShift,slowestWarm,slowestPct"))
{
    foreach(string gc in collectors.Append("all"))
    foreach(var group in apiRows.Where(x=>x.Mode=="on" && x.Warm!="Mixed" && (gc=="all"||x.Gc==gc))
        .GroupBy(x=>(x.Id,x.Api,x.Input)))
    {
        var (id,api,input)=group.Key;
        var training=group.GroupBy(x=>x.Warm).ToDictionary(x=>x.Key,x=>Geo(x.Select(t=>t.R)));
        if(!training.Remove(input,out double matched))continue;
        Require(training.Count==9,"Mismatched cells");
        double other=Geo(training.Values);
        var worst=training.MaxBy(x=>x.Value);
        table.WriteLine($"{gc},on,{id},{api},{input},{Percent(matched):F3},{Percent(other):F3},{Percent(other/matched):F3},{worst.Key},{Percent(worst.Value):F3}");
    }
}
if(args.Contains("grid"))return;
using(var timings=Csv("Timings","gc,mode,policy,suite,api,input,ns,pct,forward,reverse,bytes,overlap"))
using(var overlap=Csv("Overlap","gc,mode,policy,input,pairedRounds,pairedPct,allPct"))
using(var bdn=Csv("Bdn","gc,mode,input,policy,round,ns,bytes"))
{
    foreach(var (gc,mode) in pairs)
    foreach(string suite in new[]{"pairs","writers","bench"})
    {
        if(args.Contains("pairs") && suite!="pairs")continue;
        if(args.Contains("writers") && suite=="bench")continue;
        if(mode=="native" && suite=="bench")continue;
        var dir=Dir(gc,mode);
        Require(File.Exists($"{dir}/{suite}.ok"),dir+suite);
        var data=suite=="pairs"?Read($"{dir}/pairs0.csv").Concat(Read($"{dir}/pairs1.csv")):Read($"{dir}/{suite}.csv");
        var byInput=data.GroupBy(x=>x[0]).ToArray();
        Require(byInput.Length==(suite=="pairs"?171:suite=="writers"?20:28),suite);
        foreach(var group in byInput){
            var lookup=group.ToLookup(x=>x[1]);
            string api=suite=="bench"?group.Key.Split('_')[0]:"Track";
            string input=group.Key.Split('_').Last();
            var baseline=lookup["B"].Select(x=>double.Parse(x[3])).ToArray();
            foreach(var id in ids){
                var rows=lookup[id].ToArray();
                var ns=rows.Select(x=>double.Parse(x[3])).ToArray();
                Require(ns.Length==(suite=="bench"?12:32)&&ns.All(x=>x>0),suite+id);
                if(suite=="bench")foreach(var x in rows)bdn.WriteLine($"{gc},{mode},{string.Join(',',x)}");
                var ratios=ns.Zip(baseline,(x,y)=>x/y).ToArray();
                double r=suite=="bench"?Median(ns)/Median(baseline):Median(ratios);
                if(suite=="writers"){
                    var control=lookup["B"].ToArray();
                    Require(rows.Select(x=>x[2]).SequenceEqual(control.Select(x=>x[2])),"Writer pairing");
                    var both=ratios.Where((_,i)=>rows[i][4]=="True" && control[i][4]=="True").ToArray();
                    string change=both.Length==0?"":Percent(Median(both)).ToString("F3");
                    overlap.WriteLine($"{gc},{mode},{id},{input},{both.Length},{change},{Percent(r):F3}");
                }
                var order=suite=="pairs"?$"{Percent(Median(ratios[..16])):F3},{Percent(Median(ratios[16..])):F3}":",";
                var extra=suite=="writers"?","+rows.Count(x=>x[4]=="True"):$"{Median(rows.Select(x=>double.Parse(x[4])))/(suite=="pairs"?24:1):F3},";
                timings.WriteLine($"{gc},{mode},{id},{suite},{api},{input},{Median(ns):F3},{Percent(r):F3},{order},{extra}");
                scores.Add(new(gc,mode,id,suite,api,input,r));
            }
        }
    }
}
using(var table=Csv("Summary","gc,mode,policy,plain,deep,poly,ABThenPair,periodic,changes,all171,fourDeep,fourAll,bdn,syncPeriod,asyncPeriod,mixPeriod,deferPeriod,traps,worst,worstPct"))
{
    foreach(string gc in collectors.Append("all"))
    foreach(string mode in modes.Append("all"))
    foreach(var group in scores.Where(x=>(mode=="all"||x.Mode==mode)&&(gc=="all"||x.Gc==gc)).GroupBy(x=>x.Id))
    {
        bool Diversity(string s)=>s[0]=='P'&&char.IsDigit(s[1]);
        bool Sync(string s)=>s.StartsWith("Period")||s.StartsWith("Rotate");
        bool Async(string s)=>s.StartsWith("LateAsync")||s.StartsWith("Async")&&s!="AsyncRestart";
        bool Mix(string s)=>s.StartsWith("Mix")||s.StartsWith("LateMix");
        bool Defer(string s)=>s.StartsWith("Defer")||s.StartsWith("LateDefer");
        bool Period(string s)=>Sync(s)||Async(s)||Mix(s)||Defer(s);
        bool Trap(string s)=>s is "SeedNoise" or "SeedPlain" or "ThirdExit" or "AsyncRestart" or "EndSwitch" or "OneRare" or "TwoRare" or "SplitNoise";
        string G(Func<string,bool> match,string suite="pairs"){
            var rows=group.Where(x=>x.Suite==suite && match(x.Input)).ToArray();
            return rows.Length==0?"":Percent(Geo(rows.Select(x=>x.R))).ToString("F3");
        }
        var worst=group.Where(x=>x.Suite=="pairs").GroupBy(t=>t.Input).Select(a=>(a.Key,R:Geo(a.Select(x=>x.R)))).MaxBy(t=>t.R);
        var fields=new[]{G(s=>s=="Plain"),G(s=>s is "DeepPair" or "DeepAsync" or "P16x1"),
            G(s=>Diversity(s)&&!s.EndsWith("x1")),G(s=>s=="ABThenPair"),G(Period),
            G(s=>!Diversity(s)&&!Period(s)&&!Trap(s)&&s is not ("Plain" or "State" or "From" or "DeepPair" or "DeepAsync")),
            G(_=>true),G(s=>s=="DeepPair","writers"),G(_=>true,"writers"),G(_=>true,"bench"),G(Sync),G(Async),G(Mix),G(Defer),G(Trap)};
        table.WriteLine($"{gc},{mode},{group.Key},{string.Join(',',fields)},{worst.Key},{Percent(worst.R):F3}");
    }
}
if(!args.Contains("pairs")){
    using var output=Csv("OverlapSummary","policy,minPairedRounds,cells,subsetPct,allSameCellsPct");
    foreach(var g in Read(Out("Overlap")).GroupBy(x=>x[2])){
        Require(g.Count()==120,"Writer coverage");
        foreach(int min in new[]{1,8,16}){
            var subset=g.Where(x=>int.Parse(x[4])>=min).ToArray();
            string Ratio(int col)=>subset.Length==0?"":Percent(Geo(subset.Select(x=>1+double.Parse(x[col])/100))).ToString("F3");
            output.WriteLine($"{g.Key},{min},{subset.Length},{Ratio(5)},{Ratio(6)}");
        }
    }
}
// Retain individual extremes alongside geometric means. Each ratio uses its
// own B32 control, including when the PGO training distribution changes.
var timed=Read(Out("Timings")).Where(x=>x[3]=="pairs").ToLookup(x=>x[2]);
var profiles=Read(Out("Grid")).Where(x=>x[1]=="on" && x[4]!="Mixed" && x[4]!=x[5]).ToLookup(x=>x[2]);
var matches=Read(Out("Grid")).Where(x=>x[1]=="on" && x[4]==x[5]).ToDictionary(x=>(x[0],x[2],x[3],x[5]));
using(var stability=Csv("Stability","policy,wins,orderFlips,worstGC,worstMode,worstInput,worstPct,worstTrainGC,worstApi,warm,input,worstMismatchPct,matchedPct,ratioShift"))
foreach(var id in ids){
    var rows=timed[id];
    var bad=rows.MaxBy(x=>double.Parse(x[7]))!;
    int wins=rows.GroupBy(x=>(x[0],x[1])).Count(g=>Geo(g.Select(x=>1+double.Parse(x[7])/100))<1);
    int flips=rows.Count(x=>double.Parse(x[8])*double.Parse(x[9])<0);
    var mismatch=profiles[id].MaxBy(x=>double.Parse(x[7]))!;
    var paired=matches.GetValueOrDefault((mismatch[0],id,mismatch[3],mismatch[5]));
    string delta=paired==null?"":Percent((100+double.Parse(mismatch[7]))/(100+double.Parse(paired[7]))).ToString("F3");
    Require(rows.Count()==1026 && profiles[id].Count()==1200,"Coverage "+id);
    stability.WriteLine($"{id},{wins},{flips},{bad[0]},{bad[1]},{bad[5]},{bad[7]},{mismatch[0]},{mismatch[3]},{mismatch[4]},{mismatch[5]},{mismatch[7]},{paired?[7]},{delta}");
}
if(args.Contains("timing")||args.Contains("pairs")||args.Contains("writers"))return;

}
using(var memory=Csv("Memory","gc,mode,policy,idleManaged,idleWorking,idlePrivate,stable512,steadyAlloc,lowManaged,highManaged"))
using(var samples=Csv("Samples","gc,mode,policy,run,phase,batches,bytes,maxBytes,ns,managed,working,private,collections"))
using(var code=Csv("Code","gc,mode,policy,trackerB,trackB,tryB,coreB,customB,tailB,allTiersB,measureB,trackerPlusMeasureB,textB,imageB"))
using(var repeated=Csv("Repeated","gc,mode,policy,warm,input,item,first,again,target"))
using(var traces=Csv("Instructions","gc,mode,policy,warm,input,exact,duplicates,objects,classes,interface,accepted"))
{
    foreach(var (gc,mode) in pairs)
    foreach(var id in ids)
    {
        var path=$"{root}/solo/{id}";
        string prefix=$"{gc},{mode},{id}";
        var mem=Enumerable.Range(0,5).Select(i=>Read($"{path}/checks/{gc}/{mode}/mem{i}.csv").ToArray()).ToArray();
        for(int i=0;i<mem.Length;i++)
        {
            Require(mem[i].Length==12,prefix);
            foreach(var x in mem[i])samples.WriteLine($"{prefix},{i},{string.Join(',',x)}");
        }
        double[] Field(string phase,int n)=>mem.Select(list=>double.Parse(list.Single(r=>r[0]==phase)[n])).ToArray();
        var idle=Field("Idle",5);
        memory.WriteLine($"{prefix},{Median(idle)},{Median(Field("Idle",6))},{Median(Field("Idle",7))},{Median(Field("Stable512",5))},{Median(Field("Stable512",2))},{idle.Min()},{idle.Max()}");
        string type=id=="B"?"RaiiTracker":id+"Tracker";
        string detail=$"{path}/detail/{gc}/{mode}/ABThenPair";
        foreach(string warm in mode=="on"?new[]{"ABThenPair","P16x1"}:["ABThenPair"])
        {
            string trace=$"{path}/detail/{gc}/{mode}/{warm}";
            Require(File.Exists(trace+"/complete"),prefix);
            var sections=Read(trace+"/counts.csv").ToArray();
            Require(sections.Length==8 && sections.Select(x=>x[4]).Distinct().Count()==8,prefix);
            var hits=Read(trace+"/repeated.csv").ToLookup(x=>x[4]);
            foreach(var row in sections)
            {
                Require(row.Length==11 && string.Join(',',row.Take(4))==prefix+","+warm && row[10]=="32",prefix);
                var matches=hits[row[4]].ToArray();
                Require(matches.Length==int.Parse(row[6]) && matches.Select(x=>x[5]).Distinct().Count()==int.Parse(row[7]),"Duplicates "+prefix);
                foreach(var hit in matches)repeated.WriteLine(string.Join(',',hit));
                traces.WriteLine(string.Join(',',row));
            }
        }
        if(mode=="native")
        {
            var bin=$"{path}/net11.0/{gc}/native";
            using var stream=File.OpenRead($"{bin}/Native.exe");
            using var pe=new PEReader(stream);
            var text=pe.PEHeaders.SectionHeaders.Single(s=>s.Name==".text");
            var methods=File.ReadLines($"{bin}/Native.map.xml")
                .Where(s=>s.Contains("<MethodCode Name=\"Variants_TedToolkit_Raii_"+type+"_") || s.Contains("<MethodCode Name=\"Native_Program__Measure\""))
                .Select(s=>(name:s.Split('"')[1],bytes:int.Parse(s.Split('"')[3]))).ToArray();
            int measure=methods.Single(x=>x.name=="Native_Program__Measure").bytes;
            int sum=methods.Sum(x=>x.bytes);
            int Bytes(params string[] names)=>methods.Where(x=>names.Any(n=>x.name.Contains("__"+n))).Sum(x=>x.bytes);
            int core=Bytes("TryTrackRangeCore","RangeGeneric","OptimizedRange","GenericRange");
            Require(sum>measure,"Missing tracker "+id);
            code.WriteLine($"{prefix},{sum-measure},{Bytes("TrackRange")},{Bytes("TryTrackRange")-Bytes("TryTrackRangeCore")},{core},{Bytes("CustomLocked")},{Bytes("Remaining")},,{measure},{sum},{text.VirtualSize},{stream.Length}");
        }
        else
        {
            var events=Read($"{detail}/Events.csv").Where(x=>x[0].StartsWith("TedToolkit.Raii."+type)).ToArray();
            var latest=events.GroupBy(x=>x[2]).Select(g=>g.Last()).ToArray();
            int Bytes(params string[] names)=>latest.Where(x=>names.Contains(x[1])).Sum(x=>int.Parse(x[4]));
            code.WriteLine($"{prefix},{latest.Sum(x=>int.Parse(x[4]))},{Bytes("TrackRange")},{Bytes("TryTrackRange")},{Bytes("TryTrackRangeCore","RangeGeneric","OptimizedRange","GenericRange")},{Bytes("CustomLocked")},{Bytes("RemainingLocked","RemainingOnly")},{events.Sum(x=>int.Parse(x[4]))},,,,");
        }
    }
}
using(var evidence=Csv("Evidence","gc,mode,policy,warm,trackerB,allTiersB,exact,duplicates,objects,classes,interface,peakInput,peakRepeats,idleManagedDelta,idleWorkingDelta,idlePrivateDelta,cacheSlots"))
{
    var code=Read(Out("Code")).ToDictionary(x=>(x[0],x[1],x[2]));
    var memory=Read(Out("Memory")).ToDictionary(x=>(x[0],x[1],x[2]));
    var cache=Read(Out("Cache")).ToLookup(x=>(x[0],x[1]));
    Require(cache.Count==ids.Length*2,"Dispatch cache");
    foreach(var rows in Read(Out("Instructions")).GroupBy(x=>(x[0],x[1],x[2],x[3])))
    {
        var (gc,mode,id,warm)=rows.Key;
        var bytes=code[(gc,mode,id)];
        var current=memory[(gc,mode,id)];
        var b=memory[(gc,mode,"B")];
        var size=bytes[3];
        var all=bytes[9];
        if(warm!="ABThenPair"){
            string type=id=="B"?"RaiiTracker":id+"Tracker";
            var methods=Read($"{root}/solo/{id}/detail/{gc}/{mode}/{warm}/Events.csv")
                .Where(x=>x[0].StartsWith("TedToolkit.Raii."+type)).ToArray();
            size=methods.GroupBy(x=>x[2]).Sum(g=>int.Parse(g.Last()[4])).ToString();
            all=methods.Sum(x=>int.Parse(x[4])).ToString();
        }
        var peak=rows.MaxBy(x=>int.Parse(x[6]))!;
        long Delta(int i)=>long.Parse(current[i])-long.Parse(b[i]);
        var counts=string.Join(',',Enumerable.Range(5,5).Select(i=>rows.Sum(x=>int.Parse(x[i]))));
        var slots=mode=="native"?cache[(gc,id)].Max(x=>int.Parse(x[3])).ToString():"";
        Require(int.Parse(size)>0 && rows.Count()==8,"Aggregate coverage");
        evidence.WriteLine($"{gc},{mode},{id},{warm},{size},{all},{counts},{peak[4]},{peak[6]},{Delta(3)},{Delta(4)},{Delta(5)},{slots}");
    }
}
if(args.Contains("diagnostics"))return;
var names=new[]{"Summary","Overlap","Timings","Api","Grid","Sensitivity","Code","Instructions","Memory","Evidence"};
var bundle=names.ToDictionary(n=>n,n=>File.ReadAllText(Out(n)).TrimEnd());
var template=File.ReadAllText(Path.Combine(results,"../../Specialization/Report.html"))
    .Replace("__COUNT__",ids.Length.ToString());
File.WriteAllText(Path.Combine(results,"Report.html"),template.Replace("__DATA__",JsonSerializer.Serialize(bundle)));
Console.WriteLine($"Verified {ids.Length} policies, {scores.Count} timings, {apiRows.Count} API profiles and {ids.Length*64} dynamic traces.");

record Sample(string Gc,string Mode,string Id,string Api,string Warm,string Input,double R);
record Score(string Gc,string Mode,string Id,string Suite,string Api,string Input,double R);
