// Each ratio is computed inside one training process and input before aggregation.
// A positive number always means that the numerator took longer.
internal static class Effects
{
    internal static void Write(string path,List<Change> measurements)
    {
        var pairs=measurements.GroupBy(x=>(x.Run,x.Env,x.Mode,x.Train,x.Actual))
            .Select(g=>(g.Key, Times:g.ToDictionary(x=>x.Id,x=>x.Ns))).ToArray();
        using var file=File.CreateText(path);
        file.WriteLine("pass,mode,gc,actual,n,Bns,K1vsB,K3vsB,I41vsB,L0vsB,L1vsB,L2vsB,defaultAddShared,defaultAddSplit,splitDefault,splitForced");
        foreach(string gc in new[]{"both","workstation","server"})
        foreach(var group in pairs.Where(x=>gc=="both" || x.Key.Env.Contains("-"+gc+"-"))
            .GroupBy(x=>(x.Key.Run,x.Key.Mode,x.Key.Actual)))
        {
            var (run,mode,actual)=group.Key;
            int count=group.Count();
            if(count!=(gc=="both"?56:28))throw new InvalidDataException($"Missing pairs {mode} {gc} {actual}");
            double Measure(string id,string? reference=null)
            {
                var sorted=group.Select(x=>reference==null?x.Times[id]:100*(x.Times[id]/x.Times[reference]-1)).Order().ToArray();
                return (sorted[count/2-1]+sorted[count/2])/2;
            }
            var columns=new[]{Measure("B"),Measure("K1","B"),Measure("K3","B"),Measure("I41","B"),
                Measure("L0","B"),Measure("L1","B"),Measure("L2","B"),
                Measure("L0","K3"),Measure("L1","L2"),Measure("L1","L0"),Measure("L2","K3")};
            file.WriteLine($"{run},{mode},{gc},{actual},{count},"+string.Join(",",columns.Select(x=>x.ToString("F4"))));
        }
    }
}
