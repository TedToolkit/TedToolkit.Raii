global using Row = System.Collections.Generic.Dictionary<string, string>;
global using static Data;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
switch (args)
{
    case ["summary", var root, var names, var targets, var profile]:
        Summary.Run(root, names.Split(','), targets.Split(','), profile, root);
        break;
    case ["analyze", var root, var targets]:
        Sync.Run(root, targets.Split(','), root);
        break;
    case ["replay", var root, var expected]:
        Sync.Replay(root, expected);
        break;
    case ["fallback", var root]:
        Fallback.Run(root,false);
        break;
    case ["fallback-jit", var root]:
        Fallback.Run(root,true);
        break;
    case ["validation", var root]:
        Validation.Run(root,false);
        break;
    case ["registration", var root]:
        Validation.Run(root,true);
        break;
    case ["overloads", var root]:
        Overloads.Run(root);
        break;
    case ["batch", var root]:
        Batch.Run(root);
        break;
    case ["test"]:
        Summary.Test();
        break;
    default:
        throw new ArgumentException("Use summary <run> <versions> <frameworks> <profile>, analyze <run> <frameworks>, replay <run> <reports>, batch <run>, overloads <run>, validation <run>, registration <run>, fallback <run>, fallback-jit <run>, or test.");
}

internal static class Data
{
    internal static readonly string[] Gcs = ["workstation", "server"];
    internal static readonly string[] Frameworks = ["net11.0", "net10.0", "net9.0", "net8.0"];
    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    // All benchmark inputs are invariant, unquoted numeric values and identifiers.
    internal static IEnumerable<Row> Read(string path)
    {
        using var file = File.OpenText(path);
        var keys = file.ReadLine()!.Split(',');
        while (file.ReadLine() is { } line)
        {
            var fields = line.Split(',');
            Require(fields.Length == keys.Length && !line.Contains('"'), $"Invalid row in {path}: {line}");
            yield return keys.Zip(fields).ToDictionary();
        }
    }

    internal static void Write(string path, List<Row> rows)
    {
        using var file = File.CreateText(path);
        file.WriteLine(string.Join(',', rows[0].Keys));
        foreach (var row in rows)
        {
            Require(row.Keys.SequenceEqual(rows[0].Keys), "CSV columns differ");
            file.WriteLine(string.Join(',', row.Values));
        }
    }

    internal static double Number(this Row row, string key) => double.Parse(row[key]);
    internal static int Int(this Row row, string key) => int.Parse(row[key]);
    internal static string DecimalText(double value, int digits = 4)
    {
        // Round from the exact floating point value, including half-way cases in old reports.
        var text = value.ToString("F" + digits).TrimEnd('0');
        return text.EndsWith('.') ? text + "0" : text;
    }

    internal static string Signed(double value, int digits = 2) =>
        (double.IsNegative(value) ? "" : "+") + value.ToString("F" + digits);

    internal static double Median(IEnumerable<double> values)
    {
        var a = values.Order().ToArray();
        int i = a.Length / 2;
        return a.Length % 2 == 0 ? (a[i - 1] + a[i]) / 2 : a[i];
    }

    internal static void Stats(Row row, string prefix, IEnumerable<Row> samples, bool paired)
    {
        var a = samples.Select(r => r.Number("ns")).Order().ToArray();
        var bytes = samples.Select(r => r.Number("bytes")).ToArray();
        Require(a.All(x => x > 0 && double.IsFinite(x)) && bytes.All(x => x >= 0 && double.IsFinite(x)), "Invalid sample");
        string Quartile(int q)
        {
            var (i, rem) = Math.DivRem((a.Length - 1) * q, 4);
            return DecimalText((a[i] * (4 - rem) + a[i + 1] * rem) / 4);
        }
        row[prefix + "ns"] = DecimalText(Median(a));
        if (paired) row[prefix + "B"] = DecimalText(Median(bytes));
        row[prefix + "p25"] = Quartile(1);
        row[prefix + "p75"] = Quartile(3);
        if (!paired) row[prefix + "B"] = DecimalText(Median(bytes), 5);
    }

    internal static string Line(IEnumerable<string> values) => "| " + string.Join(" | ", values) + " |";
    internal static void CheckRounds(Row[] samples, int count, string label) =>
        Require(samples.Select(r => r.Int("round")).SequenceEqual(Enumerable.Range(0, count)), "Invalid rounds " + label);
}
