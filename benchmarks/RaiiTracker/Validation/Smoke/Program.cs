using System.Runtime;
using System.Runtime.CompilerServices;
using TedToolkit.Raii;

if (args.Contains("native") && RuntimeFeature.IsDynamicCodeSupported)
    throw new Exception("Expected native executable");

await RecoveryChecks.Run();
{
    var closed = new RaiiTracker(false);
    await closed.DisposeAsync();
    // Deliberately exercise validation precedence after disposal.
#pragma warning disable TAL002
    int processed = -1;
    try
    {
        closed.TryTrackRange([new Invalid()], out processed);
        throw new Exception("Inactive tracker hid an invalid guard");
    }
    catch (ArgumentException ex) when (ex.ParamName == "guards" && processed == 0) { }
    using var live = new Child();
    if (closed.TryTrackRange([live, new Invalid()], out processed) || processed != 0 || live.IsDisposed)
        throw new Exception("Inactive tracker examined a later guard");
#pragma warning restore TAL002
}
List<int> trace = [];
using var a = RaiiGuard.Defer(trace, static list => list.Add(1));
await using var b = AsyncRaiiGuard.Defer(trace, static async list =>
{
    await Task.Yield();
    list.Add(2);
});
await using (var tracker = new RaiiTracker(enableFinalizer: false))
{
    tracker.TrackRange(a, b);
    IRaiiGuard[] items = [a, b];
    if (!tracker.TryTrackRange(items.AsSpan(), out int processed) || processed != 2)
        throw new Exception("Batch registration failed");
}
if (!trace.SequenceEqual([2, 1])) throw new Exception("LIFO or duplicate cleanup");

var stream = new MemoryStream();
using var wrapped = RaiiGuard.From(stream);
var asyncStream = new MemoryStream();
await using var other = AsyncRaiiGuard.From(asyncStream);
using var child = new Child();
using var deferred = RaiiGuard.Defer(static () => { });
await using var asyncDeferred = AsyncRaiiGuard.Defer(static () => default);
await using (var owner = new RaiiTracker())
{
    owner.TrackRange(child, deferred, asyncDeferred);
    var guards = new IRaiiGuard[4096];
    Array.Fill(guards, wrapped);
    guards[^1] = other;
    owner.TrackRange(guards);
    int count = -1;
    try
    {
        owner.TryTrackRange([owner, child, new Invalid()], out count);
        throw new Exception("Accepted an unsupported type");
    }
    catch (ArgumentException ex) when (ex.ParamName == "guards" && count == 2) { }
}
if (!child.IsDisposed || !deferred.IsDisposed || !asyncDeferred.IsDisposed || stream.CanRead || asyncStream.CanRead)
    throw new Exception("Missing cleanup");
Console.WriteLine($"PASS {Environment.Version} dynamic={RuntimeFeature.IsDynamicCodeSupported} server={GCSettings.IsServerGC} order={string.Join(",", trace)}");

sealed class Child : RaiiGuard { protected override void Exit() { } }
sealed class Invalid : IRaiiGuard { public bool IsDisposed => throw new Exception("Unexpected read"); }
