using TedToolkit.Raii;

// A-E are sync subclasses. Lowercase means async. X/x are ordinary Defer.
// Keep sequences independent of the policy under test and of the timing harness.
internal static class Sequences
{
    internal static readonly Dictionary<string,string> Cases = new()
    {
                ["PairsDeep"]="EEee", ["PairsTrap"]="aaEE", ["AltDeep"]="Ee", ["ReverseDeep"]="eE",
        ["Swap"]="EeEeEeEeEeEeEeEeeEeEeEeEeEeEeEeE",["Revert"]="eeEEeeeeeeeeeeeeeeeeeeeeeeeeeeee",
        ["Stagger"]="aXAxeEXx",["DeepBurst"]="EEEEeeee",
        ["AB"]="AB", ["ABC"]="ABC", ["ABCC"]="ABCC", ["AABB"]="AABB",
        ["ABBA"]="ABBA", ["ABAC"]="ABAC", ["SamePair"]="Aa",
        ["Triple"]="ABCABCXx", ["LateHit"]="ABCDABCDA",
        ["HTrap"]="ABCXxBXxCXxAXxBXxCXxAXxBXxCXxAXx",
        ["HShift"]="XxBXxCXxAXxBXxCXxAXxBXxCXxAXxABC",
        ["BudgetEdge"]="ABBAACCDDBBAACCDDBBAACCDDBBAABCD",
        ["LongMiss"]="ABCDABCC", ["LongCycle"]="ABCDABCDD",
        ["StableFirst"]="EEEEEEEEEEEEEEEEABCDABCDABCDABCD",
        ["StableLast"]="ABCDABCDABCDEEEEEEEEEEEEEEEEEEEE",
        ["FamilyLast"]="ABCDABCDABCDeeeeeeeeeeeeeeeeeeee",
        ["BothLast"]="AaBbCcDdAaBbEeEeEeEeEeEeEeEeEeEe",
        ["PlainLast"]="ABCDABCDABCDABCDXxXxXxXxXxXxXxXx",
        ["PlainFirst"]="XxXxXxXxXxXxXxXxABCDABCDABCDABCD",
        ["Burst"]="ABCDaaaaABCDaaaa", ["Grouped"]="AAAAAAAABBBBBBBBCCCCCCCCDDDDDDDD",
        ["RoundRobin"]="ABCD", ["Interleaved"]="AaBbCcDd", ["Noise"]="ABCDBBADACABADCDCBDBAACADADCBBCD",
        ["Skew"]="AAAABAAACAAADAAA", ["TrapTwo"]="ABBC", ["TrapFour"]="ABCDDA",
        ["LateSame"]="ABCDDDDDDDDDDDDDDDDDDDDDDDDDDDDD",
        ["LateOther"]="ABCDeeeeeeeeeeeeeeeeeeeeeeeeeeee"
    };
    internal static IRaiiGuard Create(char token) => token switch
    {
        'X'=>RaiiGuard.Defer(static ()=>{}), 'x'=>AsyncRaiiGuard.Defer(static ()=>default),
        _=>Depth.Create(1 << (char.ToUpperInvariant(token)-'A'),char.IsUpper(token))
    };
    internal static void Fill(IRaiiGuard[] items,string sequence)
    {
        for(int i=0;i<items.Length;i++)items[i]=Create(sequence[i%sequence.Length]);
    }
}

