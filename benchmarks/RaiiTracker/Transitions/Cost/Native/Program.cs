using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TedToolkit.Raii;

internal static partial class Cost
{
    [DllImport("kernel32.dll",EntryPoint="GetModuleHandleW",ExactSpelling=true)]
    private static extern nint ImageBase(nint name);

    private sealed class User<T,U> : RaiiGuard
    {
        internal User() : base(false) {}
        protected override void Exit() {}
    }

    // Observable stores, emptied before each collection. Cost only, no tracker.
    private static object? value;
    private static RuntimeTypeHandle token;
    private static bool collectible;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Read(object[] objects,int count,string arm)
    {
        for(int i=0;i<count;i++)
        {
            object item=objects[i];
            switch(arm)
            {
                case "empty": value=item;break;
                case "types": value=item.GetType();break;
                case "admit":
                    var type=item.GetType();
                    collectible=type.IsCollectible;
                    value=type;
                    break;
                case "token": token=item.GetType().TypeHandle;break;
                default: throw new ArgumentException(arm);
            }
        }
        GC.KeepAlive(value);
        if(collectible)throw new InvalidOperationException();
        value=null;
        token=default;
    }

    private static void Main(string[] args)
    {
        var (gc,mode,arm,file)=(args[0],args[1],args[2],args[3]);
        if(GCSettings.IsServerGC!=(gc=="server") || RuntimeFeature.IsDynamicCodeSupported==(mode=="native") ||
            (mode!="native" && Environment.GetEnvironmentVariable("DOTNET_TieredPGO")!=(mode=="on"?"1":"0")))
            throw new InvalidOperationException("Unexpected runtime");
        object[] objects=new object[512];
        for(int i=0;i<512;i++)objects[i]=Poly(i/32,i%32);
        object[] plain=[RaiiGuard.Defer(static()=>{}),AsyncRaiiGuard.Defer(static()=>default)];
        int[] widths=[0,1,1,2,32,512,512,1,2,2];
        var bytes=new long[widths.Length];
        var live=new long[widths.Length];
        var address=ImageBase(0);
        _=GC.GetAllocatedBytesForCurrentThread();
        Read(objects,0,arm);
        for(int i=0;i<widths.Length;i++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            Read(i>=7?plain:objects,widths[i],arm);
            bytes[i]=GC.GetAllocatedBytesForCurrentThread()-before;
            live[i]=GC.GetTotalMemory(true);
        }
        GC.KeepAlive(objects);
        GC.KeepAlive(plain);
        using var output=File.CreateText(file);
        output.WriteLine("image,phase,bytes,live");
        for(int i=0;i<widths.Length;i++)output.WriteLine($"{address:X},{i},{bytes[i]},{live[i]}");
    }
}
