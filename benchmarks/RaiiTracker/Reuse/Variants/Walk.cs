using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: InternalsVisibleTo("Fallback")]
[assembly: InternalsVisibleTo("Native")]
namespace TedToolkit.Raii;

// Laboratory only. These offsets were observed in IsInstanceOfClass on win-x64.
// Do not inline raw layout assumptions into the library. Keep all handles rooted.
// Permitted input is a real, non-array class or a boxed value. Bound the walk
// and fall back to ordinary type checks for other runtimes or unusual shapes.
public sealed partial class N54Tracker
{
    private static int Offset => RuntimeFeature.IsDynamicCodeSupported ? 16 : 8;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe nint Parent(nint type) => Unsafe.Read<nint>((void*)(type + Offset));

    internal static bool Supported()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            Environment.Version.Major is < 8 or > 11) return false;
        return Parent(typeof(N54Tracker).TypeHandle.Value) == typeof(AsyncRaiiGuard).TypeHandle.Value &&
               Parent(typeof(RaiiGuard).TypeHandle.Value) == typeof(object).TypeHandle.Value &&
               Parent(typeof(AsyncRaiiGuard).TypeHandle.Value) == typeof(object).TypeHandle.Value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Walk(IRaiiGuard guard, bool enabled)
    {
        if (enabled && !guard.GetType().IsArray)
        {
            nint current = guard.GetType().TypeHandle.Value;
            for (int depth = 0; depth < 64 && current != 0; depth++)
            {
                if (current == typeof(RaiiGuard).TypeHandle.Value) return 1;
                if (current == typeof(AsyncRaiiGuard).TypeHandle.Value) return 2;
                if (current == typeof(object).TypeHandle.Value) return 0;
                current = Parent(current);
            }
        }
        return guard is RaiiGuard ? 1 : guard is AsyncRaiiGuard ? 2 : 0;
    }
}


