using TedToolkit.Raii;

// One edge is one subclass between the provided guard base and the measured type.
// Concrete, statically rooted classes make the shape identical on JIT and Native AOT.
internal static class Depth
{
    private class S1 : RaiiGuard { internal S1() : base(false) { } protected override void Exit() { } }
    private class A1 : AsyncRaiiGuard { internal A1() : base(false) { } protected override ValueTask ExitAsync() => default; }
    private class S2 : S1 { }
    private class A2 : A1 { }
    private class S3 : S2 { }
    private class A3 : A2 { }
    private class S4 : S3 { }
    private class A4 : A3 { }
    private class S5 : S4 { }
    private class A5 : A4 { }
    private class S6 : S5 { }
    private class A6 : A5 { }
    private class S7 : S6 { }
    private class A7 : A6 { }
    private class S8 : S7 { }
    private class A8 : A7 { }
    private class S9 : S8 { }
    private class A9 : A8 { }
    private class S10 : S9 { }
    private class A10 : A9 { }
    private class S11 : S10 { }
    private class A11 : A10 { }
    private class S12 : S11 { }
    private class A12 : A11 { }
    private class S13 : S12 { }
    private class A13 : A12 { }
    private class S14 : S13 { }
    private class A14 : A13 { }
    private class S15 : S14 { }
    private class A15 : A14 { }
    private class S16 : S15 { }
    private class A16 : A15 { }
    internal static IRaiiGuard Create(int depth,bool sync) => depth switch
    {
        1 => sync ? new S1() : new A1(),
        2 => sync ? new S2() : new A2(),
        4 => sync ? new S4() : new A4(),
        8 => sync ? new S8() : new A8(),
        16 => sync ? new S16() : new A16(),
        _ => throw new ArgumentOutOfRangeException(nameof(depth))
    };
}

