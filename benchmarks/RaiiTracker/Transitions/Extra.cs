internal static partial class Cases
{
    // Each period has one exceptional synchronous type. The two alignments
    // put the exception at the start or end of the first complete period.
    internal static readonly int[] Periods=[2,3,4,5,7,8,15,16,17,31];
    internal static readonly int[] Boundaries=[2,3,4,6,8,12,16,24,28,31];
    internal static IEnumerable<string> ExtraNames()
    {
        foreach(int n in Periods)
        {
            yield return $"Period{n}";
            yield return $"Rotate{n}";
        }
        foreach(int n in Boundaries)
        {
            yield return $"Recover{n}";
            yield return $"Burst{n}";
            yield return $"Cross{n}";
        }
    }

    internal static readonly string[] Hot=[
        "Plain","P1x32","P16x1","P16x32","P32x2","DeepPair","ABCCCC","BackToPlain",
        "ABThenPair","Period3","Rotate7","Period16","Recover4","Recover16","Burst8","Cross12"
    ];

    // Recover starts with alternating sync classes, Burst ends with them.
    // Cross changes from sync-only diversity to an async-only stable suffix.
    private static TedToolkit.Raii.IRaiiGuard Extra(string shape,int i,int n) => shape[0] switch
    {
        'P'=>Make(16,i%n==1?1:0),
        'R' when shape[1]=='o'=>Make(16,i%n==n-1?1:0),
        'R'=>i<n?Make(16,i%2):i%2==0?new S16<int>():new A16(),
        'B'=>i<n?(i%2==0?new S16<int>():new A16()):Make(16,i%2),
        'C'=>i<n?Make(16,i%4):new A16(),
        _=>throw new ArgumentException(shape)
    };
}
