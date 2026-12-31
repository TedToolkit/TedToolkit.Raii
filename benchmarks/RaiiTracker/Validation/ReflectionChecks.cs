using System.Reflection;
using System.Runtime.CompilerServices;
using TedToolkit.Raii;

internal static class ReflectionChecks
{
    private const BindingFlags Fields=BindingFlags.Instance | BindingFlags.NonPublic;
    internal static void Validate(Policy p)
    {
        var tracker=Calls.Owner(p,false);
        var type=tracker.GetType();
        var owner=type.GetField("_entries",Fields)!.FieldType;
        static long Size(Type t)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<4096;i++) GC.SuppressFinalize(RuntimeHelpers.GetUninitializedObject(t));
            return (GC.GetAllocatedBytesForCurrentThread()-before)/4096;
        }
        var bytes=Size(type);
        var storage=Size(owner);
        if(bytes!=(IntPtr.Size==8 ? 40:24) || storage!=4*IntPtr.Size) throw new Exception("Instance grew");
        var data=new Data("Array",4096);
        data.Prepare();
        data.Select(p)(tracker,data);
        tracker.DisposeAsync().GetAwaiter().GetResult();
        data.Verify();
        object cache=owner.GetField("_cache",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        if(cache==null || ((Array)owner.GetField("_handles",Fields)!.GetValue(cache)!).Length!=32 ||
            ((Array)owner.GetField("_overflow",Fields)!.GetValue(cache)!).Length!=0) throw new Exception("Cache retention");
        Console.WriteLine($"Layout {p} tracker={bytes} owner={storage} cache=32 overflow=0");
    }
}
