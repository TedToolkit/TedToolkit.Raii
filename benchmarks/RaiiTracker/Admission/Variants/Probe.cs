using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TedToolkit.Raii;

// Only for the pinned win-x64 lab. This is not a loader API.
public static class Probe
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static unsafe int Parent(nint key, object root)
    {
        nint parent = *(nint*)(key + (RuntimeFeature.IsDynamicCodeSupported ? 16 : 8));
        GC.KeepAlive(root);
        return parent == typeof(RaiiGuard).TypeHandle.Value ? 1 :
               parent == typeof(AsyncRaiiGuard).TypeHandle.Value ? 2 : 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe bool Stable(nint key, object root)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported) return true;
        bool result = (*(uint*)key & 0x00200000) == 0;
        GC.KeepAlive(root);
        return result;
    }

    public static void Check(bool native)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            Environment.Version != new Version(11, 0, 1) || native == RuntimeFeature.IsDynamicCodeSupported ||
            Parent(typeof(RaiiTracker).TypeHandle.Value, typeof(RaiiTracker)) != 2 ||
            !Stable(typeof(RaiiTracker).TypeHandle.Value, typeof(RaiiTracker)))
            throw new PlatformNotSupportedException("Requires validated .NET 11.0.1 x64 lab layout");
    }
}
