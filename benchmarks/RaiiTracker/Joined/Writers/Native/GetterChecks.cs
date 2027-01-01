using TedToolkit.Raii;

// Check the two interface call sites after training. Real disposed state and the
// reimplemented getter deliberately disagree, including across a 32-item boundary.
internal static class GetterChecks
{
    private sealed class ProbeException : Exception;
    private sealed class Sync(Func<bool> get) : RaiiGuard, IRaiiGuard
    {
        bool IRaiiGuard.IsDisposed => get();
        protected override void Exit() { }
    }
    private sealed class Async(Func<bool> get) : AsyncRaiiGuard, IRaiiGuard
    {
        bool IRaiiGuard.IsDisposed => get();
        protected override ValueTask ExitAsync() => default;
    }

    internal static void Run(Policy[] ids)
    {
        foreach(var id in ids)
        foreach(bool synchronous in new[]{true,false})
        foreach(bool fail in new[]{false,true})
        {
            int reads=0, count=-1;
            bool released=false;
            bool Read()
            {
                reads++;
                return fail ? throw new ProbeException() : true;
            }
            using var sync=new Sync(Read);
            var asyncGuard=new Async(Read);
            IRaiiGuard probe=synchronous ? sync : asyncGuard;
            using var first=RaiiGuard.Defer(static ()=>{});
            using var last=RaiiGuard.Defer(static ()=>{});
            var owner=Calls.Owner(id,false);
            var input=Enumerable.Repeat<IRaiiGuard>(owner,34).ToArray();
            input[0]=first;
            input[32]=probe;
            input[33]=last;
            try
            {
                if(!Calls.Try(owner,input,out count) || fail || count!=34)throw new Exception($"Unexpected acceptance {id}");
            }
            catch(ProbeException) when(fail && count==32) { }
            finally
            {
                owner.DisposeAsync().GetAwaiter().GetResult();
                released=asyncGuard.IsDisposed || sync.IsDisposed;
                asyncGuard.DisposeAsync().GetAwaiter().GetResult();
            }
            if(Calls.Try(owner,[probe],out count) || count!=0 || reads!=1 ||
                !first.IsDisposed || last.IsDisposed==fail || released)
                throw new Exception($"Getter {id} sync={synchronous} throw={fail}");
        }
    }
}
