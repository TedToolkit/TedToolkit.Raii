using System.Globalization;
using System.Text.RegularExpressions;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length < 2) throw new ArgumentException("Expected run directory and output directory");
string root = args[0], output = Directory.CreateDirectory(args[1]).FullName;
bool screening = args.Contains("--screen");
string[] ids = Read(Path.Combine(root, "net11.0/workstation/on/blend/Transitions.csv"))
    .Select(x => x[0]).Distinct().ToArray();
var scores = new List<Score>();
var widths = new Regex(@"^P(1|2|4|8|16|32)x(4|8|16|32)$");
var periodic = new Regex(@"^(Period|Rotate|Async|LateAsync|Mix|LateMix|Defer|LateDefer)\d+$");
string[] modes = ["off", "on", "native"];
string[] collectors = ["workstation", "server"];
foreach (string gc in collectors)
foreach (string mode in modes)
{
    var dir = Path.Combine(root, "net11.0", gc, mode, "blend");
    if (screening && !File.Exists(Path.Combine(dir, "pairs.ok"))) continue;
    Add(dir, gc, mode, "pairs");
    if (screening) continue;
    Add(dir, gc, mode, "writers");
    if (mode != "native") Add(dir, gc, mode, "bench");
}
if (scores.Count == 0) throw new InvalidDataException("No completed runs");

using var summary = File.CreateText(Path.Combine(output, "Direct.csv"));
using var depth = File.CreateText(Path.Combine(output, "Depth.csv"));
summary.WriteLine("reference,gc,mode,policy,all171,x4plus,x2,plain,deep,periodic,ABCCCC,ABThenPair,from,state,four,bdn,bdnWide");
depth.WriteLine("reference,gc,mode,policy,depth,width,ns,deltaNs,pct,forward,reverse");
foreach (string reference in new[] { "B", "Duo" })
foreach (string gc in collectors.Append("all"))
foreach (string mode in modes.Concat(["jit", "all"]))
{
    var subset = scores.Where(x => x.Reference == reference && (gc == "all" || gc == x.Gc)
        && (mode == "all" || (mode == "jit" ? x.Mode != "native" : mode == x.Mode)));
    foreach (var group in subset.GroupBy(x => x.Policy))
    {
        string prefix = $"{reference},{gc},{mode},{group.Key}";
        string Mean(Func<string, bool> match, string suite = "pairs")
        {
            var rows = group.Where(x => x.Suite == suite && match(x.Input)).ToArray();
            return rows.Length == 0 ? "" : Pct(rows.Select(x => x.Ratio));
        }
        string[] columns = [
            Mean(_ => true), Mean(widths.IsMatch), Mean(s => s.EndsWith("x2")),
            Mean(s => s == "Plain"), Mean(s => s is "DeepPair" or "DeepAsync" or "P16x1"),
            Mean(periodic.IsMatch), Mean(s => s == "ABCCCC"), Mean(s => s == "ABThenPair"),
            Mean(s => s == "From"), Mean(s => s == "State"), Mean(_ => true, "writers"),
            Mean(_ => true, "bench"), Mean(widths.IsMatch, "bench")
        ];
        summary.WriteLine(prefix + "," + string.Join(',', columns));
        if (gc == "all" || mode is "all" or "jit") continue;
        var wide = group.Where(x => x.Suite == "pairs" && widths.IsMatch(x.Input)).ToArray();
        if (wide.Length != 24) throw new InvalidDataException(prefix);
        foreach (var item in wide)
        {
            var m = widths.Match(item.Input);
            depth.WriteLine($"{prefix},{m.Groups[1]},{m.Groups[2]},{item.Ns:F3},{item.Delta:F3}," +
                $"{Pct([item.Ratio])},{Pct([item.Forward])},{Pct([item.Reverse])}");
        }
    }
}

// Medians of paired ratios do not compose. Pair each candidate with both
// controls directly, preserving pass and round. BDN iterations are independent.
void Add(string dir, string gc, string mode, string suite)
{
    if (!File.Exists(Path.Combine(dir, suite + ".ok"))) throw new InvalidDataException(dir + suite);
    var samples = suite == "pairs" ? Read(dir + "/pairs0.csv").Concat(Read(dir + "/pairs1.csv"))
        : Read(Path.Combine(dir, suite + ".csv"));
    var groups = samples.GroupBy(x => x[0]).ToArray();
    if (groups.Length != (suite == "pairs" ? 171 : suite == "writers" ? 20 : 28))
        throw new InvalidDataException(dir + suite);
    foreach (var group in groups)
    {
        var rows = group.ToLookup(x => x[1]);
        if (rows.Count != ids.Length) throw new InvalidDataException(group.Key);
        var times = ids.ToDictionary(id => id, id => rows[id].Select(x => double.Parse(x[3])).ToArray());
        var rounds = rows["B"].Select(x => x[2]).ToArray();
        foreach (var id in ids)
        {
            var ns = times[id];
            if (ns.Length != (suite == "bench" ? 12 : 32) || ns.Any(x => !(x > 0)) ||
                !rows[id].Select(x => x[2]).SequenceEqual(rounds)) throw new InvalidDataException(id);
            foreach (string reference in new[] { "B", "Duo" })
            {
                var control = times[reference];
                var ratios = ns.Zip(control, (a, b) => a / b).ToArray();
                double r = suite == "bench" ? Median(ns) / Median(control) : Median(ratios);
                var change = Median(ns.Zip(control, (a, b) => a - b).ToArray());
                scores.Add(new(reference, gc, mode, id, suite, group.Key.Split('_').Last(), Median(ns), change, r,
                    suite == "pairs" ? Median(ratios[..16]) : r, suite == "pairs" ? Median(ratios[16..]) : r));
            }
        }
    }
}
static IEnumerable<string[]> Read(string file) => File.ReadLines(file).Skip(1).Select(s => s.Split(','));
static string Pct(IEnumerable<double> ratios) => (100 * (Math.Exp(ratios.Average(x => Math.Log(x))) - 1)).ToString("F3");
static double Median(double[] xs)
{
    var a = xs.Order().ToArray();
    return (a[(a.Length - 1) / 2] + a[a.Length / 2]) / 2;
}
record Score(string Reference, string Gc, string Mode, string Policy, string Suite, string Input,
    double Ns, double Delta, double Ratio, double Forward, double Reverse);
