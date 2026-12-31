using System.Security.Cryptography;
using System.Text.RegularExpressions;

internal static class Sync
{
    private static readonly string[] Versions = ["Current", "CasC", "D4"];
    private static readonly string[] Candidates = ["CasC", "D4"];
    private static string Id(string path) => Guid.Parse(Regex.Match(File.ReadAllText(path), @"MVID=([0-9a-f-]+)").Groups[1].Value).ToString();

    private static void Compare(Row row)
    {
        foreach (var v in Candidates) row[v+"pct"] = DecimalText(100 * (row.Number(v+"ns") / row.Number("Currentns") - 1), 3);
    }

    private static void Validate(string path, string tfm, string gc, string v, List<Row> checks)
    {
        var prefix = $"{path}/{v}-";
        if (!File.Exists(prefix+"Cross.log")) return;
        var tests = File.ReadAllText(prefix+"Cross.log");
        var count = Regex.Match(tests, @"succeeded:\s*(\d+)").Groups[1].Value;
        Require(int.Parse(count)>0 && tests.Contains("failed: 0") && tests.Contains("skipped: 0"), prefix);
        Require(Regex.Matches(File.ReadAllText(prefix+"Stress.log"), "500/500").Count == 3, prefix+"Stress");
        foreach (var suffix in new[] { "", "-x86" })
        {
            string layout = prefix+"Layout"+suffix+".log";
            bool x86 = suffix != "";
            if (x86 && !File.Exists(layout)) continue;
            string text = File.ReadAllText(layout);
            var sync = File.ReadAllText(prefix+"SyncChecks"+suffix+".log");
            Require(Regex.Matches(sync,"160/160").Count == 2 && text.Contains("API matched") && text.Contains("Primary reused") && text.Contains("cached tail=0"), layout);
            var fields = Regex.Match(text, @"tracker=(\d+) entries=(\d+) slot=(\d+)").Groups;
            var ctor = Regex.Match(text, @"ctor=(\d+)").Groups[1].Value;
            Require((fields[1].Value,fields[2].Value,fields[3].Value,ctor) ==
                (x86 ? ("24","16","4","40") : ("40","32","8","72")), layout);
            checks.Add(new Row { ["tfm"]=tfm, ["gc"]=gc, ["version"]=v, ["arch"]=x86?"x86":"x64",
                ["tracker"]=fields[1].Value, ["owner"]=fields[2].Value, ["slot"]=fields[3].Value,
                ["ctor"]=ctor, ["tests"]=x86?"":count, ["writerRounds"]="320", ["finalizerPerCase"]=x86?"":"500" });
        }
    }

    private static HashSet<(string,int,string)> Expected(string tfm)
    {
        HashSet<(string,int,string)> keys = [("MonitorLock",0,"na"), ("Spin",0,"na"), ("CompareExchange",0,"na")];
        if (tfm != "net8.0") keys.Add(("DedicatedLock",0,"na"));
        foreach (var flag in new[] { "True", "False" })
        {
            foreach (var name in new[] { "DeferCycle","AsyncTryCycle","CustomCycle","FromCycle" })
            foreach (int n in new[] { 1,8,32,33,64,4096 }) keys.Add((name,n,flag));
            foreach (var name in new[] { "Shared","Independent" })
            foreach (int n in new[] { 32,4096 }) keys.Add((name,n,flag));
        }
        return keys;
    }

    internal static void Run(string root, string[] frameworks, string output)
    {
        var rows = new List<Row>();
        var checks = new List<Row>();
        foreach (var tfm in frameworks)
        foreach (var gc in Gcs)
        {
            var path = $"{root}/bench/{gc}/{tfm}";
            var cases = new Dictionary<(string,int,string),Row>();
            foreach (var v in Versions)
            {
                string lib = $"{root}/{v}/{tfm}";
                Require(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(lib+".dll"))) ==
                    File.ReadAllText(lib+".sha256").Trim().ToUpperInvariant(), "Hash mismatch " + lib);
                var folder = $"{path}/{v}";
                var info = File.ReadAllText(folder+"/environment.log");
                var id = Id(folder+"/environment.log");
                bool server = gc=="server";
                Require(info.StartsWith(".NET "+tfm[3..]+".") && info.Contains($"ServerGC={server} Heaps={(server?4:1)}"), info);
                foreach (var env in new[] { path+"/environment.log", $"{root}/factories/bench/{gc}/{tfm}/environment.log" })
                    if (File.Exists(env)) Require(File.ReadAllText(env).Contains($"{v} {id} "), env);
                if (File.Exists($"{path}/{v}-SyncChecks.log")) Require(Id($"{path}/{v}-SyncChecks.log")==id, "Untested assembly");
                static (string,int,string) Key(Row r) => (r["scenario"],r.Int("size"),r["finalizer"]);
                var waits = Read(folder+"/monitor.csv").ToLookup(Key, r=>r.Number("contentions"));
                var groups = Read(folder+"/samples.csv").GroupBy(Key).ToArray();
                Require(Expected(tfm).SetEquals(groups.Select(g=>g.Key)), "Scenario mismatch " + folder);
                foreach (var group in groups)
                {
                    var (name,n,flag) = group.Key;
                    if (!cases.TryGetValue(group.Key, out var row))
                        cases[group.Key] = row = new Row { ["suite"]="BDN",["tfm"]=tfm,["gc"]=gc,["mode"]=flag,["case"]=name,["size"]=n.ToString(),["samples"]="12" };
                    var series = group.OrderBy(r=>r.Int("round")).ToArray();
                    CheckRounds(series,12,folder + name);
                    Stats(row,v,series,false);
                    var w = waits[group.Key].ToArray();
                    if (name is "Shared" or "Independent") Require(w.Length >= 12, folder+" monitor");
                    row[v+"monitor"] = w.Length==0 ? "" : w.Length%2==0 ? DecimalText(Median(w)) : Median(w).ToString();
                }
                Validate(path,tfm,gc,v,checks);
            }
            foreach (var row in cases.Values) { Compare(row); rows.Add(row); }
        }
        Write(output+"/Bdn.csv",rows);
        if (checks.Count>0) Write(output+"/Checks.csv",checks);
        foreach (var (suite,dir,total) in new[] { ("Paired","",254), ("Factories","/factories",48) })
        {
            string file = output+dir+"/Comparison.csv";
            if (!File.Exists(file)) continue;
            var extra = Read(file).ToList();
            Require(extra.Count == total*2*frameworks.Length, suite);
            foreach (var row in extra) { row["suite"]=suite; Compare(row); }
            Write($"{output}/{suite}.csv", extra);
            rows.AddRange(extra);
        }
        var table = new List<string>
        {
            "# Synchronization experiments", "",
            "Median of per-configuration time changes against Current. Negative means faster. Counts show how often each variant was faster. Each GC, runtime and finalizer combination has equal weight.", "",
            "| Suite | Scenario | Size | CasC | Wins | D4 | Wins |", "|---|---|---:|---:|---:|---:|---:|"
        };
        var groupsByCase = rows.Where(r=>r.Int("size")>0).GroupBy(r=>(r["suite"],r["case"],r.Int("size")))
            .OrderBy(g=>g.Key.Item1,StringComparer.Ordinal).ThenBy(g=>g.Key.Item2,StringComparer.Ordinal).ThenBy(g=>g.Key.Item3).ToArray();
        foreach (bool split in new[] { false,true })
        {
            if (split) table.AddRange(["", "## Workstation and Server GC", "",
                "Each GC column summarizes the four runtimes and both tracker finalizer settings. Numbers are percent changes in median elapsed time. See the CSV files for per-runtime quartiles.", "",
                "| Suite | Scenario | Size | WS CasC | WS D4 | Server CasC | Server D4 |", "|---|---|---:|---:|---:|---:|---:|"]);
            foreach (var group in groupsByCase)
            {
                var (suite,name,n) = group.Key;
                var cells = new List<string> { suite,name,n.ToString() };
                foreach (var gc in split ? Gcs : new[] { "" })
                foreach (var v in Candidates)
                {
                    var changes = group.Where(r=>!split || r["gc"]==gc).Select(r=>r.Number(v+"pct")).ToArray();
                    cells.Add(Signed(Median(changes))+"%");
                    if (!split) cells.Add($"{changes.Count(x=>x<0)}/{changes.Length}");
                }
                table.Add(Line(cells));
            }
        }
        File.WriteAllText(output+"/Sync.md",string.Join('\n',table)+"\n");
        Console.WriteLine($"{rows.Count} comparisons, {checks.Count} validation records");
    }

    internal static void Replay(string root, string expected)
    {
        var tmp = Directory.CreateTempSubdirectory();
        try
        {
            Summary.Run(root,Versions,Frameworks,"Sync",tmp.FullName);
            Summary.Run(root+"/factories",Versions,Frameworks,"Factories",tmp.FullName+"/factories");
            Run(root,Frameworks,tmp.FullName);
            Require(Read(tmp.FullName+"/Checks.csv").Count(r=>r["arch"]=="x64")==24,"Missing validation logs");
            foreach (var file in new[] { "Checks.csv","Paired.csv","Factories.csv","Bdn.csv","Sync.md" })
            {
                var actual = File.ReadAllLines(tmp.FullName+"/"+file);
                var saved = File.ReadAllLines(expected+"/"+file);
                Require(actual.Length==saved.Length,file+" length");
                for (int i=0;i<saved.Length;i++)
                    Require(actual[i]==saved[i], $"{file} line {i+1}\n{actual[i]}\n{saved[i]}");
            }
            Console.WriteLine("All five reports match the original run.");
        }
        finally { tmp.Delete(true); }
    }
}
