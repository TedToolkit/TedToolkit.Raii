using System.Globalization;
using System.Text.RegularExpressions;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var (root,stage,dest)=(args[0],args[1],args[2]);
Directory.CreateDirectory(dest);
if(stage=="BulkCode")
{
    NativeCode.Inspect(root,dest);
    return;
}
if(stage=="Branch")
{
    BranchReport.Run(root,dest,args[3]);
    return;
}
if(stage=="Dispatch")
{
    DispatchReport.Run(root,dest,args[3]);
    return;
}
if(stage=="HotRange")
{
    HotReport.Run(root,args[3],dest,args.Length>4?args[4]:"");
    return;
}
if(stage=="Registers")
{
    RegisterReport.Run(root,args[3],dest,args.Length>4?args[4]:"");
    return;
}
if(stage=="Dual")
{
    Dual.Report(dest,args[3],int.Parse(args[4]));
    return;
}
StreamWriter Csv(string name,string columns)
{
    var writer=File.CreateText(Path.Combine(dest,stage+name+".csv"));
    writer.WriteLine(columns);
    return writer;
}
string[] modes=["workstation-off","workstation-on","server-off","server-on","workstation-native","server-native"];
if(stage=="Trace")
{
    int count=Environment.GetEnvironmentVariable("RAII_SPILL")=="1"?6:Environment.GetEnvironmentVariable("RAII_HOT")=="1"?5:Environment.GetEnvironmentVariable("RAII_REUSE")=="1"?30:Environment.GetEnvironmentVariable("RAII_REGISTERS")=="1"?34:33;
    if(Environment.GetEnvironmentVariable("RAII_FOOTPRINT")=="1")count=7;
    if(Environment.GetEnvironmentVariable("RAII_RANGE")=="1")count=8;
    Code.Report(root,modes,Csv,count,500,1600,16);
    return;
}
if(stage=="Final") Validation.Report(root,modes,Csv,"Legacy");

double Median(IEnumerable<double> series)
{
    var a=series.Order().ToArray();
    if(a.Length==0)throw new InvalidDataException("Missing values");
    return (a[a.Length/2]+a[(a.Length-1)/2])/2;
}
var cells=new List<Cell>();
using var data=Csv("Cells","trial,mode,id,test,input,rounds,medianNs,medianBytes,vsBeforePct,vsLegacyPct");
void Record(int trial,string mode,string id,string test,string input,int rounds,double ns,double bytes,double ratio,double legacy)
{
    if(!double.IsFinite(ratio) || ratio<=0)throw new InvalidDataException($"{mode} {test} {input}");
    cells.Add(new(trial,mode,id,test,input,ratio));
    data.WriteLine($"{trial},{mode},{id},{test},{input},{rounds},{ns:F3},{bytes:F3},{ratio*100-100:F3},{100*legacy-100:F3}");
}

IEnumerable<Row> Read(string dir,string file,string? solo=null)
{
    foreach(var line in File.ReadLines(Path.Combine(dir,file+".csv")).Skip(1))
    {
        var a=line.Split(',');
        var test=file=="split"?"split":a[1];
        var input=file=="split"?string.Join('/',a[..3]):a[0];
        yield return new(solo??a[^4],test,input,int.Parse(a[^3]),double.Parse(a[^2]),double.Parse(a[^1]));
    }
}
void Compare(IEnumerable<Row> source,string mode,int trial,bool paired,int rounds,int inputs)
{
    var grid=source.GroupBy(x=>(x.Test,x.Input)).ToArray();
    if(grid.Length!=inputs)throw new InvalidDataException($"Inputs {grid.Length}, expected {inputs} {mode}");
    var participants=grid[0].Select(x=>x.Id).Distinct().Order().ToArray();
    foreach(var g in grid)
    {
        var rows=g.GroupBy(x=>x.Id).ToDictionary(x=>x.Key,x=>x.OrderBy(r=>r.Round).ToArray());
        if(!participants.SequenceEqual(rows.Keys.Order()))throw new InvalidDataException("Missing policy");
        foreach(var (id,values) in rows)
        {
            if(!values.Select(x=>x.Round).SequenceEqual(Enumerable.Range(0,rounds)))
                throw new InvalidDataException($"Incomplete {mode} {id} {g.Key}");
            double ns=Median(values.Select(x=>x.Ns));
            double Ratio(string control)=>paired
                ?Median(values.Zip(rows[control],(x,y)=>x.Ns/y.Ns))
                :ns/Median(rows[control].Select(x=>x.Ns));
            Record(trial,mode,id,g.Key.Test,g.Key.Input,rounds,ns,Median(values.Select(x=>x.Bytes)),Ratio("Before"),Ratio("Legacy"));
        }
    }
}

if(stage is "Isolated" or "Confirm" or "Shipping" or "Fresh")
{
    using var footprint=Csv("Memory","trial,mode,id,ownerBytes,heap,workingSet,privateBytes,rangeBytes,trackerBytes,rangeHash,sha256");
    foreach(var trialDir in Directory.GetDirectories(Path.Combine(root,stage)).Order())
    foreach(var gc in new[]{"workstation","server"})
    {
        if(!int.TryParse(Path.GetFileName(trialDir),out int trial))continue;
        var all=new List<Row>();
        foreach(var folder in Directory.GetDirectories(Path.Combine(trialDir,gc)).Order())
        {
            var id=Path.GetFileName(folder);
            var source=(stage is "Shipping" or "Fresh") && id is not ("Package" or "Replica") ? args[3] : root;
            var pub=Path.Combine(source,"single",id,"net11.0",gc,"native");
            var hash=File.ReadAllText(Path.Combine(pub,"native.hash")).Trim();
            var mem=File.ReadAllText(Path.Combine(folder,"memory.csv")).Trim().Split(',');
            if(mem[1]!="72")throw new InvalidDataException("Owner size "+mem[1]);
            int total=0,range=0;
            string digest="";
            foreach(var line in File.ReadLines(Path.Combine(pub,"Native.map.xml")))
            {
                var match=Regex.Match(line,"<MethodCode Name=\"Native_TedToolkit_Raii_PackageTracker_(\\w+)\" Length=\"(\\d+)\"");
                if(!match.Success)continue;
                int size=int.Parse(match.Groups[2].Value);
                total+=size;
                if(match.Groups[1].Value=="_GenericRange")
                {
                    range=size;
                    digest=Regex.Match(line,"Hash=\"([a-f0-9]+)\"").Groups[1].Value;
                }
            }
            if(range==0 || digest=="")throw new InvalidDataException(pub);
            footprint.WriteLine($"{trial},{gc}-native,{id},{string.Join(',',mem[1..])},{range},{total},{digest},{hash}");
            all.AddRange(Read(folder,"solo",id));
            all.AddRange(Read(folder,"split",id));
        }
        Compare(all,gc+"-native",trial,false,32,54);
    }
}
else
{
    var runs=stage=="Trials"?Directory.GetDirectories(root,"Trial*").Order().ToArray():[Path.Combine(root,stage)];
    if(runs.Length==0)throw new ArgumentException("No runs");
    int i=0;
    foreach(var run in runs)
    {
        i++;
        foreach(var mode in modes)
        {
            var dir=Path.Combine(run,mode);
            bool screen=stage=="Screen";
            Compare(Read(dir,"matrix").Concat(Read(dir,"split")),mode,i,true,screen?12:32,screen?40:54);
        }
    }
}
using var file=Csv("Summary","mode,id,first,second,tail31,warm,cold,plain,sync,async,state,from,deep,poly,period3,shift,score");
foreach(var mode in cells.Select(c=>c.Mode).Distinct().Concat(["all","jit","native","off","on"]))
foreach(var policy in cells.Where(c=>c.Mode==mode||mode=="all"||mode=="jit"&&!c.Mode.EndsWith("-native")||c.Mode.EndsWith("-"+mode)).GroupBy(c=>c.Id).OrderBy(g=>g.Key))
{
    // Each input gets one vote within its group. Reduce process noise before ranking.
    double Score(string test,params string[] shapes)
    {
        var groups=policy.Where(x=>x.Test==test&&(shapes.Length==0||shapes.Contains(x.Input))).GroupBy(x=>x.Trial);
        return Median(groups.Select(g=>Math.Exp(g.Average(x=>Math.Log(x.Ratio)))));
    }
    var first=Score("split","Sync/1/0","Async/1/0");
    var hot=Score("warm");
    var cold=Score("cold");
    var plain=Score("warm","Plain");
    double[] row=[first,Score("split","Async/1/1"),Score("split","Plain/31/1"),hot,cold,plain,
        Score("split","Sync/32/0"),Score("split","Async/32/0"),Score("split","State/32/0"),Score("split","From/32/0"),
        Score("warm","DeepPair"),Score("warm","P16x32"),Score("warm","Period3"),Score("warm","ABThenPair"),
        Math.Pow(first*hot*cold*plain,0.25)];
    file.WriteLine($"{mode},{policy.Key},{string.Join(',',row.Select(x=>(x*100-100).ToString("F2")))}");
}
record Row(string Id,string Test,string Input,int Round,double Ns,double Bytes);
record Cell(int Trial,string Mode,string Id,string Test,string Input,double Ratio);
