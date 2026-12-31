using System.Text.RegularExpressions;

internal static class VersionControl
{
    // This is a separate simultaneous comparison. Never splice the corrected
    // measurements into the timing matrix from the first assembly.
    public static void Analyze()
    {
        string[] ids=["B","P3","U1","U2","U1R","U2R","X1","Y7"];
        using var output=File.CreateText("Preflight.csv");
        output.WriteLine("framework,gc,mode,order,input,policy,ns,percent,bytesPerBatch,aotTrackerBytes");
        var cells=new List<(string Mode,string Id,string Input,double Ratio)>();
        foreach(string tfm in new[]{"net8.0","net9.0","net10.0","net11.0"})
        foreach(string gc in new[]{"workstation","server"})
        foreach(string mode in new[]{"on","off","native"})
        {
            string root=$"control/{tfm}/{gc}/{mode}"+(mode=="native"?"":"/blend");
            if(!File.ReadAllText($"{root}/Check.log").Contains("Getter and depth checks passed=8"))
                throw new InvalidDataException(root);
            var sizes=new Dictionary<string,int>();
            if(mode=="native")
            {
                foreach(string line in File.ReadLines($"{root}/Native.map.xml"))
                {
                    var hit=Regex.Match(line,"<MethodCode Name=\"Variants_TedToolkit_Raii_(\\w+?)Tracker_[^\"]+\" Length=\"(\\d+)\"");
                    if(!hit.Success||line.Contains("TrackEntries"))continue;
                    string name=hit.Groups[1].Value;
                    if(name=="Raii")name="B";
                    sizes[name]=sizes.GetValueOrDefault(name)+int.Parse(hit.Groups[2].Value);
                }
                if(ids.Any(id=>!sizes.ContainsKey(id)))throw new InvalidDataException(root);
            }
            foreach(string pass in new[]{"Forward","Reverse"})
            {
                var rows=File.ReadLines($"{root}/{pass}.csv").Skip(1).Select(line=>line.Split(','))
                    .GroupBy(x=>(x[0],x[1])).ToDictionary(x=>x.Key,x=>x.ToArray());
                if(rows.Count!=68*ids.Length)throw new InvalidDataException(root);
                foreach(var ((input,id),set) in rows)
                {
                    if(!ids.Contains(id)||!set.Select(r=>int.Parse(r[2])).SequenceEqual(Enumerable.Range(0,32)))
                        throw new InvalidDataException(root+id);
                    var baseline=rows[(input,"B")];
                    double ratio=Median(set.Select((r,i)=>double.Parse(r[3])/double.Parse(baseline[i][3])));
                    double ns=Median(set.Select(r=>double.Parse(r[3])));
                    double bytes=Median(set.Select(r=>double.Parse(r[4])/20));
                    string size=mode=="native"?sizes[id].ToString():"";
                    cells.Add((mode,id,input,ratio));
                    output.WriteLine($"{tfm},{gc},{mode},{pass},{input},{id},{ns:F3},{100*(ratio-1):F3},{bytes:F2},{size}");
                }
            }
        }
        using var summary=File.CreateText("PreflightSummary.csv");
        summary.WriteLine("mode,policy,plain,depth16,poly,overall,worst,input");
        foreach(string mode in new[]{"all","on","off","native"})
        foreach(string id in ids)
        {
            var byInput=cells.Where(x=>x.Id==id&&(mode=="all"||x.Mode==mode)).GroupBy(x=>x.Input)
                .ToDictionary(g=>g.Key,g=>Median(g.Select(x=>x.Ratio)));
            double Avg(Func<string,bool> take)=>100*(Math.Exp(byInput.Where(x=>take(x.Key)).Average(x=>Math.Log(x.Value)))-1);
            var worst=byInput.MaxBy(x=>x.Value);
            double depth=Avg(x=>x is "Sync16" or "Async16" or "Mixed16");
            double poly=Avg(x=>x.StartsWith("Poly")&&x!="Poly1");
            summary.WriteLine($"{mode},{id},{100*(byInput["Plain"]-1):F3},{depth:F3},{poly:F3},{Avg(_=>true):F3},{100*(worst.Value-1):F3},{worst.Key}");
        }
    }
    private static double Median(IEnumerable<double> input)
    {
        double[] a=input.Order().ToArray();
        return (a[a.Length/2]+a[(a.Length-1)/2])/2;
    }
}

