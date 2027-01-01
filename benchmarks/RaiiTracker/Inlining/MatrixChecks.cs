using TedToolkit.Raii;
using System.Numerics;

internal static class MatrixChecks
{
    internal static void Run()
    {
        // Exhaustively verify the optimizer against all 4,096 short schedules.
        foreach(var rule in Route.DistinctRules())
        {
            var best=rule.Worst(12);
            for(uint mask=0;mask<4096;mask++)
            {
                var bits=Enumerable.Range(0,12).Select(i=>(mask&(1u<<i))!=0).ToArray();
                var exact=best[BitOperations.PopCount(mask)];
                int score=rule.Count(bits).Fast;
                if(score<exact.Fast || (mask==exact.Mask && score!=exact.Fast))
                    throw new Exception($"Invalid optimizer {rule.Id}");
            }
        }
        var matrix=Schedules.Extra().Concat(Shift.Targets.Select(Shift.Input)).Select(x=>(Input:x,Bits:x.Schedule())).ToArray();
        foreach(var p in Enum.GetValues<Policy>().Where(x=>x!=Policy.C))
        {
            foreach(var (input,bits) in matrix)
            {
                var data=new Data(input.Shape,input.N);
                data.Fill(input,bits,false);
                var owner=Calls.Owner(p,false);
                if(!Calls.Try(owner,data.Items,out int accepted) || accepted!=input.N) throw new Exception(input.Name);
                owner.DisposeAsync().GetAwaiter().GetResult();
                data.Verify();
            }
            Console.WriteLine($"Schedules {p} passed={matrix.Length}");
        }
    }
}
