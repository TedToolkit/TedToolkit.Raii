using System.Diagnostics;
using System.Runtime.CompilerServices;

internal static class Diagnostics
{
    // Exactly one policy per memory process. The code-size process exercises
    // all policies including growth and compaction, without timing them.
    private static readonly Pattern[] Cases =
    [
        new("State","Random1",16), new("Plain","All",32),
        new("From","None",0), new("Custom","None",0),
        new("Custom","Even",48,96)
    ];

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(Policy policy, int count)
    {
        foreach(var input in Cases)
        {
            var data = new Data(input.Shape,input.N);
            var call = data.Select(policy);
            var mask = input.Schedule();
            for(int i=0;i<count;i++)
            {
                var owner = Calls.Owner(policy,true);
                data.Fill(input,mask,false);
                call(owner,data);
                owner.DisposeAsync().GetAwaiter().GetResult();
                data.Verify();
            }
        }
    }

    internal static void Exercise()
    {
        for(int pass=0;pass<5;pass++)
        {
            foreach(var policy in Enum.GetValues<Policy>())
                if(policy!=Policy.C) Run(policy,160);
            Thread.Sleep(150);
        }
        Thread.Sleep(500);
    }

    private static (long W,long P,long H) Sample(Process self)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        self.Refresh();
        return (self.WorkingSet64,self.PrivateMemorySize64,GC.GetTotalMemory(false));
    }

    internal static void Measure(string dir)
    {
        var policy = Enum.Parse<Policy>(Environment.GetEnvironmentVariable("RAII_POLICY")!);
        using var self = Process.GetCurrentProcess();
        _ = Sample(self);
        var before = Sample(self);
        Run(policy,96);
        Thread.Sleep(85);
        Run(policy,256);
        Thread.Sleep(110);
        var warm = Sample(self);
        Run(policy,256);
        Thread.Sleep(80);
        var final = Sample(self);
        File.WriteAllText(Path.Combine(dir,"resident.csv"),
            $"{policy},{before.W},{warm.W},{final.W},{final.P},{final.H}");
    }
}
