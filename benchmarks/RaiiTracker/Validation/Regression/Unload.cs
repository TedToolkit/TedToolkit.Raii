using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using TedToolkit.Raii;

namespace Validation.Tests;

public sealed class Unload
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RegisterAndUnload()
    {
        // Resolve the guard bases in the default context. Only the derived type belongs to the plugin.
        var context=new AssemblyLoadContext("test-guard",isCollectible:true);
        var weak=new WeakReference(context);
        var type=context.LoadFromAssemblyPath(typeof(PluginGuard).Assembly.Location).GetType(typeof(PluginGuard).FullName!)!;
        foreach (var tracker in new AsyncRaiiGuard[] { new RaiiTracker(), new E1Tracker(), new E21Tracker(), new E22Tracker(),
                     new E23Tracker(), new E3Tracker(), new E5Tracker(), new E6Tracker() })
        {
            using var a=(RaiiGuard)Activator.CreateInstance(type)!;
            using var b=(RaiiGuard)Activator.CreateInstance(type)!;
            switch(tracker)
            {
                case RaiiTracker t: t.TrackRange(a,b); break;
                case E1Tracker t: t.TrackRange(a,b); break;
                case E21Tracker t: t.TrackRange(a,b); break;
                case E22Tracker t: t.TrackRange(a,b); break;
                case E23Tracker t: t.TrackRange(a,b); break;
                case E3Tracker t: t.TrackRange(a,b); break;
                case E5Tracker t: t.TrackRange(a,b); break;
                case E6Tracker t: t.TrackRange(a,b); break;
            }
            tracker.DisposeAsync().GetAwaiter().GetResult();
            if(!a.IsDisposed || !b.IsDisposed) throw new Exception("Plugin cleanup");
        }
        context.Unload();
        return weak;
    }

    [Test]
    public async Task CollectibleGuardCanUnload()
    {
        var context=RegisterAndUnload();
        for(int i=0; i<12 && context.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        await Assert.That(context.IsAlive).IsFalse();
    }
}
