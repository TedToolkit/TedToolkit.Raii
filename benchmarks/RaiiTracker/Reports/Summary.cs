internal static class Summary
{
    private static readonly Row Labels = new()
    {
        ["deferCycle"]="Defer cycle", ["fromCycle"]="From cycle", ["asyncTryCycle"]="Async Defer and TryTrack",
        ["leafTrack"]="Defer Track", ["leafDispose"]="Defer Dispose", ["cycle"]="Full cycle",
        ["track"]="Track", ["dispose"]="Dispose", ["parallel"]="Four threads", ["async"]="Async (completed)",
        ["share4"]="Shared by four trackers", ["retry"]="Retry per group", ["churn"]="Early disposal", ["fallback"]="Forced GC"
    };

    private static HashSet<(string, string, int)> Expected(string profile)
    {
        var result = new HashSet<(string, string, int)>();
        void Add(string cases, params int[] sizes)
        {
            foreach (var name in cases.Split(' '))
            foreach (var flag in new[] { "on", "off" })
            foreach (var n in sizes) result.Add((flag, name, n));
        }
        if (profile == "Factories") Add("deferCycle fromCycle asyncTryCycle cycle", 1,8,32,33,64,4096);
        else if (profile == "Parallel") Add("parallel", 32,33,4096);
        else if (profile == "Quick")
        {
            Add("cycle track dispose", 1,8,16,31,32,33,37,64);
            Add("parallel", 32,33);
        }
        else
        {
            Require(profile is "Full" or "Sync", profile);
            Add(profile == "Sync" ? "cycle track dispose leafTrack leafDispose" : "cycle track dispose",
                1,4,8,16,24,31,32,33,34,36,37,40,48,64,65,96,128,129,256,512,4096);
            Add("parallel", 32,33,36,37,64,65,128,4096);
            Add("async share4 retry", 32,33,37,65);
            Add("churn", 32);
            Add("fallback", 65);
        }
        return result;
    }

    internal static void Run(string root, string[] versions, string[] targets, string profile, string output)
    {
        Directory.CreateDirectory(output);
        var rows = new List<Row>();
        string candidate = versions[^1];
        var refs = versions[..^1];
        var table = new List<string> { "# RaiiTracker", "", "Median ns and managed bytes per item. Retry uses one group. Negative deltas mean lower time for the last variant.", "" };
        string[] columns = ["Case", "Size", ..versions.Select(v=>v+" ns"), ..refs.Select(v=>"vs "+v), ..versions.Select(v=>v+" B"), "Rounds"];
        int total = 0;
        foreach (var tfm in targets)
        foreach (var gc in Gcs)
        {
            string path = $"bench/{gc}/{tfm}";
            var raw = Read($"{root}/{path}/results.csv").ToArray();
            total += raw.Length;
            Require(raw.All(r => r["tfm"] == tfm && r["gc"] == gc && versions.Contains(r["version"])), path);
            var groups = raw.GroupBy(r => (r["mode"], r["scenario"], r.Int("size"))).ToArray();
            Require(Expected(profile).SetEquals(groups.Select(g => g.Key)), $"Unexpected matrix {path}");
            table.AddRange([$"## {tfm} · {gc} GC", "", $"[Samples]({path}/results.csv) · [Runtime]({path}/environment.log)", ""]);
            foreach (string flag in new[] { "on", "off" })
            {
                table.AddRange([$"### Tracker finalizer {flag}", "", Line(columns), "|---|" + string.Concat(Enumerable.Repeat("---:|", columns.Length-1))]);
                foreach (var group in groups.Where(g => g.Key.Item1 == flag))
                {
                    var (_, name, n) = group.Key;
                    int count = profile == "Parallel" ? 60 : name == "fallback" ? 6 : tfm == "net11.0" ? 24 : 12;
                    Row row = new() { ["tfm"]=tfm, ["gc"]=gc, ["mode"]=flag, ["case"]=name, ["size"]=n.ToString(), ["samples"]=count.ToString() };
                    var times = new Dictionary<string,double[]>();
                    foreach (var v in versions)
                    {
                        var series = group.Where(r => r["version"] == v).OrderBy(r => r.Int("round")).ToArray();
                        CheckRounds(series, count, $"{path}/{v}/{group.Key}");
                        Stats(row, v, series, true);
                        row[v+"Gen0"] = series.Sum(r => r.Int("gen0")).ToString();
                        times[v] = series.Select(r => r.Number("ns")).ToArray();
                    }
                    foreach (var v in refs)
                    {
                        double[] ratios = times[candidate].Zip(times[v], (x,y) => x/y).ToArray();
                        row["vs"+v] = DecimalText(100*(row.Number(candidate+"ns")/row.Number(v+"ns")-1),2);
                        row["pairedVs"+v] = DecimalText(100*(Median(ratios)-1),2);
                        row["winsVs"+v] = ratios.Count(x=>x<1).ToString();
                    }
                    rows.Add(row);
                    table.Add(Line([Labels[name], n.ToString(), ..versions.Select(v=>row.Number(v+"ns").ToString("F2")),
                        ..refs.Select(v=>Signed(row.Number("vs"+v),1)+"%"), ..versions.Select(v=>row.Number(v+"B").ToString("F2")), count.ToString()]));
                }
                table.Add("");
            }
        }
        Write($"{output}/Comparison.csv", rows);
        File.WriteAllText($"{output}/Tables.md", string.Join('\n', table));
        var overview = new List<string> { "# Changes by scenario", "", "Each configuration contributes one median. A negative delta means less time. The range includes every configuration. Agreement counts configurations in which the ratio of medians and the median of paired changes have the same sign.", "", "[Detailed tables and samples](Tables.md) · [CSV](Comparison.csv)", "" };
        foreach (var v in refs)
        {
            overview.AddRange([$"## {candidate} vs {v}", "", "| Case | Size | Faster | Median | Range | Paired median | Agreement | Δ B |", "|---|---:|---:|---:|---:|---:|---:|---:|"]);
            foreach (var group in rows.GroupBy(r => (r["case"],r["size"])))
            {
                var (name,size) = group.Key;
                var change = group.Select(r=>r.Number("vs"+v)).ToArray();
                var paired = group.Select(r=>r.Number("pairedVs"+v)).ToArray();
                int agree = change.Zip(paired).Count(x => Math.Sign(x.First)==Math.Sign(x.Second));
                var delta = group.Select(r=>r.Number(candidate+"B")-r.Number(v+"B"));
                overview.Add($"| {Labels[name]} | {size} | {change.Count(x=>x<0)}/{group.Count()} | {Signed(Median(change))}% | {Signed(change.Min())}% … {Signed(change.Max())}% | {Signed(Median(paired))}% | {agree}/{group.Count()} | {Signed(Median(delta))} |");
            }
            overview.Add("");
        }
        File.WriteAllText($"{output}/Overview.md", string.Join('\n',overview));
        Console.WriteLine($"{total} paired observations, {rows.Count} comparisons");
    }

    internal static void Test()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            foreach (var scenario in new[] { "valid","duplicate","missing round","missing size" })
            {
                foreach (var gc in Gcs)
                {
                    var path = root.CreateSubdirectory($"bench/{gc}/net11.0").FullName;
                    var rows = (from flag in new[] { "on","off" } from n in new[] { 32,33,4096 }
                        where scenario != "missing size" || n != 33
                        from i in Enumerable.Range(0,60)
                        from item in new[] { ("C",20),("D3",10),("Current",9) }
                        select $"net11.0,{gc},{flag},parallel,{n},{i},{item.Item1},{item.Item2},0,0").Reverse().ToList();
                    if (scenario == "duplicate") rows.Add(rows[0]);
                    if (scenario == "missing round") rows.RemoveAt(0);
                    File.WriteAllLines($"{path}/results.csv", ["tfm,gc,mode,scenario,size,round,version,ns,bytes,gen0", ..rows]);
                }
                try { Run(root.FullName, ["C","D3","Current"], ["net11.0"], "Parallel", root.FullName); }
                catch (InvalidDataException) when (scenario != "valid") { continue; }
                Require(scenario == "valid", "Should reject " + scenario);
                var results = Read($"{root.FullName}/Comparison.csv").ToArray();
                Require(results.Length == 12 && results.All(r => r.Number("vsC")==-55 && r.Number("vsD3")==-10 &&
                    r.Number("pairedVsD3")==-10 && r.Int("winsVsD3")==60), "Incorrect ratios");
            }
            Console.WriteLine("Summary checks passed");
        }
        finally { root.Delete(true); }
    }
}
