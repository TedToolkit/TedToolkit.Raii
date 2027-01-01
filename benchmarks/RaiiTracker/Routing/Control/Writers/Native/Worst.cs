using System.Diagnostics;
using TedToolkit.Raii;

// Time all discovered witnesses on all policies, including witnesses for other policies.
// The single-threaded run follows the same four-writer training for every process.
internal static class Worst
{
    internal static void Run(string file,string path,Policy[] policies)
    {
        var words=File.ReadLines(file).Skip(1).Select(x=>x.Split(','))
            .SelectMany(x=>new[]{x[4],x[6]}).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        using var output=File.CreateText(path);
        output.WriteLine("word,policy,round,ns");
        var sample=new Data("Array",32);
        var calls=policies.Select(sample.Select).ToArray();
        foreach(var word in words)
        {
            for(int round=-2;round<21;round++)
            for(int j=0;j<policies.Length;j++)
            {
                int k=((j+5*round)%policies.Length+policies.Length)%policies.Length;
                var id=policies[k];
                long ticks=0;
                const int reps=24;
                for(int i=0;i<reps;i++)
                {
                    var owner=Calls.Owner(id,true);
                    Sequences.Fill(sample.Items,word);
                    long start=Stopwatch.GetTimestamp();
                    calls[k](owner,sample);
                    ticks+=Stopwatch.GetTimestamp()-start;
                    owner.DisposeAsync().GetAwaiter().GetResult();
                    sample.Verify();
                }
                if(round>=0)output.WriteLine($"{word},{id},{round},{ticks*1e9/Stopwatch.Frequency/reps:F4}");
            }
        }
    }
}

