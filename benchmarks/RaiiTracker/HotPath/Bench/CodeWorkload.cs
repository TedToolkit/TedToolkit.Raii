using TedToolkit.Raii;

internal static class CodeWorkload
{
    private sealed class Bad : IRaiiGuard { public bool IsDisposed=>false; }
    internal static void Run()
    {
#pragma warning disable CS0437 // The harness type shares a name with a TraceEvent namespace.
        Diagnostics.Exercise();
#pragma warning restore CS0437
        // Force the outlined throw helper to exist even for a steady-state run.
        foreach(var p in Enum.GetValues<Policy>().Where(x=>x!=Policy.C))
        {
            var owner=Calls.Owner(p,true);
            try { Calls.Try(owner,[new Bad()],out _); throw new Exception("Accepted"); }
            catch(ArgumentException ex) when(ex.ParamName=="guards") {}
            finally { owner.DisposeAsync().GetAwaiter().GetResult(); }
        }
        Thread.Sleep(350);
    }
}
