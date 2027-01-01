using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using TedToolkit.Raii;

// Setup, verification and disposal remain outside each nested timer. Each
// invocation alternates AB and BA in short groups to limit frequency drift.
public class BulkPairs
{
    internal static readonly string[] Cases = ["Size33","Size129","Size4096","Scan128","Mixed129",
#if SCAN_DISPATCH
        "Size1","ScanAsync","ScanRecover","ScanBurst","ScanPoly",
#endif
    ];
    internal static readonly Dictionary<string,List<(double A,double B,double X,double Y)>> Times = new();
    public IEnumerable<string> Names => Cases;
    [ParamsSource(nameof(Names))] public string Shape { get; set; } = "";
    private IRaiiGuard[] items = null!;
    private IRaiiGuard[] prefix = null!;
    private int repetitions;
    private bool mixed;

    [GlobalSetup]
    public void Setup()
    {
        Times[Shape]=new();
        bool scan=Shape.StartsWith("Scan",StringComparison.Ordinal);
        mixed=Shape=="Mixed129";
        int size=scan?1:int.Parse(Shape.AsSpan(mixed?5:4));
        items=new IRaiiGuard[size];
        prefix=new IRaiiGuard[scan?128:0];
        repetitions=Math.Max(1,4096/(size+prefix.Length));
    }

    private static int Before(AsyncRaiiGuard owner,IRaiiGuard[] data) =>
        ((BeforeTracker)owner).TryTrackRange(data,out int n)?n:-1;
    private static int After(AsyncRaiiGuard owner,IRaiiGuard[] data) =>
        ((PackageTracker)owner).TryTrackRange(data,out int n)?n:-1;

    private (long ticks,long bytes) Block(Func<AsyncRaiiGuard> create,Func<AsyncRaiiGuard,IRaiiGuard[],int> register)
    {
        long ticks=0,bytes=0;
        for(int j=0;j<repetitions;j++)
        {
            var owner=create();
            try
            {
                for(int k=0;k<prefix.Length;k++)
#if SCAN_DISPATCH
                    prefix[k]=Shape switch
                    {
                        "ScanAsync"=>AsyncRaiiGuard.Defer(static()=>default),
                        "ScanRecover" when k<64=>RaiiGuard.Defer(k,static _=>{}),
                        "ScanBurst" when k>=64=>RaiiGuard.Defer(k,static _=>{}),
                        "ScanPoly" when k%2==0=>RaiiGuard.Defer(k,static _=>{}),
                        "ScanPoly"=>RaiiGuard.Defer((long)k,static _=>{}),
                        _=>RaiiGuard.Defer(static()=>{})
                    };
#else
                    prefix[k]=RaiiGuard.Defer(static()=>{});
#endif
                if(prefix.Length>0 && register(owner,prefix)!=prefix.Length)throw new InvalidOperationException();
                for(int i=0;i<items.Length;i++)
                    items[i]=mixed && (i&1)!=0?AsyncRaiiGuard.Defer(static()=>default):RaiiGuard.Defer(static()=>{});
                long alloc=GC.GetAllocatedBytesForCurrentThread();
                long start=Stopwatch.GetTimestamp();
                int count=register(owner,items);
                ticks+=Stopwatch.GetTimestamp()-start;
                bytes+=GC.GetAllocatedBytesForCurrentThread()-alloc;
                if(count!=items.Length)throw new InvalidOperationException();
            }
            finally
            {
                owner.DisposeAsync().GetAwaiter().GetResult();
            }
            foreach(var guard in items)if(!guard.IsDisposed)throw new InvalidOperationException();
            foreach(var guard in prefix)if(!guard.IsDisposed)throw new InvalidOperationException();
        }
        return (ticks,bytes);
    }

    [Benchmark]
    public void Compare()
    {
        long a=0,b=0,x=0,y=0;
        const int blocks=96;
        for(int i=0;i<blocks;i++)
        {
            bool reverse=(i&1)!=0;
            var first=reverse?Block(static()=>new PackageTracker(),After):Block(static()=>new BeforeTracker(),Before);
            var second=reverse?Block(static()=>new BeforeTracker(),Before):Block(static()=>new PackageTracker(),After);
            if(reverse)(first,second)=(second,first);
            a+=first.ticks; b+=second.ticks; x+=first.bytes; y+=second.bytes;
        }
        int n=blocks*repetitions;
        double scale=1e9/Stopwatch.Frequency/n;
        Times[Shape].Add((a*scale,b*scale,x/(double)n,y/(double)n));
    }
}
