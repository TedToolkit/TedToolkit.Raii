using System.Security.Cryptography;

internal static class Overloads
{
    private static readonly string[] Full = ["Single", "B", "C", "D3", "D4"];
    private static readonly string[] Direct = ["Sync", "Async", "Mixed"];
    private static readonly int[] Arities = [1, 2, 3, 4, 8, 16, 32];

    private static string[] Policies(string shape) =>
        Direct.Contains(shape) ? Full : shape == "Interface" ? ["B", "D4"] : ["B", "D3", "D4"];

    private static string Change(double a, double b) => DecimalText(100 * (a / b - 1), 4);

    internal static void Run(string root)
    {
        var rows = new List<Row>();
        var checks = new List<Row>();
        int total = 0;
        foreach (var tfm in Frameworks)
        {
            var hashes = File.ReadAllLines($"{root}/{tfm}.sha256");
            var paths = new[] { "Overloads", "Variants" };
            Require(hashes.SequenceEqual(paths.Select(name =>
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes($"{root}/bin/{tfm}/{name}.dll"))))), "Changed assembly " + tfm);
            foreach (var gc in Gcs)
            {
                string dir = $"{root}/{tfm}/{gc}";
                var env = File.ReadAllText(dir + "/Check.env");
                Require(env.StartsWith(".NET " + tfm[3..] + ".") && env.Contains($"X64 {gc} heaps={(gc=="server"?4:1)}"), env);
                var il = Read(dir + "/Bindings.csv").ToDictionary(r => r["caller"]);
                Require(il.Count == 133 && il.Values.All(r => r.Int("newarr") == 0), "Unexpected IL " + dir);
                var log = File.ReadAllLines(dir + "/Check.log");
                var waits = Read(dir + "/Wait.csv").ToArray();
                foreach (var strategy in new[] { "D3", "D4" })
                foreach (var entries in new[] { "False", "True" })
                foreach (var flag in new[] { "False", "True" })
                {
                    Require(log.Contains($"{strategy}Tracker tracker=40 owner=32 entry=8"), "Size " + dir);
                    Require(log.Contains($"{strategy} entries={entries} finalizer={flag} prefix=12/12 races=32/32 passed"), "Race " + dir);
                    var w = waits.Where(r => r["policy"] == strategy && r["entries"] == entries && r["finalizer"] == flag).ToArray();
                    CheckRounds(w, 12, dir);
                    Require(w.All(r=>r.Int("processed")==1), "Unexpected prefix " + dir);
                    checks.Add(new Row { ["tfm"]=tfm, ["gc"]=gc, ["strategy"]=strategy, ["entries"]=entries,
                        ["finalizer"]=flag, ["prefix"]=w.Length.ToString(), ["races"]="32" });
                }
                foreach (var suite in new[] { "Pairs", "Bdn" })
                {
                    bool paired = suite == "Pairs";
                    Require(File.ReadAllText($"{dir}/{suite}.env")==env, "Untested assembly " + dir);
                    var raw = Read($"{dir}/{suite}.csv").ToArray();
                    total += raw.Length;
                    var groups = raw.ToLookup(r => (r["shape"],r.Int("arity"),r["finalizer"]));
                    int used = 0;
                    string[] shapes = paired ? [..Direct,"Array","Span","Collection","Interface","Try"] : Direct;
                    foreach (var name in shapes)
                    foreach (int n in Direct.Contains(name) ? Arities : new int[] { 4,32 })
                    foreach (var flag in paired ? new[] { "True", "False" } : new[] { "True" })
                    {
                        var group = groups[(name,n,flag)];
                        int count = paired ? name=="Interface" ? 16 : 15 : 12;
                        var samples = Policies(name).ToDictionary(v=>v, v=>group.Where(r=>r["policy"]==v).OrderBy(r=>r.Int("round")).ToArray());
                        var medians = new Dictionary<string,double>();
                        foreach (var (v, series) in samples)
                        {
                            CheckRounds(series,count,$"{dir}/{suite}/{name}/{n}/{flag}/{v}");
                            medians[v] = Median(series.Select(r=>r.Number("ns")));
                            used += series.Length;
                        }
                        foreach (var (v, series) in samples)
                        {
                            var binding = il[$"{name}{n}_{v}"];
                            Row row = new() { ["tfm"]=tfm, ["gc"]=gc, ["suite"]=suite, ["shape"]=name, ["arity"]=n.ToString(),
                                ["finalizer"]=flag, ["policy"]=v, ["route"]=binding["route"], ["rounds"]=count.ToString() };
                            Stats(row, "", series, false);
                            row["vsB"] = Change(medians[v],medians["B"]);
                            row["vsSingle"] = medians.TryGetValue("Single",out double single) ? Change(medians[v],single) : "";
                            row["vsD4"] = Change(medians[v],medians["D4"]);
                            row["pairedVsB"] = paired ? Change(Median(series.Zip(samples["B"],(x,y)=>x.Number("ns")/y.Number("ns"))),1) : "";
                            row["ilBytes"] = binding["ilBytes"];
                            row["conversions"] = binding["conversions"];
                            rows.Add(row);
                        }
                    }
                    Require(used == raw.Length, "Unexpected observations " + dir);
                }
            }
        }
        Write(root + "/Direct.csv", rows);
        Write(root + "/Checks.csv", checks);
        var table = new List<string>
        {
            "# Direct argument results", "",
            "Elapsed time change per item relative to B32. Negative means faster. Each runtime, GC and measured finalizer setting has equal weight. Single uses explicit Track calls. C is the explicit typed wrapper control. Wins count configurations with a lower median than B. The last columns compare each prototype against Single.", "",
            "Pairs isolates registration including argument materialization. Bdn includes guard creation, registration and disposal. An em dash means no equivalent control.", ""
        };
        foreach (var gc in new[] { "combined", "workstation", "server" })
        {
            table.AddRange(["## " + gc,"","| Suite | Input | Count | Single | C | D3 | Wins | D4 | Wins | D3 vs Single | D4 vs Single |",
                "|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|"]);
            foreach (var group in rows.Where(r=>gc=="combined" || r["gc"]==gc).GroupBy(r=>(r["suite"],r["shape"],r["arity"])))
            {
                var (suite,shape,n) = group.Key;
                string Value(string v, string column = "vsB")
                {
                    var changes = group.Where(r=>r["policy"]==v && r[column]!="").Select(r=>r.Number(column)).ToArray();
                    return changes.Length>0 ? Signed(Median(changes))+"%" : "—";
                }
                string Wins(string v)
                {
                    var changes = group.Where(r=>r["policy"]==v).ToArray();
                    return changes.Length>0 ? $"{changes.Count(r=>r.Number("vsB")<0)}/{changes.Length}" : "—";
                }
                table.Add(Line([suite,shape,n,Value("Single"),Value("C"),Value("D3"),Wins("D3"),Value("D4"),Wins("D4"),
                    Value("D3","vsSingle"),Value("D4","vsSingle")]));
            }
            table.Add("");
        }
        File.WriteAllLines(root + "/Direct.md",table);
        Console.WriteLine($"{total} observations, {rows.Count} medians, {checks.Count} check records");
    }
}
