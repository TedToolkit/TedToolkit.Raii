using System.Globalization;
using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
Directory.SetCurrentDirectory(args[0]);
string[] ids="B K3 L2 M2 M5 N11 N12 N13 N21 N22 N23 N31 N32 N33 N34 N41 N42 N43 N44 N51 N52 N53 N54 P1 P2 P3 P4 P5 P6".Split();
string[] modes=["on","off","native"];
string[] gcs=["workstation","server"];
string[] frameworks=["net8.0","net9.0","net10.0","net11.0"];
string Dir(string f,string gc,string m)=>$"{f}/{gc}/{m}"+(m=="native"?"":"/blend");
IEnumerable<string[]> Rows(string path)=>File.ReadLines(path).Skip(1).Select(l=>l.Replace("\"","").Split(','));
static double Median(IEnumerable<double> values)
{
    var data=values.Order().ToArray();
    return (data[data.Length/2]+data[(data.Length-1)/2])/2;
}
static double Percent(double ratio)=>100*(ratio-1);
static double Geo(IEnumerable<double> x)=>Math.Exp(x.Average(v=>Math.Log(v)));
static void Require(bool test,string message)
{
    if(!test) throw new InvalidDataException(message);
}
static StreamWriter Csv(string name,string header)
{
    var writer=File.CreateText(name+".csv");
    writer.WriteLine(header);
    return writer;
}

var pairs=new List<Cell>();
using(var sweep=Csv("Pairs","framework,gc,mode,pass,input,policy,ns,percent,allocatedBytes,rounds"))
foreach(string f in frameworks)
foreach(string gc in gcs)
foreach(string mode in modes)
foreach(string pass in new[]{"Forward","Reverse"})
{
    var dir=Dir(f,gc,mode);
    var rows=Rows($"{dir}/{pass}.csv").GroupBy(r=>(r[0],r[1])).ToDictionary(g=>g.Key,g=>g.ToArray());
    Require(rows.Count==ids.Length*30,dir);
    foreach(var group in rows)
    {
        var (input,id)=group.Key;
        var set=group.Value;
        Require(ids.Contains(id) && set.Length==ids.Length && set.Select(r=>int.Parse(r[2])).SequenceEqual(Enumerable.Range(0,ids.Length)),input);
        var baseline=rows[(input,"B")];
        double ns=Median(set.Select(r=>double.Parse(r[3])));
        double ratio=Median(set.Select((r,i)=>double.Parse(r[3])/double.Parse(baseline[i][3])));
        Require(ratio>0 && double.IsFinite(ratio),dir+id+input);
        pairs.Add(new Cell(f,gc,mode,pass,input,id,ns,ratio));
        sweep.WriteLine($"{f},{gc},{mode},{pass},{input},{id},{ns:F3},{Percent(ratio):F3},{set.Sum(r=>long.Parse(r[4]))},{set.Length}");
    }
}

var names=pairs.Select(x=>x.Input).Distinct().ToArray();
string[] main=["Plain","State","From","Custom","Blend"];
var ranked=new List<Score>();
using(var report=Csv("Scores","mode,policy,plain,state,from,custom,blend,miss,depth,poly,overall,first,reverse,worst,case"))
using(var grids=Csv("Grid","mode,gc,policy,input,ns,percent"))
foreach(string mode in modes.Append("all"))
foreach(string id in ids)
{
    var set=pairs.Where(x=>x.Id==id && (mode=="all"||x.Mode==mode)).ToArray();
    double Value(string input,string? pass=null)=>Median(set.Where(x=>x.Input==input && (pass==null||pass==x.Pass)).Select(x=>x.Ratio));
    foreach(string gc in gcs.Append("both"))
    foreach(string input in names)
    {
        var slice=set.Where(x=>x.Input==input && (gc=="both"||gc==x.GC)).ToArray();
        grids.WriteLine($"{mode},{gc},{id},{input},{Median(slice.Select(x=>x.Ns)):F3},{Percent(Median(slice.Select(x=>x.Ratio))):F3}");
    }
    double Group(IEnumerable<string> cases,string? pass=null)=>Geo(cases.Select(i=>Value(i,pass)));
    double Overall(string? pass=null)=>Group(names,pass);
    var worst=names.MaxBy(i=>Value(i))!;
    double miss=Group(["State","From","Custom","Erased","Long"]);
    double depth=Group(names.Where(i=>char.IsDigit(i[^1])&&!i.StartsWith("Poly")));
    double poly=Group(names.Where(i=>i.StartsWith("Poly")));
    double[] values=[..main.Select(i=>Value(i)),miss,depth,poly,Overall(),Overall("Forward"),Overall("Reverse"),Value(worst)];
    ranked.Add(new Score(mode,id,values,worst));
    report.WriteLine($"{mode},{id},"+string.Join(',',values.Select(v=>Percent(v).ToString("F3")))+","+worst);
}
foreach(var mode in modes.Append("all"))
{
    Console.WriteLine($"{mode} fastest "+string.Join(" ",ranked.Where(s=>s.Mode==mode).OrderBy(s=>s.Data[8]).Take(4).Select(s=>$"{s.Id} {Percent(s.Data[8]):F2}%")));
}
if(args.Contains("--pairs"))return;

// A repeated check compares the same concrete object with the same exact
// method-table constant again. Class ancestry, interface maps, cache keys
// and self tests have different operands and do not belong in this metric.
var probes=new List<Probe>();
using(var counts=Csv("Duplicates","gc,mode,policy,input,items,inline,repeat,firstSite,sites"))
foreach(string gc in gcs)
foreach(string mode in modes)
foreach(string id in ids)
{
    string root=$"solo/{id}/checks/{gc}/{mode}";
    var sites=File.ReadLines($"{root}/sites.csv").Skip(1)
        .Select(l=>l.Trim('"').Split("\",\"")).Where(s=>s[1]=="type")
        .ToDictionary(s=>s[0],s=>s[3].Split(',').Last());
    var text=File.ReadAllText($"{root}/hits.log");
    var batches=Regex.Matches(text,@"(?ms)^BEGIN_(\w+)\r?\n(.*?)^END_\1")
        .ToDictionary(m=>m.Groups[1].Value,m=>Regex.Matches(m.Groups[2].Value,@"(?m)^HIT_([a-f0-9]+)")
            .Select(hit=>hit.Groups[1].Value).Where(sites.ContainsKey).ToArray());
    Require(batches.Count==17,root);
    string first=batches["Plain"].FirstOrDefault()??"";
    var exclude=new HashSet<string>();
    if(id=="N54")
    {
        // Layout preflight happens before the two fast probes. Remove it.
        first=batches["Plain"][^48];
        exclude.UnionWith(batches["Plain"].TakeWhile(x=>x!=first));
        // The walk compares *different* parent objects with the same
        // constants at the same PC. Do not count those as repeated tests.
        exclude.UnionWith(batches["DeepA16"].GroupBy(x=>x).Where(g=>g.Count()>32).Select(g=>g.Key));
    }
    foreach(var (name,all) in batches)
    {
        var hits=all.Where(x=>!exclude.Contains(x)).ToArray();
        int n=0,dups=0;
        var seen=new HashSet<string>();
        foreach(string pc in hits)
        {
            if(pc==first){n++;seen.Clear();}
            if(!seen.Add(sites[pc]))dups++;
        }
        // B has no exact fast probe. When it has no PGO guards it has no
        // inline repetitions. For one guard it is sufficient to check its frequency.
        if(id=="B")
        {
            // In these B captures the first class helper runs unconditionally.
            // The two exact sites are the async cast and the getter after self.
            Require(sites.Count<=2 && hits.GroupBy(x=>x).All(g=>g.Count()<=32),root);
            Require(hits.Length==0 || hits.GroupBy(x=>x).Max(g=>g.Count())==32,root);
            dups=sites.Values.Distinct().Count()==1 ? Math.Max(0,hits.Length-32) : 0;
            first="none";
        }
        else if(n!=32 || hits.FirstOrDefault()!=first)
        {
            Console.WriteLine($"Review {root} {name} visits={n} total={hits.Length}");
            throw new Exception("Unexpected first probe");
        }
        if(id!="B" && name=="Plain")Require(hits.Length==48 && dups==0,root);
        probes.Add(new(gc,mode,id,name,hits.Length,dups));
        counts.WriteLine($"{gc},{mode},{id},{name},32,{hits.Length},{dups},{first},{hits.Distinct().Count()}");
    }
}
if(args.Contains("--trace"))return;

var code=new List<Size>();
using(var methods=Csv("Methods","framework,gc,mode,policy,name,size"))
using(var size=Csv("Code","framework,gc,mode,policy,core,total,methods"))
using(var tests=Csv("Validation","framework,gc,mode,policies,races,boundaries,schedules,original,adapted"))
using(var layout=Csv("Layout","framework,gc,mode,policy,object,minBytes,exact,rounds,unloaded"))
foreach(string f in frameworks)
foreach(string gc in gcs)
foreach(string mode in modes)
{
    var dir=Dir(f,gc,mode);
    string check=File.ReadAllText($"{dir}/Check.log");
    int Count(string pattern)=>Regex.Matches(check,pattern).Sum(x=>int.Parse(x.Groups[1].Value));
    int Passed(string name,int expected)
    {
        if(mode=="native")return 0;
        var log=File.ReadAllText($"{dir}/{name}.log");
        Require(log.Contains("summary: Passed!") && Regex.IsMatch(log,@"succeeded:\s+"+expected+@"\b"),dir+name);
        return expected;
    }
    int races=Count(@"races=(\d+)"), boundaries=Count(@"Boundaries \w+ passed=(\d+)"), schedules=Count(@"Schedules \w+ passed=(\d+)");
    Require(races==24*ids.Length && boundaries==152*ids.Length && schedules==235*ids.Length &&
        check.Contains("Getter and depth checks passed=29") && check.Contains("walk enabled=True"),dir);
    tests.WriteLine($"{f},{gc},{mode},{ids.Length},{races},{boundaries},{schedules},{Passed("Tests",116)},{Passed("Regression",116*(ids.Length-1))}");
    bool native=mode=="native";
    if(!native)
    {
        var samples=Rows($"{dir}/layout.csv").GroupBy(r=>(r[0],r[1])).ToArray();
        Require(samples.Length==2*ids.Length,dir);
        foreach(var g in samples)
        {
            int exact=g.Count(r=>r[4]==r[5]);
            Require(exact>=5 && g.Count()==7 && g.All(r=>r[6]=="true"),dir);
            layout.WriteLine($"{f},{gc},{mode},{g.Key.Item1},{g.Key.Item2},{g.Min(r=>long.Parse(r[4]))/4096},{exact},7,true");
        }
    }
    var map=native?File.ReadLines($"{dir}/Native.map.xml").Where(l=>l.Contains("<MethodCode Name=\"Variants_TedToolkit_Raii_") && l.Contains("Tracker_"))
        .Select(l=>Regex.Match(l,"Name=\"Variants_TedToolkit_Raii_([^\"]+)\" Length=\"(\\d+)\"")).Where(m=>m.Success)
        .Select(m=>(Name:m.Groups[1].Value,Bytes:int.Parse(m.Groups[2].Value))).ToArray():
        Rows($"{dir}/Events.csv").GroupBy(r=>r[2]).Select(g=>g.Last()).Select(r=>(Name:r[0].Replace("TedToolkit.Raii.","").Replace("+","_")+"__"+r[1],Bytes:int.Parse(r[4]))).ToArray();
    foreach(string id in ids)
    {
        string type=(id=="B"?"Raii":id)+"Tracker";
        var bodies=map.Where(m=>m.Name.StartsWith(type+"_") && !m.Name.Contains("TrackEntries")).ToArray();
        foreach(var method in bodies)methods.WriteLine($"{f},{gc},{mode},{id},{method.Name},{method.Bytes}");
        int core=bodies.Single(x=>x.Name==type+"__TryTrackRangeCore").Bytes;
        int total=bodies.Sum(x=>x.Bytes);
        code.Add(new(f,gc,mode,id,core,total));
        size.WriteLine($"{f},{gc},{mode},{id},{core},{total},{bodies.Length}");
    }
}
if(args.Contains("--code"))return;
var solo=Rows("SoloMemory.csv").Where(x=>x[2]=="Idle").ToDictionary(x=>(x[0],x[1]));
var images=Rows("SoloCode.csv").ToDictionary(x=>(x[0],x[1]));
Require(images.Count==ids.Length*2 && solo.Count==ids.Length*2,"Incomplete AOT images");
foreach(var row in Rows("SoloSamples.csv").Where(r=>r[4] is "Stable512" or "StablePoly"))
    Require(long.Parse(row[6])==(row[1]=="N54"?32:0)*long.Parse(row[5]),"Unexpected stable allocation "+row[1]);

using(var rss=Csv("Resident","framework,gc,mode,policy,workingKiB,growthKiB,privateKiB,managedB,minKiB,maxKiB"))
foreach(string f in frameworks)
foreach(string gc in gcs)
foreach(string mode in modes)
foreach(string id in ids)
{
    string dir=Dir(f,gc,mode);
    var working=Enumerable.Range(1,3).Select(i=>File.ReadAllText($"{dir}/rss/{i}-{id}/resident.csv").Split(',')).ToArray();
    Require(working.All(x=>x[0]==id),dir);
    double K(int i)=>Median(working.Select(x=>long.Parse(x[i])/1024d));
    double growth=Median(working.Select(x=>(long.Parse(x[3])-long.Parse(x[1]))/1024d));
    rss.WriteLine($"{f},{gc},{mode},{id},{K(3)},{growth},{K(4)},{K(5)*1024},{working.Min(x=>long.Parse(x[3]))/1024},{working.Max(x=>long.Parse(x[3]))/1024}");
}

string[] finalists=["B","L2","M2","N11","N13","N22","N34","N42","N44","N54","P3","P4","P7","P8","P9"];
var confirmations=new List<Cell>();
using(var output=Csv("Control","gc,mode,pass,input,policy,ns,percent,bytesPerBatch"))
foreach(var gc in gcs)
foreach(var mode in modes)
foreach(var pass in new[]{"Forward","Reverse"})
{
    string path="preflight/"+Dir("net11.0",gc,mode);
    Require(File.ReadAllText($"{path}/Check.log").Contains("Getter and depth checks passed=15"),path);
    var groups=Rows($"{path}/{pass}.csv").GroupBy(x=>(x[0],x[1])).ToDictionary(g=>g.Key,g=>g.ToArray());
    Require(groups.Count==finalists.Length*30,path);
    foreach(var ((input,id),cells) in groups)
    {
        Require(finalists.Contains(id)&&cells.Length==finalists.Length&&cells.Select(x=>int.Parse(x[2])).SequenceEqual(Enumerable.Range(0,finalists.Length)),path+id);
        var baseline=groups[(input,"B")];
        double ratio=Median(cells.Select((x,i)=>double.Parse(x[3])/double.Parse(baseline[i][3])));
        double ns=Median(cells.Select(x=>double.Parse(x[3])));
        double bytes=Median(cells.Select(x=>long.Parse(x[4])/48d));
        confirmations.Add(new("net11.0",gc,mode,pass,input,id,ns,ratio));
        output.WriteLine($"{gc},{mode},{pass},{input},{id},{ns:F3},{Percent(ratio):F3},{bytes:F2}");
    }
}
using(var control=Csv("ControlScores","mode,policy,overall,plain,miss,depth,poly,worst,case"))
foreach(string mode in modes.Append("all"))
foreach(string id in finalists)
{
    var set=confirmations.Where(x=>x.Id==id && (mode=="all" || x.Mode==mode)).ToArray();
    double Value(string name)=>Median(set.Where(c=>c.Input==name).Select(c=>c.Ratio));
    string worst=names.MaxBy(Value)!;
    double Delta(IEnumerable<string> cases)=>Percent(Geo(cases.Select(Value)));
    control.WriteLine($"{mode},{id},{Delta(names):F3},{Percent(Value("Plain")):F3},{Delta(["State","From","Custom","Long","Erased"]):F3},"+
        $"{Delta(names.Where(x=>char.IsDigit(x[^1])&&!x.StartsWith("Poly"))):F3},{Delta(names.Where(x=>x.StartsWith("Poly"))):F3},{Percent(Value(worst)):F3},{worst}");
}
if(args.Contains("--control"))return;


using(var training=Csv("Training","gc,mode,pass,training,input,policy,medianNsPerItem,percent"))
using(var mismatch=Csv("Mismatch","gc,mode,pass,policy,cases,median,worst,training,input"))
foreach(var gc in gcs)
foreach(var mode in modes)
foreach(var pass in new[]{0,1})
{
    var set=new List<(string Id,string Train,string Name,double Cost)>();
    foreach(var train in new[]{"Plain","State","From","Custom","Equal","Poly","Blend"})
    {
        var path=$"shift{pass}/net11.0/{gc}/{mode}/{train}/Shift.csv";
        var rows=Rows(path).GroupBy(r=>(r[1],r[2])).ToDictionary(g=>g.Key,g=>g.OrderBy(r=>int.Parse(r[3])).ToArray());
        Require(rows.Count==ids.Length*10,path);
        foreach(var ((input,id),data) in rows)
        {
            var baseline=rows[(input,"B")];
            Require(data.Length==13 && data.All(r=>r[0]==train) && data.Select(r=>int.Parse(r[3])).SequenceEqual(Enumerable.Range(0,13)),path);
            double delta=Percent(Median(data.Select((r,i)=>double.Parse(r[4])/double.Parse(baseline[i][4]))));
            training.WriteLine($"{gc},{mode},{pass},{train},{input},{id},{Median(data.Select(r=>double.Parse(r[4]))):F4},{delta:F3}");
            if(train!=input)set.Add((id,train,input,delta));
        }
    }
    foreach(var id in ids)
    {
        var cells=set.Where(x=>x.Id==id).ToArray();
        var worst=cells.MaxBy(x=>x.Cost);
        Require(cells.Length==63,id);
        mismatch.WriteLine($"{gc},{mode},{pass},{id},{cells.Length},{Median(cells.Select(x=>x.Cost)):F3},{worst.Cost:F3},{worst.Train},{worst.Name}");
    }
}
if(args.Contains("--training"))return;
using(var bdn=Csv("Benchmarks","gc,mode,suite,input,policy,medianNs,percent,bytesPerOperation,minNs,maxNs"))
using(var overview=Csv("BenchSummary","gc,mode,suite,policy,percent,wins,cases"))
foreach(string gc in gcs)
foreach(string mode in new[]{"on","off"})
{
    string dir=Dir("net11.0",gc,mode);
    var data=Rows(dir+"/Bdn.csv").GroupBy(r=>(suite:r[0],input:r[2],id:r[1])).ToDictionary(g=>g.Key,g=>g.ToArray());
    Require(data.Count==ids.Length*39 && data.Values.All(g=>g.Length==12),dir);
    var ratios=new List<(string Suite,string Id,double Ratio)>();
    foreach(var ((suite,input,id),rows) in data)
    {
        var samples=rows.Select(x=>double.Parse(x[4])).ToArray();
        double median=Median(samples);
        double ratio=median/Median(data[(suite,input,"B")].Select(x=>double.Parse(x[4])));
        Require(double.IsFinite(ratio) && median>0,input);
        bdn.WriteLine($"{gc},{mode},{suite},{input},{id},{median:F3},{Percent(ratio):F3},{rows.First()[5]},{samples.Min():F3},{samples.Max():F3}");
        ratios.Add((suite,id,ratio));
    }
    foreach(var g in ratios.GroupBy(r=>(r.Suite,r.Id)))
        overview.WriteLine($"{gc},{mode},{g.Key.Suite},{g.Key.Id},{Percent(Geo(g.Select(r=>r.Ratio))):F3},{g.Count(x=>x.Ratio<1)},{g.Count()}");
}
var markdown=new StringBuilder("# Registration results\n\n");
markdown.AppendLine("See the [protocol and decision](../README.md) and the [interactive comparison](Report.html). All changes below refer to elapsed time relative to B32. Negative values are faster. Each overall score weights all 30 workloads equally, including 15 inheritance-depth cases.\n");
markdown.AppendLine("## Repeat with no other study jobs running\n\nEach column weights the 30 input cases equally. The first and second sweep columns aggregate all configurations. See the [full repeat scores](RepeatScores.csv) and [input grid](RepeatGrid.csv).\n");
markdown.AppendLine("| Policy | First sweep | Repeat | Repeat PGO on | Repeat PGO off | Repeat Native AOT | Repeat depth | Repeat round-robin |");
markdown.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
var repeats=Rows("RepeatScores.csv").ToDictionary(x=>(x[0],x[1]));
foreach(var id in ids.OrderBy(id=>double.Parse(repeats[("all",id)][10])))
{
    double first=Percent(ranked.Single(s=>s.Mode=="all" && s.Id==id).Data[8]);
    var fields=new[]{first,double.Parse(repeats[("all",id)][10]),double.Parse(repeats[("on",id)][10]),double.Parse(repeats[("off",id)][10]),double.Parse(repeats[("native",id)][10]),double.Parse(repeats[("all",id)][8]),double.Parse(repeats[("all",id)][9])};
    markdown.AppendLine($"| {id} | "+string.Join(" | ",fields.Select(x=>x.ToString("+0.00;-0.00;0.00")+"%"))+" |");
}
markdown.AppendLine("\n## First sweep\n");
foreach(var mode in new[]{"all","on","off","native"})
{
    markdown.AppendLine("## "+(mode switch{"on"=>"Tiered PGO enabled","off"=>"Tiered PGO disabled","native"=>"Native AOT",_=>"All configurations"})+"\n");
    markdown.AppendLine("| Policy | Plain | State | From | Custom | Mixed | Miss | Depth | Poly | Overall | Forward | Reverse | Worst | Input |");
    markdown.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|");
    foreach(var score in ranked.Where(s=>s.Mode==mode).OrderBy(s=>s.Data[8]))
        markdown.AppendLine($"| {score.Id} | "+string.Join(" | ",score.Data.Select(x=>Percent(x).ToString("+0.00;-0.00;0.00")+"%"))+$" | {score.Worst} |");
    markdown.AppendLine();
}
markdown.AppendLine("## Instruction probes and footprint\n\n.NET 11 win-x64. Duplicate counts use the async subclass and the two stateful types with PGO enabled. JIT method totals use Workstation GC. The native column uses the single-candidate Workstation executable. Working sets use post-GC snapshots in KiB, W / S.\n");
markdown.AppendLine("| Policy | Async W / S | Stateful W / S | JIT on B | JIT off B | AOT core B | AOT total B | Idle W / S KiB |");
markdown.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
foreach(var id in ids)
{
    string Repeated(string name)=>string.Join(" / ",gcs.Select(gc=>probes.Single(p=>p.GC==gc && p.Mode=="on" && p.Id==id && p.Input==name).Duplicates));
    int Total(string mode)=>code.Single(c=>c.Id==id && c.Framework=="net11.0" && c.GC=="workstation" && c.Mode==mode).Bytes;
    var img=images[("workstation",id)];
    Require(Total("native")==int.Parse(img[3]),"Check maps for "+id);
    string ws=string.Join(" / ",gcs.Select(gc=>solo[(gc,id)][13]));
    markdown.AppendLine($"| {id} | {Repeated("Async")} | {Repeated("State")} | {Total("on")} | {Total("off")} | {img[2]} | {img[3]} | {ws} |");
}
markdown.AppendLine("\n## Confirmation without the classification interface\n\nP7 to P9 only appear in this .NET 11 check.\n");
markdown.AppendLine("| Policy | Overall | Plain | Miss | Depth | Poly | Worst | Input |");
markdown.AppendLine("|---|---:|---:|---:|---:|---:|---:|---|");
foreach(var row in Rows("ControlScores.csv").Where(r=>r[0]=="all").OrderBy(r=>double.Parse(r[2])))
    markdown.AppendLine($"| {row[1]} | "+string.Join(" | ",row[2..8].Select(v=>v+"%"))+$" | {row[8]} |");
File.WriteAllText("Report.md",markdown.ToString());

var grid=Rows("Grid.csv").Select(x=>new object[]{x[0],x[1],x[2],x[3],double.Parse(x[4]),double.Parse(x[5])});
var bench=Rows("Benchmarks.csv").Select(x=>new object[]{x[1],x[0],x[4],x[2]+" / "+x[3],double.Parse(x[5]),double.Parse(x[6])});
var confirmed=confirmations.GroupBy(x=>(x.Mode,x.GC,x.Id,x.Input)).Select(x=>new object[]{x.Key.Mode,x.Key.GC,x.Key.Id,x.Key.Input,Median(x.Select(c=>c.Ns)),Percent(Median(x.Select(c=>c.Ratio)))});
var duplicate=probes.Select(x=>new object[]{x.Mode,x.GC,x.Id,x.Input,x.Total,x.Duplicates});
var repeat=Rows("RepeatGrid.csv").Select(x=>new object[]{x[0],x[1],x[2],x[3],double.Parse(x[4]),double.Parse(x[5])});
var serial=Rows("Confirm.csv").Select(x=>new object[]{x[1],x[0],x[4],x[2]+" / "+x[3],double.Parse(x[5]),double.Parse(x[6])});
var json=JsonSerializer.Serialize(new {repeat,grid,bench,serial,check=confirmed,duplicate});
var html=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"View.html"));
File.WriteAllText("Report.html",html.Replace("/*DATA*/",json));
Console.WriteLine($"Verified {pairs.Count} timing cells and {probes.Count} instruction batches.");
record Cell(string Framework,string GC,string Mode,string Pass,string Input,string Id,double Ns,double Ratio);
record Score(string Mode,string Id,double[] Data,string Worst);
record Probe(string GC,string Mode,string Id,string Input,int Total,int Duplicates);
record Size(string Framework,string GC,string Mode,string Id,int Core,int Bytes);
