using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var (root, dest, stage) = (args[0], args[1], args[2]);
Directory.CreateDirectory(dest);
var modes = Directory.GetDirectories(Path.Combine(root,stage)).Select(Path.GetFileName).Order().Cast<string>().ToArray();
if (modes.Length!=6) throw new InvalidDataException("Expected six GC/runtime configurations");
StreamWriter Output(string name, string columns)
{
    var file = File.CreateText(Path.Combine(dest, stage + name + ".csv"));
    file.WriteLine(columns);
    return file;
}

double Median(IEnumerable<double> data)
{
    var a = data.Order().ToArray();
    return (a[a.Length/2]+a[(a.Length-1)/2])/2;
}

var cells = new List<Cell>();
using var detail = Output("Cases","mode,shape,path,id,rounds,medianNs,medianBytes,vsPriorPct,vsBeforePct");
foreach (var mode in modes)
{
    var grid = File.ReadLines(Path.Combine(root,stage,mode,"matrix.csv")).Skip(1)
        .Select(s=>s.Split(',')).GroupBy(a=>(shape:a[0],path:a[1]));
    if (grid.Count()!=32) throw new InvalidDataException(mode);
    foreach (var group in grid)
    {
        var lookup = group.ToDictionary(a=>(a[2],a[3]),a=>double.Parse(a[4]));
        if(stage=="Screen" && group.Select(a=>a[2]).Distinct().Count()!=31) throw new InvalidDataException(mode);
        foreach (var id in group.GroupBy(a=>a[2]).OrderBy(x=>x.Key))
        {
            if(id.Count()!=(stage=="Screen"?12:32)) throw new InvalidDataException(mode+id.Key);
            double Ratio(string key) => Median(id.Select(a=>double.Parse(a[4])/lookup[(key,a[3])]));
            var c = new Cell(mode,group.Key.shape,group.Key.path,id.Key,Ratio("Prior"),Ratio("Before"));
            cells.Add(c);
            detail.WriteLine($"{mode},{c.Shape},{c.Path},{c.Id},{id.Count()},{Median(id.Select(a=>double.Parse(a[4]))):F2},{Median(id.Select(a=>double.Parse(a[5]))):F2},{100*c.Prior-100:F2},{100*c.Before-100:F2}");
        }
    }
}
using var summary = Output("Summary","mode,id,coldPrior,warmPrior,plainWarmPrior,polyWarmPrior,coldBefore,warmBefore,plainWarmBefore,worstWarmPrior");
foreach(var mode in modes.Concat(["on","off","native","all"]))
foreach(var id in cells.Where(c=>mode=="all"||c.Mode==mode||c.Mode.EndsWith("-"+mode)).GroupBy(c=>c.Id).OrderBy(g=>g.Key))
{
    double Score(string path,string? shape=null,bool before=false)
        => 100*Math.Exp(id.Where(c=>c.Path==path&&(shape==null||c.Shape==shape)).Average(c=>Math.Log(before?c.Before:c.Prior)))-100;
    summary.WriteLine($"{mode},{id.Key},{Score("cold"):F2},{Score("warm"):F2},{Score("warm","Plain"):F2},{Score("warm","P16x32"):F2},{Score("cold",before:true):F2},{Score("warm",before:true):F2},{Score("warm","Plain",true):F2},{id.Where(c=>c.Path=="warm").Max(c=>c.Prior)*100-100:F2}");
}
if(stage=="Final")
{
    Code.Report(root,modes,Output);
    Validation.Report(root,modes,Output);
}

record Cell(string Mode,string Shape,string Path,string Id,double Prior,double Before);
