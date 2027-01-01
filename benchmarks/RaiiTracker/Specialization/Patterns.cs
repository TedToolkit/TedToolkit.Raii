using TedToolkit.Raii;

internal static partial class Cases
{
    private sealed class AltA : A15;
    private static readonly int[] Periods=[2,3,4,5,7,8,15,16,17,31];
    private static readonly int[] Boundaries=[2,3,4,6,8,12,16,24,28,31];
    private static readonly string[] Traps=["SeedNoise","SeedPlain","ThirdExit","AsyncRestart","EndSwitch","OneRare","TwoRare","SplitNoise"];
    internal static IEnumerable<string> ExtraNames()
    {
        foreach(int n in Periods)
        foreach(string pattern in new[]{"Period","Rotate","Async","LateAsync","Mix","LateMix","Defer","LateDefer"})
            yield return pattern+n;
        foreach(int n in Boundaries)
        foreach(string pattern in new[]{"Recover","Burst","Cross"})yield return pattern+n;
        foreach(string trap in Traps)yield return trap;
    }

    internal static readonly string[] Hot=[
        "Plain","P1x32","P16x1","P16x32","P32x2","DeepPair","ABCCCC","BackToPlain",
        "ABThenPair","Period3","Rotate7","Period16","Recover4","Recover16","Burst8","Cross12",
        "Async3","Mix3","Defer3","AsyncRestart"
    ];
    internal static readonly string[] Profiles=["Plain","DeepPair","P16x32","P16x1","Period3",
        "ABThenPair","Recover16","Async3","Mix3","Defer3"];
    internal static readonly string[] Actual=[..Profiles,"Period16","Rotate31","Recover4","Cross12","Burst8","AsyncRestart"];
#if TAIL_COST
    internal static readonly string[] BenchInputs=["Plain","P16x1","P1x4","P16x4","P16x32","ABCCCC","Period3"];
#else
    internal static readonly string[] BenchInputs=["Plain","ABThenPair","Period3","Async3","Mix3","Defer3","Recover16"];
#endif

    private static IRaiiGuard Ordinary(int i)=>i%2==0
        ? RaiiGuard.Defer(static()=>{}) : AsyncRaiiGuard.Defer(static()=>default);
    private static IRaiiGuard PairAt(int i)=>i%2==0 ? new S16<int>() : new A16();
    private static IRaiiGuard Extra(string shape,int i,int n)
    {
        if(n==0)return shape switch {
            "SeedNoise"=>Make(16,i<2?0:i%4),
            "SeedPlain"=>i<2?Make(16,0):Ordinary(i),
            "ThirdExit"=>Make(16,i<3?0:i%2),
            "AsyncRestart"=>i<3?Make(16,0):i<12?Make(16,i%4):PairAt(i),
            "EndSwitch"=>i<30?Make(16,i%2):PairAt(i),
            "OneRare"=>Make(16,i==1?1:0),
            "TwoRare"=>Make(16,i is 1 or 16?1:0),
            "SplitNoise"=>i<5?PairAt(i):i<21?Make(16,i%8):PairAt(i),
            _=>throw new ArgumentException(shape)
        };
        if(shape.StartsWith("Recover"))return i<n?Make(16,i%2):PairAt(i);
        if(shape.StartsWith("Burst"))return i<n?PairAt(i):Make(16,i%2);
        if(shape.StartsWith("Cross"))return i<n?Make(16,i%4):new A16();
        bool late=shape.StartsWith("Late")||shape.StartsWith("Rotate");
        bool rare=i%n==(late?n-1:1);
        if(shape.Contains("Async"))return rare?new AltA():new A16();
        if(shape.Contains("Mix"))return rare?new A16():new S16<int>();
        if(shape.Contains("Defer"))return rare?new S16<int>():Ordinary(i);
        return Make(16,rare?1:0);
    }
}
