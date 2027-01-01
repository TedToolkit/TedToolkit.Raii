using TedToolkit.Raii;

// Cross a conflict or chunk boundary before invoking a getter implemented
// explicitly by a derived class. An invalid replacement must never be read.
internal static class TransitionChecks
{
    private sealed class Fake : IRaiiGuard
    {
        public bool IsDisposed => throw new InvalidOperationException("Read unsupported getter");
    }

    private sealed class User<T>(Func<bool> read) : RaiiGuard(false), IRaiiGuard
    {
        bool IRaiiGuard.IsDisposed => read();
        protected override void Exit() {}
    }

    private sealed class Other(Func<bool> read) : AsyncRaiiGuard(false), IRaiiGuard
    {
        bool IRaiiGuard.IsDisposed => read();
        protected override ValueTask ExitAsync()=>default;
    }

    private sealed class TestException : Exception;

    internal static void Run(string results)
    {
        using var output=File.CreateText(Path.Combine(results,"Transitions.csv"));
        output.WriteLine("policy,route,checks");
        foreach(bool track in new[]{true,false})
        foreach(var id in Cases.Ids)
        {
            var direct=Dispatch.Select(id,Api.Track);
            int checks=0;
            foreach(int index in new[]{1,2,3,4,5,8,16,30,31,32,33,34,62,63,64})
            foreach(string sequence in new[]{"ABAc","ABCD","ABBB","ABAAC","AAAA"})
            foreach(bool fail in new[]{false,true})
            {
                var owner=Calls.Owner(id,false);
                int reads=0;
                var items=new IRaiiGuard[index+2];
                bool Read()
                {
                    if(reads++==index)
                    {
                        if(fail)throw new TestException();
                        if(!Calls.Try(owner,[owner],out int n) || n!=1)throw new Exception("Reentry");
                        items[0]=new Fake();
                        items[index+1]=new Fake();
                    }
                    return true;
                }
                using var a=new User<int>(Read);
                using var b=new User<long>(Read);
                using var c=new User<float>(Read);
                using var d=new User<double>(Read);
                var other=new Other(Read);
                for(int i=0;i<items.Length;i++)items[i]=sequence[i%sequence.Length] switch
                {
                    'A'=>a,'B'=>b,'C'=>c,'D'=>d,_=>other
                };
                int count=-1;
                try
                {
                    if(track)direct(owner,items);else Calls.Try(owner,items,out count);
                    throw new Exception("Accepted replacement");
                }
                catch(ArgumentException ex) when(!fail && ex.ParamName=="guards" && (track || count==index+1)){}
                catch(TestException) when(fail && (track || count==index)){}
                finally
                {
                    owner.DisposeAsync().GetAwaiter().GetResult();
                    other.DisposeAsync().GetAwaiter().GetResult();
                }
                if(reads!=index+1)throw new Exception($"Reads {id}/{index}");
                checks++;
            }
            output.WriteLine($"{id},{(track?"Track":"Count")},{checks}");
        }
    }
}
