using System.Globalization;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string root = args[0], stage = args[1], dest = Path.Combine(args[2], stage);
Directory.CreateDirectory(dest);
string[] modes = ["server-off","server-on","workstation-off","workstation-on","server-native","workstation-native"];
bool partial = args.Contains("--partial");
if(stage is "Bench" or "Calibrate" or "Best" or "Drop")
{
    using var output = Csv("Paired","mode,shape,beforeNs,candidateNs,ratioPct,lowPct,highPct,beforeBytes,candidateBytes,minIterationMs");
    var totals = new List<double>();
    foreach(string mode in modes.Where(x=>!x.EndsWith("native")))
    {
        string path = Path.Combine(root,stage,mode,"paired.csv");
        if(stage=="Calibrate" && !File.Exists(path)) continue;
        var samples = File.ReadLines(path).Skip(1).Select(line=>line.Split(',')).GroupBy(x=>x[0]).ToArray();
        if(samples.Length!=7) throw new Exception(path);
        var ratios = new List<double>();
        foreach(var g in samples)
        {
            if(g.Count()!=9) throw new Exception(g.Key);
            double Med(int i) => Median(g.Select(x=>double.Parse(x[i])));
            var paired = g.Select(x=>double.Parse(x[4])/double.Parse(x[3])).Order().ToArray();
            ratios.Add(Median(paired));
            output.WriteLine($"{mode},{g.Key},{Med(3):F3},{Med(4):F3},{Pct(Median(paired))},{Pct(paired.First())},{Pct(paired.Last())},{Med(5):F3},{Med(6):F3},{g.Min(x=>double.Parse(x[2])):F3}");
        }
        totals.Add(Geo(ratios));
        output.WriteLine($"{mode},all,,,{Pct(Geo(ratios))},,,,,");
    }
    if(totals.Count==0) throw new Exception("Missing calibration");
    output.WriteLine($"all,all,,,{Pct(Geo(totals))},,,,,");
    return;
}
var rows = new List<Row>();
using var summary = Csv("Summary","mode,policy,small32,large64,track4096,release4096,total4096,release1024plus,stress,drained,cold,discardPlain,coldBytes");
using var lifetime = Csv("Lifetime","mode,size,policy,ns,trackNs,releaseNs,bytes,totalPct,trackPct,releasePct");
using var stress = Csv("Stress","mode,size,policy,nsPerItem,withDrainNsPerItem,bytesPerItem,gen0,gen1,gen2,postDrainHeapDelta,processWorkingSet,pct,withDrainPct");
using var grid = Csv("Grid","mode,input,policy,ns,bytes,pct");
using var comparison = Csv("Sizes","size,totalPct,trackPct,releasePct,bytes,vsDevTotalPct,vsDevTrackPct,vsDevReleasePct");
using var pressure = Csv("Pressure","size,nsPerItem,vsBeforePct,vsDevelopmentPct,drainedVsBeforePct,drainedVsDevelopmentPct");
var pressureRows = new List<(int size,double[] values)>();
var sizes = new List<(int size,double[] ratios,double bytes)>();
using var extras = stage=="Confirm" ? Csv("WarmAndWriters","mode,workload,input,beforeNs,packageNs,pct,bytes,overlapRounds,overlapPct") : null;
foreach (string mode in modes)
{
    var folder = Path.Combine(root,stage,mode);
    if (partial && !File.Exists(Path.Combine(folder,"stress.csv"))) continue;
    int rounds = stage == "Screen" ? 12 : 32;
    var cycles = Read("cycle", rounds);
    var cold = Read("grid", stage == "Screen" ? 12 : 48);
    var windows = Read("stress", stage == "Screen" ? 3 : 7);
    if (partial && windows.Count != cycles.Count / 15 * 4) continue;
    if(!partial && cycles.Count!=(stage=="Screen"?31:3)*15) throw new Exception("Missing subjects");
    foreach(var (n,id) in windows.Keys.Where(k=>k.Item2=="Package"))
    {
        var p = windows[(n,id)];
        var b = windows[(n,"Before")];
        var d = windows[(n,"Development")];
        pressureRows.Add((int.Parse(n),[Median(p.Select(x=>x[0])),Ratio(p,b,0),Ratio(p,d,0),Ratio(p,b,1),Ratio(p,d,1)]));
    }
    foreach(var (n,id) in cycles.Keys.Where(k=>k.Item2=="Package"))
    {
        var candidate = cycles[(n,id)];
        var ratios = (from reference in new[]{"Before","Development"} from i in new[]{0,1,2}
                      select n=="0" && i==1 ? double.NaN : Ratio(candidate, cycles[(n,reference)], i)).ToArray();
        sizes.Add((int.Parse(n),ratios,Median(candidate.Select(x=>x[3]))));
    }
    if(extras!=null)
    {
        foreach(string workload in new[]{"warm","writers"})
        {
            var measurements = Read(workload,32);
            double[] ratios = measurements.Keys.Where(k=>k.Item2=="Package").Select(key=>{
                var a = measurements[key];
                var b = measurements[(key.Item1,"Before")];
                var paired = a.Zip(b).Where(pair=>pair.First[1]>0 && pair.Second[1]>0).ToArray();
                string overlap = workload=="warm"?",":$"{paired.Length},{(paired.Length==0 ? "" : Pct(Median(paired.Select(p=>p.First[0]/p.Second[0]))))}";
                string bytes = workload=="warm" ? Median(a.Select(x=>x[1])).ToString("F2") : "";
                double ratio = Ratio(a,b,0);
                extras.WriteLine($"{mode},{workload},{key.Item1},{Median(b.Select(x=>x[0])):F3},{Median(a.Select(x=>x[0])):F3},{Pct(ratio)},{bytes},{overlap}");
                return ratio;
            }).ToArray();
            if(ratios.Length!=16)throw new Exception(workload);
            extras.WriteLine($"{mode},{workload},all,,,{Pct(Geo(ratios))},,,");
        }
    }
    foreach (string id in cycles.Keys.Select(k => k.Item2).Distinct())
    {
        var current = new List<(int n,double total,double track,double release)>();
        var loads = new List<(double live,double drain)>();
        var inputs = new List<(string name,double pct,double bytes)>();
        foreach (var (size,policy) in cycles.Keys.Where(k=>k.Item2==id))
        {
            var a = cycles[(size,id)];
            var b = cycles[(size,"Before")];
            double all = Ratio(a,b,0), track = size == "0" ? 1 : Ratio(a,b,1), release = Ratio(a,b,2);
            current.Add((int.Parse(size),all,track,release));
            lifetime.WriteLine($"{mode},{size},{id},{Medians(a)},{Pct(all)},{(size=="0" ? "" : Pct(track))},{Pct(release)}");
        }
        foreach (var (size,policy) in windows.Keys.Where(k=>k.Item2==id))
        {
            var a = windows[(size,id)];
            var b = windows[(size,"Before")];
            double live = Ratio(a,b,0), drain = Ratio(a,b,1);
            loads.Add((live,drain));
            stress.WriteLine($"{mode},{size},{id},{Medians(a)},{Pct(live)},{Pct(drain)}");
        }
        foreach (var (name,policy) in cold.Keys.Where(k=>k.Item2==id))
        {
            var a = cold[(name,id)];
            var b = cold[(name,"Before")];
            double ratio = Ratio(a,b,0);
            inputs.Add((name,ratio,Median(a.Select(v=>v[1]))));
            grid.WriteLine($"{mode},{name},{id},{Medians(a)},{Pct(ratio)}");
        }
        if(current.Count != 15 || loads.Count != 4 || inputs.Count != (id=="Development"?0:28)) throw new Exception($"{mode} {id}");
        var big = current.Single(v=>v.n==4096);
        rows.Add(new(mode,id,[
            Geo(current.Where(v=>v.n<=32).Select(v=>v.total)),
            Geo(current.Where(v=>v.n>=64).Select(v=>v.total)),
            big.track,big.release,big.total,Geo(current.Where(v=>v.n>=1024).Select(v=>v.release)),
            Geo(loads.Select(v=>v.live)),Geo(loads.Select(v=>v.drain)),
            Geo(inputs.Select(v=>v.pct)),Geo(inputs.Where(v=>v.name=="Discard_Plain").Select(v=>v.pct))
        ],inputs.Count==0 ? double.NaN : inputs.Average(v=>v.bytes)));
    }

    Dictionary<(string,string), double[][]> Read(string file,int expected)
    {
        var data = File.ReadLines(Path.Combine(folder,file+".csv")).Skip(1).Select(x=>x.Split(','));
        return data.GroupBy(x=>(x[0],x[1])).Where(g=>!partial || g.Count()==expected).ToDictionary(g=>g.Key,g=>{
            var samples = g.OrderBy(x=>int.Parse(x[2])).ToArray();
            if(!samples.Select(x=>int.Parse(x[2])).SequenceEqual(Enumerable.Range(0,expected))) throw new Exception(file+mode);
            return samples.Select(x=>x.Skip(3).Select(v=>v switch {"True"=>1d,"False"=>0d,_=>double.Parse(v)}).ToArray()).ToArray();
        });
    }
}
foreach(var group in sizes.GroupBy(x=>x.size))
{
    var means=Enumerable.Range(0,6).Select(i=>Pct(Geo(group.Select(v=>v.ratios[i])))).ToArray();
    comparison.WriteLine($"{group.Key},{string.Join(',',means[..3])},{Median(group.Select(x=>x.bytes)):F0},{string.Join(',',means[3..])}");
}
foreach(var group in pressureRows.GroupBy(x=>x.size))
{
    var v=Enumerable.Range(0,5).Select(i=>Geo(group.Select(x=>x.values[i]))).ToArray();
    pressure.WriteLine($"{group.Key},{v[0]:F3},{string.Join(',',v.Skip(1).Select(Pct))}");
}
foreach(var group in rows.GroupBy(x=>x.Policy))
{
    if(!partial && group.Count()!=6) throw new Exception(group.Key);
    var total = new Row("all",group.Key,Enumerable.Range(0,10).Select(i=>Geo(group.Select(r=>r.Values[i]))).ToArray(),group.Average(r=>r.Bytes));
    foreach(var row in group.Append(total))
        summary.WriteLine($"{row.Mode},{row.Policy},{string.Join(',',row.Values.Select(Pct))},{(double.IsNaN(row.Bytes)?"":row.Bytes.ToString("F2"))}");
}
if(!partial && rows.Count==0) throw new Exception("Empty");

StreamWriter Csv(string name,string header)
{
    var output=File.CreateText(Path.Combine(dest,name+".csv"));
    output.WriteLine(header);
    return output;
}
static string Pct(double v) => double.IsNaN(v) ? "" : ((v-1)*100).ToString("F3");
static double Geo(IEnumerable<double> values) => Math.Exp(values.Select(x=>Math.Log(x)).DefaultIfEmpty(double.NaN).Average());
static string Medians(double[][] xs)=>string.Join(',',Enumerable.Range(0,xs[0].Length).Select(i=>Median(xs.Select(x=>x[i])).ToString("F3")));
static double Ratio(double[][] a,double[][] b,int i) => Median(a.Zip(b,(x,y)=>x[i]/y[i]));
static double Median(IEnumerable<double> values)
{
    var x=values.Order().ToArray();
    return (x[(x.Length-1)/2]+x[x.Length/2])/2;
}
record Row(string Mode,string Policy,double[] Values,double Bytes);
