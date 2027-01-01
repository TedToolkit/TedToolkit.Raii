using System.Runtime.CompilerServices;
using TedToolkit.Raii;

if(args.Contains("native") && RuntimeFeature.IsDynamicCodeSupported)
    throw new InvalidOperationException("Expected Native AOT");
int count = 0;
using var first = RaiiGuard.Defer(() => count++);
await using var second = AsyncRaiiGuard.Defer(() => { count++; return default; });
using var third = RaiiGuard.Defer(1, n => count += n);
using var fourth = RaiiGuard.From(new MemoryStream());
await using (var owner = new Candidate())
{
    IRaiiGuard[] guards = [first, second, third, fourth];
    for(int i=0;i<17;i++) owner.TrackRange(guards);
}
if(count!=3 || !fourth.IsDisposed) throw new Exception("Unexpected cleanup");
Console.WriteLine($"{typeof(Candidate).Name} {count}");
