using System.Runtime.CompilerServices;

#if NET8_0
namespace System.Runtime.CompilerServices
{
    // Compiler metadata only. No reference to this shim escapes the prototype library.
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class OverloadResolutionPriorityAttribute(int priority) : Attribute
    {
        public int Priority { get; } = priority;
    }
}
#endif

namespace TedToolkit.Raii
{
    public static class D3Extensions
    {
        public static void TrackRange(this D3Tracker tracker, params ReadOnlySpan<RaiiGuardEntry> guards)
        {
            ArgumentNullException.ThrowIfNull(tracker);
            ObjectDisposedException.ThrowIf(!tracker.TryTrackRange(out _, guards), tracker);
        }
    }

    public sealed partial class D3Tracker
    {
        public bool TryTrackRange(out int processedCount, params ReadOnlySpan<RaiiGuardEntry> guards) =>
            TryTrackEntriesCore(guards, out processedCount, 32);
    }

    public sealed partial class D4Tracker
    {
        [OverloadResolutionPriority(1)]
        public void TrackRange(params ReadOnlySpan<RaiiGuardEntry> guards) =>
            ObjectDisposedException.ThrowIf(!TryTrackRange(out _, guards), this);

        public bool TryTrackRange(out int processedCount, params ReadOnlySpan<RaiiGuardEntry> guards) =>
            TryTrackEntriesCore(guards, out processedCount, 32);
    }
}
