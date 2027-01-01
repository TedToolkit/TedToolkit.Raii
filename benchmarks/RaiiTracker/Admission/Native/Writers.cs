using System.Diagnostics;
using TedToolkit.Raii;

internal static class Writers
{
    public static void Run(string dir)
    {
        const int lanes=4, batches=128;
        using var barrier=new Barrier(lanes+1);
        using var output=File.CreateText(Path.Combine(dir,"writers.csv"));
        output.WriteLine("input,policy,round,ns,overlap");
        var data=Enumerable.Range(0,batches).Select(_=>new Data("Plain",32)).ToArray();
        var begin=new long[lanes];
        var end=new long[lanes];
        AsyncRaiiGuard? owner=null;
        Register? register=null;
        var workers=Enumerable.Range(0,lanes).Select(i=>new Thread(()=>Write(i)){IsBackground=true}).ToArray();
        foreach(var thread in workers)thread.Start();
        try
        {
            var ids=Cases.Ids;
            #if TRANSITIONS
            foreach(string name in Cases.Hot)
#else
            foreach(string name in new[]{"Plain","DeepPair","P1x32","P16x32","ABCCCC","BackToPlain","DeepAsync","Interleaved"})
#endif
            {
                var input=new Cases.Input(name);
                for(int round=-6;round<32;round++)
                for(int j=0;j<ids.Length;j++)
                {
                    // Rotating and reversing on every round cancelled for two policies.
                    // Reverse each pair and only then advance the starting position.
                    int pair = round >= 0 ? round / 2 : (round + 6) / 2;
                    int offset = (round & 1) == 0 ? j : ids.Length - 1 - j;
                    var id = ids[(pair + offset) % ids.Length];
                    foreach(var sample in data)input.Fill(sample);
                    owner=Calls.Owner(id,true);
                    register=data[0].Select(id);
                    barrier.SignalAndWait();
                    barrier.SignalAndWait();
                    double ns=(end.Max()-begin.Min())*1e9/Stopwatch.Frequency/batches;
                    bool overlap=begin.Max()<end.Min();
                    owner.DisposeAsync().GetAwaiter().GetResult();
                    foreach(var sample in data)sample.Verify();
                    if(round>=0)output.WriteLine($"{name},{id},{round},{ns:F5},{overlap}");
                }
            }
        }
        finally
        {
            owner=null;
            barrier.SignalAndWait();
            foreach(var worker in workers)worker.Join();
        }

        void Write(int lane)
        {
            while(true)
            {
                barrier.SignalAndWait();
                var tracker=owner;
                if(tracker is null)return;
                var call=register!;
                begin[lane]=Stopwatch.GetTimestamp();
                for(int i=lane;i<batches;i+=lanes)call(tracker,data[i]);
                end[lane]=Stopwatch.GetTimestamp();
                barrier.SignalAndWait();
            }
        }
    }
}
