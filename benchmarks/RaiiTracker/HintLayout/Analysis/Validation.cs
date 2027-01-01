static class Validation
{
    public static void Report(string root,string[] modes,Func<string,string,StreamWriter> output,string reference="Prior")
    {
        using var file = output("Checks",$"mode,workload,input,id,metric,rounds,median,vs{reference}Pct,vsBeforePct");
        foreach(var mode in modes)
        foreach(var (test,cases,rounds) in new[]{("cycle",15,32),("stress",4,3),("grid",28,48),("writers",16,32)})
        {
            var path = Path.Combine(root,"Final",mode,test+".csv");
            var headings = File.ReadLines(path).First().Split(',');
            var rows = File.ReadLines(path).Skip(1).Select(s=>s.Split(',')).ToArray();
            var groups = rows.GroupBy(a=>(input:a[0],id:a[1])).ToDictionary(g=>g.Key,g=>g.OrderBy(a=>int.Parse(a[2])).ToArray());
            foreach(var id in rows.Select(a=>a[1]).Distinct())
                if(groups.Keys.Count(k=>k.id==id)!=cases) throw new InvalidDataException(path);
            foreach(var ((input,id),values) in groups.OrderBy(g=>g.Key))
            {
                if(!values.Select(a=>int.Parse(a[2])).SequenceEqual(Enumerable.Range(0,rounds)))
                    throw new InvalidDataException(path);
                for(int j=3;j<headings.Length;j++)
                {
                    double Parse(string[] row)=>row[j] switch {"True"=>1,"False"=>0,_=>double.Parse(row[j])};
                    string Ratio(string key)
                    {
                        if(!groups.TryGetValue((input,key),out var control) ||
                            headings[j] is not ("ns" or "track" or "dispose" or "drainedNs" or "bytes") ||
                            input=="0" && headings[j]=="track" || control.Any(a=>Parse(a)==0)) return "";
                        return (100*Median(values.Zip(control,(a,b)=>Parse(a)/Parse(b)))-100).ToString("F2");
                    }
                    double value = headings[j]=="overlap"?values.Sum(Parse):Median(values.Select(Parse));
                    file.WriteLine($"{mode},{test},{input},{id},{headings[j]},{rounds},{value:F3},{Ratio(reference)},{Ratio("Before")}");
                }
            }
        }
    }

    static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return (sorted[sorted.Length/2]+sorted[(sorted.Length-1)/2])/2;
    }
}
