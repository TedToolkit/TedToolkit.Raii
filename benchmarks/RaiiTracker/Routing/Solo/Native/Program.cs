using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TedToolkit.Raii;

// Compile against exactly one alias. Do not enumerate implementations or retain other
// trackers via switch tables. Only this harness owns the samples and diagnostic counters.
internal static class Program
{
    [DllImport("kernel32.dll",EntryPoint="GetModuleHandleW",ExactSpelling=true)] private static extern nint ImageBase(nint name);
    [DllImport("kernel32.dll")] private static extern void DebugBreak();
    [DllImport("kernel32.dll")] private static extern bool IsDebuggerPresent();
    [DllImport("kernel32.dll", EntryPoint="K32GetProcessMemoryInfo", SetLastError=true)]
    private static extern bool ReadMemory(nint process, out Counters value, int size);
    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public uint Size,Faults;
        public nuint PeakWorking,Working,PeakPaged,Paged,PeakNonPaged,NonPaged,Page,PeakPage,Private;
    }

    private readonly record struct Phase(string Name,int Batches,long Allocated,long Largest,long Ticks,
        long Managed,nuint Working,nuint Private,int Collections);
    private static int exits;
    private sealed class User<T,U> : RaiiGuard
    {
        internal User():base(false) { }
        protected override void Exit()=>exits++;
    }
    private sealed class Other : AsyncRaiiGuard
    {
        internal Other():base(false) { }
        protected override ValueTask ExitAsync(){exits++;return default;}
    }
    private sealed class Resource : IDisposable,IAsyncDisposable
    {
        public void Dispose()=>exits++;
        public ValueTask DisposeAsync(){exits++;return default;}
    }
    // Statically rooted instantiations keep reflection and dynamic generics out of AOT.
    private static RaiiGuard Family<T>(int i) => i switch
    {
        0=>new User<T,int>(),
        1=>new User<T,long>(),
        2=>new User<T,float>(),
        3=>new User<T,double>(),
        4=>new User<T,bool>(),
        5=>new User<T,byte>(),
        6=>new User<T,short>(),
        7=>new User<T,uint>(),
        8=>new User<T,ulong>(),
        9=>new User<T,ushort>(),
        10=>new User<T,sbyte>(),
        11=>new User<T,char>(),
        12=>new User<T,string>(),
        13=>new User<T,object>(),
        14=>new User<T,Guid>(),
        15=>new User<T,DateTime>(),
        16=>new User<T,TimeSpan>(),
        17=>new User<T,decimal>(),
        18=>new User<T,DateTimeOffset>(),
        19=>new User<T,Version>(),
        20=>new User<T,int[]>(),
        21=>new User<T,byte[]>(),
        22=>new User<T,long[]>(),
        23=>new User<T,double[]>(),
        24=>new User<T,string[]>(),
        25=>new User<T,object[]>(),
        26=>new User<T,Uri>(),
        27=>new User<T,Exception>(),
        28=>new User<T,Task>(),
        29=>new User<T,Action>(),
        30=>new User<T,Func<int>>(),
        31=>new User<T,DayOfWeek>(),
        _=>throw new ArgumentOutOfRangeException(nameof(i))
    };

    private static RaiiGuard Poly(int group,int index) => group switch
    {
        0=>Family<string>(index),
        1=>Family<object>(index),
        2=>Family<Uri>(index),
        3=>Family<Exception>(index),
        4=>Family<Task>(index),
        5=>Family<Action>(index),
        6=>Family<Version>(index),
        7=>Family<int[]>(index),
        8=>Family<long[]>(index),
        9=>Family<string[]>(index),
        10=>Family<byte[]>(index),
        11=>Family<double[]>(index),
        12=>Family<object[]>(index),
        13=>Family<Func<int>>(index),
        14=>Family<WeakReference>(index),
        15=>Family<Stream>(index),
        _=>throw new ArgumentOutOfRangeException(nameof(group))
    };

    private static IRaiiGuard Item(string shape,int i,int group)
    {
        if (shape.StartsWith("Deep",StringComparison.Ordinal))
            return Depth.Create(int.Parse(shape.AsSpan(5)),shape[4]=='S');
        if (Sequences.Cases.TryGetValue(shape,out var seq)) return Sequences.Create(seq[i % seq.Length]);
        bool sync=(i&1)==0;
        if(shape=="Blend")shape=(i&2)==0?"Plain":"State";
        return shape switch
        {
            "Plain"=>sync?RaiiGuard.Defer(static ()=>exits++):AsyncRaiiGuard.Defer(static ()=>{exits++;return default;}),
            "State"=>sync?RaiiGuard.Defer(i,static _=>exits++):AsyncRaiiGuard.Defer(i,static _=>{exits++;return default;}),
            "From"=>sync?RaiiGuard.From(new Resource(),false):AsyncRaiiGuard.From(new Resource(),false),
            "Sync"=>new User<string,int>(),
            "Async"=>new Other(),
            "Poly"=>Poly(group,i),
            _=>throw new ArgumentException(shape)
        };
    }

    private static Counters Memory()
    {
        if(!ReadMemory(-1,out var counters,Marshal.SizeOf<Counters>()))
            throw new InvalidOperationException("K32GetProcessMemoryInfo");
        return counters;
    }

    private static Phase Measure(string phase,string shape,int batches,int width=1,bool trace=false)
    {
        IRaiiGuard[] items=new IRaiiGuard[32];
        long bytes=0,largest=0,ticks=0;
        int before=exits, collections=GC.CollectionCount(0);
        for(int batch=0;batch<batches;batch++)
        {
            var owner=new Candidate(true);
            for(int i=0;i<items.Length;i++)items[i]=Item(shape,i,batch%width);
            if(trace)DebugBreak();
            long start=GC.GetAllocatedBytesForCurrentThread();
            long time=Stopwatch.GetTimestamp();
            owner.TrackRange(items);
            ticks+=Stopwatch.GetTimestamp()-time;
            long delta=GC.GetAllocatedBytesForCurrentThread()-start;
            if(trace)DebugBreak();
            bytes+=delta;
            largest=Math.Max(largest,delta);
            owner.DisposeAsync().GetAwaiter().GetResult();
            if(trace) foreach(var item in items) if(!item.IsDisposed)throw new InvalidOperationException(shape);
            GC.KeepAlive(items);
        }
        if(!Sequences.Cases.ContainsKey(shape) && !shape.StartsWith("Deep",StringComparison.Ordinal) && exits-before!=32*batches)throw new InvalidOperationException("Cleanup "+phase);
        Array.Clear(items);
        int gc=GC.CollectionCount(0)-collections;
        long retained=GC.GetTotalMemory(true);
        var mem=Memory();
        return new(phase,batches,bytes,largest,ticks,retained,mem.Working,mem.Private,gc);
    }

    private static void Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var (mode,dir,command)=(args[0],args[1],args[2]);
        if(GCSettings.IsServerGC!=(mode=="server"))throw new InvalidOperationException("GC mismatch");
        if(command!="measure" && !IsDebuggerPresent())throw new InvalidOperationException("Debugger required");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir,"identity.txt"),$"{typeof(Candidate).Name},{mode},{Environment.Version},{RuntimeFeature.IsDynamicCodeSupported},{ImageBase(0):X}");
        if(command=="count")
        {
#if !NATIVE
            using var events=new MethodSizes();
#endif
            for(int i=0;i<5;i++)
            {
                Measure("warm","Blend",1280); Measure("warm","Poly",256);
                Thread.Sleep(80);
            }
#if !NATIVE
            events.Save(dir);
#endif
            foreach(string input in new[]{"Plain","Sync","Async","State","From","Poly","Blend","AB","ABCC","HTrap","FamilyLast","StableLast","BudgetEdge","Noise","LateSame","DeepS16","DeepA16","PairsDeep","PairsTrap","AltDeep","Revert"})
                Measure(input,input,1,1,true);
            return;
        }

        bool diagnostic=command=="cache";
        var samples=new Phase[12];
        _=Memory();
        _=Stopwatch.GetTimestamp();
        _=GC.GetAllocatedBytesForCurrentThread();
        void Record(int slot,string phase,string shape,int batches,int width=1)
        {
            if(diagnostic)DebugBreak();
            samples[slot]=Measure(phase,shape,batches,width);
        }
        Record(0,"Start","Plain",0);
        Record(1,"FirstPlain","Plain",1);
        Record(2,"WarmPlain","Plain",512);
        Record(3,"FirstPoly","Poly",1);
        Record(4,"RepeatPoly","Poly",32);
        Record(5,"StablePoly","Poly",2048);
        Record(6,"First512","Poly",16,16);
        Record(7,"Repeat512","Poly",16,16);
        Record(8,"Warm512","Poly",1024,16);
        Record(9,"Stable512","Poly",4096,16);
        Record(10,"ReturnPlain","Plain",512);
        Thread.Sleep(50);
        Record(11,"Idle","Plain",0);
        using var output=File.CreateText(Path.Combine(dir,"phases.csv"));
        output.WriteLine("phase,batches,bytes,maxBytes,nsPerBatch,managed,working,private,collections");
        foreach(var p in samples)
            output.WriteLine($"{p.Name},{p.Batches},{p.Allocated},{p.Largest},{p.Ticks*1e9/Stopwatch.Frequency/Math.Max(p.Batches,1):F4},{p.Managed},{p.Working},{p.Private},{p.Collections}");
    }
}



