using TedToolkit.Raii;

internal static partial class Cases
{
    public static readonly Policy[] Ids = Enum.GetValues<Policy>().Where(p => p != Policy.C).ToArray();
    public static readonly string[] Special =
    [
        "Plain","State","From","DeepPair","DeepAsync","ABAAAA","AABBBB","ABCCCC","LateConflict",
        "Shift","BackToPlain","PlainThenAB","Boundary","Reset","ABAC","Interleaved","ABThenPair"
    ];

    public static IEnumerable<string> Names()
    {
        foreach (var n in Special) yield return n;
#if TRANSITIONS
        foreach (var n in ExtraNames()) yield return n;
#endif
        foreach (var depth in new[]{1,2,4,8,16,32})
            foreach (var width in new[]{1,2,4,8,16,32})
                yield return $"P{depth}x{width}";
    }

    // Static instantiations keep the complete grid available to Native AOT.
    private class S1<T> : RaiiGuard { public S1() : base(false) {} protected override void Exit() {} }
    private class A1 : AsyncRaiiGuard { public A1() : base(false) {} protected override ValueTask ExitAsync()=>default; }
    private class S2<T> : S1<T>; private class A2 : A1;
    private class S3<T> : S2<T>; private class A3 : A2;
    private class S4<T> : S3<T>; private class A4 : A3;
    private class S5<T> : S4<T>; private class A5 : A4;
    private class S6<T> : S5<T>; private class A6 : A5;
    private class S7<T> : S6<T>; private class A7 : A6;
    private class S8<T> : S7<T>; private class A8 : A7;
    private class S9<T> : S8<T>; private class A9 : A8;
    private class S10<T> : S9<T>; private class A10 : A9;
    private class S11<T> : S10<T>; private class A11 : A10;
    private class S12<T> : S11<T>; private class A12 : A11;
    private class S13<T> : S12<T>; private class A13 : A12;
    private class S14<T> : S13<T>; private class A14 : A13;
    private class S15<T> : S14<T>; private class A15 : A14;
    private class S16<T> : S15<T>; private class A16 : A15;
    private class S17<T> : S16<T>;
    private class S18<T> : S17<T>;
    private class S19<T> : S18<T>;
    private class S20<T> : S19<T>;
    private class S21<T> : S20<T>;
    private class S22<T> : S21<T>;
    private class S23<T> : S22<T>;
    private class S24<T> : S23<T>;
    private class S25<T> : S24<T>;
    private class S26<T> : S25<T>;
    private class S27<T> : S26<T>;
    private class S28<T> : S27<T>;
    private class S29<T> : S28<T>;
    private class S30<T> : S29<T>;
    private class S31<T> : S30<T>;
    private class S32<T> : S31<T>;

    private static RaiiGuard Make<T>(int depth) => depth switch
    {
        1=>new S1<T>(), 2=>new S2<T>(), 4=>new S4<T>(), 8=>new S8<T>(),
        16=>new S16<T>(), 32=>new S32<T>(), _=>throw new ArgumentOutOfRangeException()
    };
    private static RaiiGuard Make(int d, int i) => i switch
    {
        0=>Make<int>(d), 1=>Make<long>(d), 2=>Make<float>(d), 3=>Make<double>(d),
        4=>Make<byte>(d), 5=>Make<short>(d), 6=>Make<char>(d), 7=>Make<uint>(d),
        8=>Make<bool>(d), 9=>Make<ushort>(d), 10=>Make<sbyte>(d), 11=>Make<ulong>(d),
        12=>Make<decimal>(d), 13=>Make<string>(d), 14=>Make<object>(d), 15=>Make<Guid>(d),
        16=>Make<TimeSpan>(d), 17=>Make<DateTime>(d), 18=>Make<Exception>(d), 19=>Make<Action>(d),
        20=>Make<Uri>(d), 21=>Make<Task>(d), 22=>Make<Version>(d), 23=>Make<ValueTask>(d),
        24=>Make<int[]>(d), 25=>Make<string[]>(d), 26=>Make<object[]>(d), 27=>Make<byte[]>(d),
        28=>Make<DateTimeOffset>(d), 29=>Make<EventArgs>(d), 30=>Make<Random>(d), 31=>Make<MemoryStream>(d),
        _=>throw new ArgumentOutOfRangeException()
    };

    internal sealed class Input(string name)
    {
        private readonly int depth = name[0]=='P' && char.IsDigit(name[1]) ? int.Parse(name[1..name.IndexOf('x')]) : 0;
        private readonly int width = name[0]=='P' && char.IsDigit(name[1]) ? int.Parse(name[(name.IndexOf('x')+1)..]) : 0;
        #if TRANSITIONS
        private readonly int argument = char.IsDigit(name[^1]) && !(name[0]=='P' && char.IsDigit(name[1])) ? int.Parse(name.AsSpan(name.TakeWhile(char.IsLetter).Count())) : 0;
#endif
        public Data Create()=>new(name, name is "Boundary" or "Reset" ? 64 : 32);

        public void Fill(Data x)
        {
            if(name is "Plain" or "State" or "From") { x.Prepare(); return; }
            for(int i=0;i<x.Items.Length;i++)
                x.Items[i]=depth!=0 ? Make(depth,i%width) : name switch
                {
                    "DeepPair" => Pair(i),
                    "DeepAsync" => new A16(),
                    "ABAAAA" => Make(16,i==1?1:0),
                    "AABBBB" => Make(16,i<2?0:1),
                    "ABCCCC" => Make(16,Math.Min(i,2)),
                    "LateConflict" => Make(16,i<24?0:i%8),
                    "Shift" => Make(16,i<16?i%2:0),
                    "BackToPlain" => i<2 ? Make(16,i) : Plain(i),
                    "PlainThenAB" => i<16 ? Plain(i) : Make(16,i%2),
                    "Boundary" => i is 31 or 32 ? Make(16,1) : Make(16,0),
                    "Reset" => i<32 ? Make(16,i) : Pair(i),
                    "ABAC" => Make(16,i%4==3?2:i%2),
                    "Interleaved" => i%2==0 ? Plain(i/2) : Make(1,i/2),
                    "ABThenPair" => i<2 ? Make(16,i) : Pair(i),
                    #if TRANSITIONS
                    _=>Extra(name,i,argument)
#else
                    _=>throw new ArgumentException(name)
#endif
                };
        }
        private static IRaiiGuard Pair(int i)=>i%2==0 ? new S16<int>() : new A16();
        private static IRaiiGuard Plain(int i)=>i%2==0 ? RaiiGuard.Defer(static()=>{}) : AsyncRaiiGuard.Defer(static()=>default);
    }
}
