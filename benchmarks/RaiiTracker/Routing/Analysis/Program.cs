using System.Globalization;
using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
Directory.SetCurrentDirectory(args[0]);
if(args.Contains("--preflight")){VersionControl.Analyze();return;}
string[] ids="B L2 N42 P3 T4 N13 U1 U2 U3 V1 V2 V3 V4 V5 W1 W2 W3 W4 W5 X1 X2 X3 Y1 Y2 Y3 Y4 Y5 Y6 Y7 Y8 Y9 Y10".Split();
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

// A repeated check compares the same concrete object with the same exact
// method-table constant again. Class ancestry, interface maps, cache keys
// and self tests have different operands and do not belong in this metric.
var probes=new List<Probe>();
if(!args.Contains("--pairs")&&!args.Contains("--no-debug")&&!args.Contains("--images"))
{
using(var counts=Csv("Duplicates","gc,mode,policy,input,items,inline,repeat,firstSite,sites"))
foreach(string gc in gcs)
foreach(string mode in modes)
foreach(string id in ids)
{
    string root=$"solo/{id}/checks/{gc}/{mode}";
    
    var sites=File.ReadLines($"{root}/sites.csv").Skip(1)
        .Select(l=>l.Trim('"').Split("\",\"")).Where(s=>s[1]=="type" && (id!="U2" || mode=="native" || s[2].Contains("qword ptr [")))
        .ToDictionary(s=>s[0],s=>s[3].Split(',').Last());
    // A cold second loop can lower the sealed wrapper check to a helper
    // with the exact same target. Count it as a boundary, not as an inline cmp.
    var calls=File.ReadLines($"{root}/sites.csv").Skip(1)
        .Select(l=>l.Trim('"').Split("\",\"")).Where(s=>s[1]=="class")
        .ToDictionary(s=>s[0],s=>s[3].Split(',').Last());
    var text=File.ReadAllText($"{root}/hits.log");
    var batches=Regex.Matches(text,@"(?ms)^BEGIN_(\w+)\r?\n(.*?)^END_\1")
        .ToDictionary(m=>m.Groups[1].Value,m=>Regex.Matches(m.Groups[2].Value,@"(?m)^HIT_([a-f0-9]+)")
            .Select(hit=>hit.Groups[1].Value).ToArray());
    Require(batches.Count==21,root);
    string first=batches["Plain"].FirstOrDefault(sites.ContainsKey)??"";
    // The prefix, tail and unrolled loops can have a second copy of the ordinary probes.
    // Match the type constant as well as the first instruction address.
    foreach(var (name,all) in batches)
    {
        var hits=all.Where(sites.ContainsKey).ToArray();
        int n=0,dups=0;
        var seen=new HashSet<string>();
        foreach(string pc in all)
        {
            if(id!="B" && (sites.GetValueOrDefault(pc)??calls.GetValueOrDefault(pc))==sites[first]){n++;seen.Clear();}
            if(!sites.ContainsKey(pc))continue;
            if(!seen.Add(sites[pc]))dups++;
        }
        if(id=="B")
        {
            // With the mixed warmup the first cast can also be guarded.
            // Count a repeated target only within the same input element.
            var frequencies=hits.GroupBy(x=>x).Select(g=>g.Count()).ToArray();
            Require(frequencies.All(x=>x<=32),root);
            dups=0;
            if(hits.Length>0 && sites.Values.Distinct().Count()!=sites.Count)
            {
                Require(hits.Count(x=>x==hits[0])==32,root);
                seen.Clear();
                foreach(string pc in hits)
                {
                    if(pc==hits[0])seen.Clear();
                    if(!seen.Add(sites[pc]))dups++;
                }
            }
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


}
using(var stats=Csv("Instructions","gc,mode,policy,input,exact,duplicates,helperCalls,ancestorComparisons"))
foreach(var item in probes.GroupBy(p=>(p.GC,p.Mode,p.Id)))
{
    var (gc,mode,id)=item.Key;
    var hits=Rows($"solo/{id}/checks/{gc}/{mode}/counts.csv").GroupBy(x=>x[3]).ToDictionary(g=>g.Key,g=>g.ToArray());
    foreach(var p in item)
    {
        var rows=hits.GetValueOrDefault(p.Input)??[];
        int Sum(string kind)=>rows.Where(r=>r[4]==kind).Sum(r=>int.Parse(r[6]));
        string Observed(string kind)=>rows.Any(r=>r[4]==kind)?Sum(kind).ToString():"";
        Require(Sum("type")==p.Total || (id=="U2" && Sum("type")>=p.Total),"Inconsistent inline count "+id);
        stats.WriteLine($"{gc},{mode},{id},{p.Input},{p.Total},{p.Duplicates},{Observed("class")},{Observed("ancestry")}");
    }
}
if(args.Contains("--trace")){Console.WriteLine($"Validated {probes.Count} batches.");return;}
var pairs=new List<Cell>();
var ranked=new List<Score>();
if(!args.Contains("--code")&&!args.Contains("--images"))
{
using(var sweep=Csv("Pairs","framework,gc,mode,pass,input,policy,ns,percent,allocatedBytes,rounds"))
foreach(string f in frameworks)
foreach(string gc in gcs)
foreach(string mode in modes)
foreach(string pass in new[]{"Forward","Reverse"})
{
    var dir=Dir(f,gc,mode);
    var rows=Rows($"{dir}/{pass}.csv").GroupBy(r=>(r[0],r[1])).ToDictionary(g=>g.Key,g=>g.ToArray());
    Require(rows.Count==ids.Length*68,dir);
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
Require(names.Length==68,"Input coverage");
using(var strata=Csv("Environments","framework,gc,mode,policy,overall,plain,depth16,poly,first,reverse,worst,input"))
foreach(var g in pairs.GroupBy(x=>(x.Framework,x.GC,x.Mode,x.Id)))
{
    var row=g.Key;
    var byInput=g.GroupBy(x=>x.Input).ToDictionary(z=>z.Key,z=>Median(z.Select(c=>c.Ratio)));
    Require(byInput.Count==68 && g.Count()==136,"Incomplete environment");
    double mean(string order)=>Geo(g.Where(x=>x.Pass==order).Select(x=>x.Ratio));
    var worst=byInput.MaxBy(p=>p.Value);
    double deep=Geo(new[]{"Sync16","Async16","Mixed16"}.Select(n=>byInput[n]));
    double poly=Geo(byInput.Where(p=>p.Key.StartsWith("Poly")&&p.Key!="Poly1").Select(p=>p.Value));
    double[] values=[Geo(byInput.Values),byInput["Plain"],deep,poly,mean("Forward"),mean("Reverse"),worst.Value];
    strata.WriteLine($"{row.Framework},{row.GC},{row.Mode},{row.Id},"+string.Join(',',values.Select(x=>Percent(x).ToString("F3")))+","+worst.Key);
}
string[] main=["Plain","State","From","Custom","Blend"];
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
    double poly=Group(names.Where(i=>i.StartsWith("Poly")&&i!="Poly1"));
    double[] values=[..main.Select(i=>Value(i)),miss,depth,poly,Overall(),Overall("Forward"),Overall("Reverse"),Value(worst)];
    ranked.Add(new Score(mode,id,values,worst));
    report.WriteLine($"{mode},{id},"+string.Join(',',values.Select(v=>Percent(v).ToString("F3")))+","+worst);
}
foreach(var mode in modes.Append("all"))
{
    Console.WriteLine($"{mode} fastest "+string.Join(" ",ranked.Where(s=>s.Mode==mode).OrderBy(s=>s.Data[8]).Take(4).Select(s=>$"{s.Id} {Percent(s.Data[8]):F2}%")));
}
}
// Isolate one change at a time with matched inputs.
if(ranked.Count!=0)
using(var contrast=Csv("Contrasts","mode,reference,policy,overall,plain,poly"))
foreach(string mode in modes.Append("all"))
foreach(string group in new[]{"L2 X1","L2 X2","L2 X3","V1 Y1","V5 Y2","W1 Y3","W2 Y4","W3 Y5","W4 Y6","W5 Y7","Y7 Y8","U3 Y9","Y3 Y10"})
{
    string[] ids2=group.Split();
    double[] Data(string id)=>ranked.Single(s=>s.Id==id && s.Mode==mode).Data;
    double Delta(int i)=>Percent(Data(ids2[1])[i]/Data(ids2[0])[i]);
    contrast.WriteLine($"{mode},{ids2[0]},{ids2[1]},{Delta(8):F3},{Delta(0):F3},{Delta(7):F3}");
}
if(args.Contains("--pairs"))return;
foreach(var f in frameworks)
{
    string hash=File.ReadAllText($"{f}.before").Trim();
    Require(File.ReadAllLines("production.txt").Contains($"{f} {hash}"),"Changed production DLL "+f);
}
foreach(var file in frameworks.Select(f=>$"{f}/x86/off/Check.log").Where(File.Exists))
    Require(File.ReadAllText(file).Contains($"Getter and depth checks passed={ids.Length}"),file);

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
        check.Contains($"Getter and depth checks passed={ids.Length}"),dir);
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
// PE virtual size excludes raw section alignment. Preserve only the header
// needed to replay this check when the original native executable is absent.
using(var report=Csv("Images","gc,policy,trackerBytes,methodCodeBytes,textVirtualBytes,textRawBytes,methodCount"))
foreach(string gc in gcs)
foreach(string id in ids)
{
    string root=$"solo/{id}/net11.0/{gc}/native";
    string exe=$"{root}/Native.exe", header=$"{root}/header.bin";
    if(File.Exists(exe))
    {
        using var stream=File.OpenRead(exe);
        string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        Require(hash==images[(gc,id)][5],root);
        stream.Position=0;
        var page=new byte[4096];
        stream.ReadExactly(page);
        File.WriteAllBytes(header,page);
    }
    using var pe=new System.Reflection.PortableExecutable.PEReader(File.OpenRead(header));
    var section=pe.PEHeaders.SectionHeaders.Single(s=>s.Name==".text");
    using var xml=System.Xml.XmlReader.Create($"{root}/Native.map.xml");
    int methods=0,bytes=0;
    while(xml.Read())
    {
        if(xml.NodeType!=System.Xml.XmlNodeType.Element||xml.Name!="MethodCode")continue;
        bytes+=int.Parse(xml.GetAttribute("Length")!);
        methods++;
    }
    Require(methods>0 && section.VirtualSize>0,root);
    report.WriteLine($"{gc},{id},{images[(gc,id)][3]},{bytes},{section.VirtualSize},{section.SizeOfRawData},{methods}");
}
if(args.Contains("--images"))return;
foreach(var row in Rows("SoloSamples.csv").Where(r=>r[4] is "Stable512" or "StablePoly"))
    Require(long.Parse(row[6])==(row[1] switch {"U1"=>1024,"U2"=>32,_=>0})*long.Parse(row[5]),"Unexpected stable allocation "+row[1]);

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
if(!args.Contains("--without-bdn"))
{
using(var bdn=Csv("Benchmarks","gc,mode,suite,input,policy,medianNs,percent,bytesPerOperation,minNs,maxNs"))
using(var overview=Csv("BenchSummary","gc,mode,suite,policy,percent,wins,cases"))
foreach(string gc in gcs)
foreach(string mode in new[]{"on","off"})
{
    string dir=Dir("net11.0",gc,mode);
    var data=Rows(dir+"/Bdn.csv").GroupBy(r=>(suite:r[0],input:r[2],id:r[1])).ToDictionary(g=>g.Key,g=>g.ToArray());
    Require(data.Count==ids.Length*51 && data.Values.All(g=>g.Length==12),dir);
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
}
var control=Rows("Prime.csv").ToArray();
using(var primed=Csv("PrimeSummary","gc,policy,phase,pairs,deltaBytes,deltaHeap,minDeltaHeap,maxDeltaHeap"))
{
    var groups=control.GroupBy(x=>(gc:x[0],id:x[1],phase:x[3])).ToArray();
    Require(groups.Length==2*7*12,"Prime coverage");
    foreach(var g in groups)
    {
        Require(g.Count()==5&&g.Select(x=>x[2]).Distinct().Count()==5,"Prime placements");
        var heap=g.Select(x=>double.Parse(x[10])).ToArray();
        primed.WriteLine($"{g.Key.gc},{g.Key.id},{g.Key.phase},5,{Median(g.Select(x=>double.Parse(x[7])))},{Median(heap)},{heap.Min()},{heap.Max()}");
    }
}
var words=Rows("Search.csv").SelectMany(x=>new[]{x[4],x[6]}).Distinct(StringComparer.Ordinal).ToArray();
Require(Rows("Search.csv").Count(x=>x[2]=="9840")==ids.Length*8,"Search");
Require(Rows("Decisions.csv").Count()==ids.Length*43,"Source decisions");
Require(File.ReadAllLines("search.log").Count(l=>l.EndsWith(" passed 65 prefix probes"))==ids.Length,"Prefix checks");
var race=new List<Cell>();
var difficult=new List<Cell>();
using(var writers=Csv("Writers","gc,mode,input,policy,medianNs,percent,wins,overlap,rounds,pairedOverlap,percentPairedOverlap"))
using(var adversary=Csv("Witnesses","gc,mode,input,policy,medianNs,percent,wins,rounds"))
foreach(var gc in gcs)
foreach(var mode in modes)
foreach(bool concurrent in new[]{true,false})
{
    var file=$"writers/net11.0/{gc}/{mode}/"+(concurrent?"rows.csv":"rows.worst.csv");
    var data=Rows(file).Select(x=>concurrent?x[2..]:x)
        .GroupBy(r=>(name:r[0],id:concurrent?r[2]:r[1])).ToDictionary(g=>g.Key,g=>g.ToArray());
    int rounds=concurrent?32:21;
    Require(data.Count==ids.Length*(concurrent?14:words.Length),file);
    foreach(var ((name,id),samples) in data)
    {
        var baseline=data[(name,"B")];
        Require(samples.Length==rounds && ids.Contains(id) &&
            samples.Select(r=>int.Parse(r[concurrent?1:2])).SequenceEqual(Enumerable.Range(0,rounds)),file+id);
        var ratios=samples.Select((r,i)=>double.Parse(r[3])/double.Parse(baseline[i][3])).ToArray();
        double median=Median(samples.Select(r=>double.Parse(r[3])));
        double ratio=Median(ratios);
        Require(double.IsFinite(ratio)&&median>0,file);
        var part=$"{gc},{mode},{name},{id},{median:F3},{Percent(ratio):F3},{ratios.Count(x=>x<1)}";
        if(concurrent)
        {
            var joint=ratios.Where((v,i)=>samples[i][4]=="True"&&baseline[i][4]=="True").ToArray();
            string subset=joint.Length==0?"":Percent(Median(joint)).ToString("F3");
            writers.WriteLine($"{part},{samples.Count(x=>x[4]=="True")},{rounds},{joint.Length},{subset}");
        }
        else adversary.WriteLine($"{part},{rounds}");
        (concurrent?race:difficult).Add(new Cell("net11.0",gc,mode,"",name,id,median,ratio));
    }
}
VersionControl.Analyze();
var scored=Rows("RepeatScores.csv").ToDictionary(r=>(r[0],r[1]));
var repeated=Rows("RepeatGrid.csv").Where(x=>x[1]=="both").GroupBy(x=>(x[0],x[2]))
    .ToDictionary(g=>g.Key,g=>g.ToDictionary(x=>x[3],x=>1+double.Parse(x[5])/100));
Require(scored.Count==ids.Length*4&&repeated.Count==ids.Length*4,"Missing repeat");
var markdown=new StringBuilder("# RaiiTracker validation and dispatch results\n\n");
markdown.AppendLine("See the [protocol](../README.md) and the [interactive comparison](Report.html). Changes are elapsed time relative to B32. Negative values are faster. Each input gets equal weight within its group. Writers and search witnesses use separate .NET 11 processes. The first two columns are initial and repeated scores for the same 68 inputs. Individual sweep columns and the worst sweep case use the repeat.\n");
string[] shifts=["Swap","Revert","StableFirst","StableLast","FamilyLast","BothLast","PlainLast","PlainFirst","Burst","LateSame","LateOther"];
string[] periodic=["PairsDeep","PairsTrap","AltDeep","ReverseDeep","Stagger","DeepBurst","AB","ABC","ABCC","AABB","ABBA","ABAC","SamePair","Triple","LateHit","HTrap","HShift","BudgetEdge","LongMiss","LongCycle","RoundRobin","Interleaved","Skew","TrapTwo","TrapFour"];
using(var result=Csv("Summary","mode,policy,first,overall,plain,deep,poly,periodic,shift,writers,worstSweep,case,worstWitness,word"))
foreach(var mode in new[]{"all","on","off","native"})
{
    markdown.AppendLine($"## {mode}\n\n| Policy | Initial | Repeat | Plain | Depth 16 | Poly 2–32 | Periodic | Shift | 4 writers | Worst sweep | Worst search witness |\n|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
    foreach(var score in ranked.Where(s=>s.Mode==mode).OrderBy(s=>double.Parse(scored[(mode,s.Id)][10])))
    {
        string id=score.Id;
        bool Eligible(Cell x)=>x.Id==id&&(mode=="all"||x.Mode==mode);
        var med=repeated[(mode,id)];
        var second=scored[(mode,id)];
        Require(med.Count==68,id);
        double Change(string[] group)=>Geo(group.Select(x=>med[x]));
        var wt=race.Where(Eligible).GroupBy(x=>x.Input).Select(g=>Median(g.Select(x=>x.Ratio)));
        var worst=difficult.Where(Eligible).GroupBy(x=>x.Input).Select(g=>(Name:g.Key,Ratio:Median(g.Select(x=>x.Ratio)))).MaxBy(x=>x.Ratio);
        double[] values=[score.Data[8],1+double.Parse(second[10])/100,med["Plain"],Change(["Sync16","Async16","Mixed16"]),1+double.Parse(second[9])/100,Change(periodic),Change(shifts),Geo(wt)];
        string F(double v)=>Percent(v).ToString("+0.00;-0.00;0.00")+"%";
        markdown.AppendLine($"| {id} | "+string.Join(" | ",values.Select(F))+$" | {F(med[second[14]])} {second[14]} | {F(worst.Ratio)} {worst.Name} |");
        result.WriteLine($"{mode},{id},"+string.Join(',',values.Select(v=>Percent(v).ToString("F3")))+$",{Percent(med[second[14]]):F3},{second[14]},{Percent(worst.Ratio):F3},{worst.Name}");
    }
    markdown.AppendLine();
}
markdown.AppendLine("## Machine code and idle working set\n\nJIT columns use median tracker bytes across .NET 8–11 and both GC modes. AOT and working set use .NET 11 single-candidate images. The two working-set columns are medians of five fresh launches in KiB.\n");
markdown.AppendLine("| Policy | PGO on | PGO off | AOT work. | AOT server | WS work. | WS server | Max slots |\n|---|---:|---:|---:|---:|---:|---:|---:|");
foreach(string id in ids)
{
    double Jit(string mode)=>Median(code.Where(c=>c.Id==id&&c.Mode==mode).Select(x=>(double)x.Bytes));
    var w=solo[("workstation",id)];
    var s=solo[("server",id)];
    markdown.AppendLine($"| {id} | {Jit("on")} | {Jit("off")} | {images[("workstation",id)][3]} | {images[("server",id)][3]} | {w[13]} | {s[13]} | {Math.Max(int.Parse(w[10]),int.Parse(s[10]))} |");
}
File.WriteAllText("Report.md",markdown.ToString());
var repeat=Rows("RepeatGrid.csv").Select(x=>new object[]{x[0],x[1],x[2],x[3],double.Parse(x[4]),double.Parse(x[5])});
var grid=Rows("Grid.csv").Select(x=>new object[]{x[0],x[1],x[2],x[3],double.Parse(x[4]),double.Parse(x[5])});
var bench=(args.Contains("--without-bdn")?Enumerable.Empty<string[]>():Rows("Benchmarks.csv")).Select(x=>new object[]{x[1],x[0],x[4],x[2]+" / "+x[3],double.Parse(x[5]),double.Parse(x[6])});
var duplicate=probes.Select(x=>new object[]{x.Mode,x.GC,x.Id,x.Input,x.Total,x.Duplicates});
static object[] Encode(Cell x)=>[x.Mode,x.GC,x.Id,x.Input,x.Ns,Percent(x.Ratio)];
var sizes=code.Select(x=>new object[]{x.Mode,x.GC,x.Id,x.Framework,x.Core,x.Bytes});
var memory=Rows("SoloMemory.csv").Select(x=>new object[]{"native",x[0],x[1],x[2],double.Parse(x[11]),double.Parse(x[13])});
var decisions=Rows("Decisions.csv").Select(x=>new object[]{"source","both",x[0],x[1],int.Parse(x[6])+int.Parse(x[7]),int.Parse(x[3])});
var json=JsonSerializer.Serialize(new {repeat,grid,bench,writers=race.Select(Encode),worst=difficult.Select(Encode),duplicate,sizes,memory,decisions});
var html=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"View.html"));
File.WriteAllText("Report.html",html.Replace("/*DATA*/",json));
Console.WriteLine($"Verified {pairs.Count} timing cells and {probes.Count} instruction batches.");
record Cell(string Framework,string GC,string Mode,string Pass,string Input,string Id,double Ns,double Ratio);
record Score(string Mode,string Id,double[] Data,string Worst);
record Probe(string GC,string Mode,string Id,string Input,int Total,int Duplicates);
record Size(string Framework,string GC,string Mode,string Id,int Core,int Bytes);




