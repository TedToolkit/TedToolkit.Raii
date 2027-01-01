using System.Text.RegularExpressions;

// One sample per process and API. Copies belong to the same block, not independent votes.
internal static class DispatchReport
{
    static readonly string[] Modes = ["server-off","server-on","workstation-off","workstation-on"];
    static double Geo(IEnumerable<double> data) => Math.Exp(data.Average(x=>Math.Log(x)));
    static double Median(IEnumerable<double> data)
    {
        var a=data.Order().ToArray();
        return (a[(a.Length-1)/2]+a[a.Length/2])/2;
    }
    static string Pct(double ratio) => (100*ratio-100).ToString("F3");
    static string Key(string shape) => shape switch
    {
        "Plain"=>"plain", "FirstSync" or "FirstAsync"=>"first", "P16x32"=>"poly",
        "Tail31"=>"tail", "Reverse"=>"reverse", _=>"other"
    };
    static void Trace(string root,string dest)
    {
        using var methods=File.CreateText(Path.Combine(dest,"Tiers.csv"));
        using var sizes=File.CreateText(Path.Combine(dest,"Sizes.csv"));
        methods.WriteLine("mode,id,tier,method,bytes");
        sizes.WriteLine("mode,id,tier0Bytes,optimizedBytes,optimizedMethods,rangeBytes,stackOps");
        foreach(string mode in Modes)
        {
            var trace=File.ReadAllText(Path.Combine(root,"Trace",mode,"disasm.txt"));
            var matches=Regex.Matches(trace,@"(?ms)^; Assembly listing for method TedToolkit\.Raii\.(\w+?)Tracker([^\r\n]*) \((Tier0|Instrumented Tier0|Tier1|FullOpts)\)\r?\n((?:(?!; Assembly listing).)*?); Total bytes of code (\d+)");
            var groups=matches.GroupBy(x=>x.Groups[1].Value).Where(g=>g.Key!="Development").OrderBy(g=>g.Key).ToArray();
            if(groups.Length is not (39 or 12 or 8)) throw new InvalidDataException(mode+" subject count");
            foreach(var g in groups)
            {
                static int Size(Match m)=>int.Parse(m.Groups[5].Value);
                foreach(var m in g)
                    methods.WriteLine($"{mode},{g.Key},{m.Groups[3].Value},{m.Groups[2].Value.Split('(')[0]},{Size(m)}");
                var best=g.Where(x=>x.Groups[3].Value is "Tier1" or "FullOpts").DistinctBy(x=>x.Groups[2].Value).ToArray();
                var loop=best.Single(m=>m.Groups[2].Value.StartsWith(":OptimizedRange("));
                int stack=loop.Groups[4].Value.Split('\n').Count(l=>!l.TrimStart().StartsWith("lea ")&&(l.Contains("[rbp")||l.Contains("[rsp")));
                int initial=g.Where(m=>m.Groups[3].Value.EndsWith("Tier0")).Sum(Size);
                sizes.WriteLine($"{mode},{g.Key},{initial},{best.Sum(Size)},{best.Length},{Size(loop)},{stack}");
            }
        }
    }
    public static void Run(string root,string dest,string stage)
    {
        if(stage=="Trace"){Trace(root,dest);return;}
        string[] shapes=["plain","first","poly","tail","reverse","other"];
        var input=File.ReadLines(Path.Combine(dest,stage+".csv")).Skip(1)
            .Select(row=>row.Split(',')).Select(x=>(Block:int.Parse(x[0]),Mode:x[1],Position:int.Parse(x[2]),Id:x[3],Api:x[4],Shape:x[5],Ns:double.Parse(x[6]))).ToArray();
        int blocks=1+input.Max(x=>x.Block);
        var ids=input.Select(x=>x.Id).Distinct().Order().ToArray();
        if(input.Length!=blocks*4*33*ids.Length)throw new InvalidDataException(stage);
        using var file=File.CreateText(Path.Combine(dest,stage+"Rank.csv"));
        file.WriteLine($"mode,id,reference,{string.Join(',',shapes)},plainWins,blocks,plainMin,plainMax");
        foreach(var mode in Modes)
        {
            var times=new Dictionary<(int,string,string),double>();
            foreach(var launch in input.Where(x=>x.Mode==mode).GroupBy(x=>(x.Block,x.Id)))
            {
                if(launch.Select(x=>(x.Api,x.Shape)).Distinct().Count()!=33)throw new InvalidDataException(launch.Key.ToString());
                foreach(var group in launch.GroupBy(x=>Key(x.Shape)))
                    times.Add((launch.Key.Block,launch.Key.Id,group.Key),Geo(group.Select(x=>x.Ns)));
            }
            foreach(var id in ids)
            foreach(var reference in new[]{"Before","Mix48","SplitLocal","M4","L2","G5","Legacy"}.Intersect(ids))
            {
                if(id==reference)continue;
                double[] Ratios(string shape)=>Enumerable.Range(0,blocks).Select(i=>times[(i,id,shape)]/times[(i,reference,shape)]).ToArray();
                var plain=Ratios("plain");
                var data=shapes.Select(k=>Pct(Median(Ratios(k))));
                file.WriteLine($"{mode},{id},{reference},{string.Join(',',data)},{plain.Count(x=>x<1)},{blocks},{Pct(plain.Min())},{Pct(plain.Max())}");
            }
        }
    }
}
