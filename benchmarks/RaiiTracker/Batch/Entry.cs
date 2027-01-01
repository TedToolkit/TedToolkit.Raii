namespace TedToolkit.Raii;

// Experimental C keeps its separate name so calls to B remain unambiguous in the same benchmark.
public readonly struct RaiiGuardEntry
{
    internal IRaiiGuard Guard { get; }
    private RaiiGuardEntry(IRaiiGuard guard) => Guard = guard;
    public static implicit operator RaiiGuardEntry(RaiiGuard guard) => new(guard);
    public static implicit operator RaiiGuardEntry(AsyncRaiiGuard guard) => new(guard);
}

public sealed partial class RaiiTracker
{
    public void TrackEntries(params ReadOnlySpan<RaiiGuardEntry> guards) =>
        ObjectDisposedException.ThrowIf(!TryTrackEntries(guards, out _), this);

    public bool TryTrackEntries(ReadOnlySpan<RaiiGuardEntry> guards, out int processedCount) =>
        TryTrackEntriesCore(guards, out processedCount, 32);

    internal bool TryTrackEntriesCore(ReadOnlySpan<RaiiGuardEntry> guards, out int processedCount, int chunkSize)
    {
        processedCount = 0;
        while (!guards.IsEmpty)
        {
            var chunk = guards[..Math.Min(guards.Length, chunkSize)];
            lock (_entries)
            {
                foreach (var entry in chunk)
                {
                    var guard = entry.Guard;
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));
                    if (!TryTrackLocked(guard)) return false;
                    processedCount++;
                }
            }
            guards = guards[chunk.Length..];
        }
        return true;
    }
}
