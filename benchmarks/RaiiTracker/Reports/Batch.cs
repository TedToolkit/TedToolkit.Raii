internal static class Batch
{
    private static readonly string[] Policies = ["Before","Single","BAll","B16","B32","B64","B128","CAll","C16","C32","C64","C128"];
    private static readonly string[] Direct = ["Before","Single","B32","C32"];
    private static HashSet<(string,int,string)> Expected(bool bdn)
    {
        var keys = new HashSet<(string,int,string)>();
        if (bdn)
        {
            foreach (int size in new[] { 8,32,256,4096 }) keys.Add(("Lifetime",size,"on"));
            foreach (int size in new[] { 32,4096 }) foreach (string name in new[] { "Independent","Shared" }) keys.Add((name,size,"on"));
        }
        else foreach (string flag in new[] { "on","off" })
        {
            foreach (int size in new[] { 1,2,3,4,8,16,31,32,33,64,128,256,4096 }) keys.Add(("Sync",size,flag));
            foreach (int size in new[] { 32,33,256,4096 }) foreach (string name in new[] { "Mixed","Async","Custom","Churn" }) keys.Add((name,size,flag));
            keys.Add(("Params",4,flag));
        }
        return keys;
    }

    internal static void Run(string root)
    {
        var results = new List<Row>();
        var checks = new List<Row>();
        int samples = 0;
        foreach (var tfm in Frameworks)
        foreach (var gc in Gcs)
        {
            var dir = $"{root}/{tfm}/{gc}";
            var env = File.ReadAllText(dir+"/Check.env");
            Require(env.StartsWith(".NET "+tfm[3..]+".") && env.Contains($"X64 {gc} heaps={(gc=="server"?4:1)}"),env);
            var log = File.ReadAllLines(dir+"/Check.log");
            var waits = Read(dir+"/Wait.csv").ToArray();
            foreach (string v in Policies.Skip(2))
            foreach (string flag in new[] { "True","False" })
            {
                Require(log.Contains($"{v} finalizer={flag} prefix=12/12 races=32/32 passed"), "Incomplete checks "+dir);
                var w = waits.Where(r=>r["policy"]==v && r["finalizer"]==flag).ToArray();
                CheckRounds(w,12,dir);
                Require(w.All(r=>r.Int("processed")==1), "Late acceptance");
                checks.Add(new Row { ["tfm"]=tfm,["gc"]=gc,["policy"]=v,["finalizer"]=flag,["prefix"]=w.Length.ToString(),["races"]="32",
                    ["releaseToJoinMedianUs"]=DecimalText(Median(w.Select(r=>r.Number("us")))),["releaseToJoinMaxUs"]=w.Max(r=>r.Number("us")).ToString() });
            }
            var suites = new List<string> { "Pairs","Bdn" };
            if (Directory.Exists(root+"/pinned")) suites.Add("Pinned");
            foreach (var suite in suites)
            {
                bool pinned = suite=="Pinned";
                var source = pinned ? $"{root}/pinned/{tfm}/{gc}/Repeat" : $"{dir}/{suite}";
                var info = File.ReadAllText(source+".env");
                Require(pinned ? info.StartsWith(env.Split("MVID=")[0]) : info==env, "Mismatched modules "+dir);
                var raw = Read(source+".csv").ToArray();
                samples += raw.Length;
                var groups = raw.GroupBy(r=>(r["scenario"],r.Int("size"),r["finalizer"])).ToArray();
                var expected = Expected(suite!="Pairs");
                if (pinned) expected.RemoveWhere(key=>key.Item2 is 8 or 256);
                Require(expected.SetEquals(groups.Select(g=>g.Key)), "Scenario mismatch "+dir);
                foreach (var group in groups)
                {
                    var (name,n,flag) = group.Key;
                    string[] policies = name=="Params" ? Direct : Policies;
                    Require(group.Count()==policies.Length*12, "Missing samples");
                    var times = new Dictionary<string,Row[]>();
                    foreach (var v in policies)
                    {
                        var series = group.Where(r=>r["policy"]==v).OrderBy(r=>r.Int("round")).ToArray();
                        CheckRounds(series,12,dir+v+group.Key);
                        times.Add(v,series);
                        Row row = new() { ["tfm"]=tfm,["gc"]=gc,["suite"]=suite,["case"]=name,["size"]=n.ToString(),["finalizer"]=flag,["policy"]=v };
                        Stats(row,"",series,false);
                        foreach (string reference in new[] { "Before","Single" })
                        {
                            double ratio = Median(series.Select(r=>r.Number("ns")))/Median(times.GetValueOrDefault(reference,series).Select(r=>r.Number("ns")));
                            row["vs"+reference] = v=="Before" && reference=="Single" ? "" : DecimalText(100*(ratio-1),3);
                        }
                        row["pairedVsBefore"] = suite=="Bdn" ? "" :
                            DecimalText(100*(Median(series.Zip(times["Before"], (x,y)=>x.Number("ns")/y.Number("ns")))-1),3);
                        results.Add(row);
                    }
                }
            }
        }
        Write(root+"/Batch.csv",results);
        Write(root+"/Checks.csv",checks);
        var table = new List<string> { "# Batch registration", "",
            "Median elapsed time change per item vs the pre-change Track loop. Negative is faster. Each runtime and tracker finalizer setting has equal weight. BDN uses the default enabled tracker finalizer. All is one lock per input span. Dashes indicate untested combinations.", "" };
        foreach (var gc in new[] { "combined","workstation","server" })
        {
            table.AddRange(["## "+gc,"",Line(["Suite","Case","Size",..Policies.Skip(1)]),"|---|---|"+string.Concat(Enumerable.Repeat("---:|",12))]);
            var groups = results.Where(r=>gc=="combined" || r["gc"]==gc).GroupBy(r=>(r["suite"],r["case"],r["size"]));
            foreach (var group in groups)
            {
                var (suite,name,n) = group.Key;
                List<string> cells = [suite,name,n];
                foreach (string v in Policies.Skip(1))
                {
                    var changes = group.Where(r=>r["policy"]==v).Select(r=>r.Number("vsBefore")).ToArray();
                    cells.Add(changes.Length>0 ? Signed(Median(changes))+"%" : "—");
                }
                table.Add(Line(cells));
            }
            table.Add("");
        }
        File.WriteAllLines(root+"/Batch.md",table);
        Console.WriteLine($"{samples} observations, {results.Count} medians, {checks.Count} validation records");
    }
}
