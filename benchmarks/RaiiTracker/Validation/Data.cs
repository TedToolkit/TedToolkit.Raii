using TedToolkit.Raii;

internal delegate void Register(AsyncRaiiGuard owner, Data x);

internal sealed partial class Data(string shape, int n)
{
    internal readonly IRaiiGuard[] Items = new IRaiiGuard[n];
    internal readonly RaiiGuardEntry[] Typed = new RaiiGuardEntry[n];
    internal readonly RaiiGuard[] S = new RaiiGuard[n];
    internal readonly AsyncRaiiGuard[] A = new AsyncRaiiGuard[n];
    internal readonly bool Direct = shape is "Sync" or "Async" or "Mixed";
    internal Register Select(Policy p) => Calls.Select(p, Direct ? shape : "Array", Direct ? n : 0);
    private readonly int diversity = shape.StartsWith("Types", StringComparison.Ordinal) ? int.Parse(shape[5..]) : 0;
    private sealed class Custom<T> : RaiiGuard { protected override void Exit() { } }
    private sealed class Resource : IDisposable, IAsyncDisposable
    {
        public void Dispose() { }
        public ValueTask DisposeAsync() => default;
    }
    // Statically root all closed types for Native AOT. No Activator or dynamic generics.
    private static RaiiGuard CustomAt(int index) => index switch
    {
        0 => new Custom<int>(),
        1 => new Custom<long>(),
        2 => new Custom<float>(),
        3 => new Custom<double>(),
        4 => new Custom<bool>(),
        5 => new Custom<byte>(),
        6 => new Custom<short>(),
        7 => new Custom<uint>(),
        8 => new Custom<ulong>(),
        9 => new Custom<ushort>(),
        10 => new Custom<sbyte>(),
        11 => new Custom<char>(),
        12 => new Custom<string>(),
        13 => new Custom<object>(),
        14 => new Custom<Guid>(),
        15 => new Custom<DateTime>(),
        16 => new Custom<TimeSpan>(),
        17 => new Custom<decimal>(),
        18 => new Custom<DateTimeOffset>(),
        19 => new Custom<Version>(),
        20 => new Custom<int[]>(),
        21 => new Custom<byte[]>(),
        22 => new Custom<long[]>(),
        23 => new Custom<uint[]>(),
        24 => new Custom<Guid[]>(),
        25 => new Custom<string[]>(),
        26 => new Custom<object[]>(),
        27 => new Custom<Uri>(),
        28 => new Custom<Exception>(),
        29 => new Custom<Task>(),
        30 => new Custom<ValueTask>(),
        31 => new Custom<MemoryStream>(),
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    internal void Prepare(bool typed = false)
    {
        uint seed = 139;
        for (int i = 0; i < n; i++)
        {
            seed = unchecked(seed * 1664525 + 1013904223);
            bool sync = shape switch
            {
                "Sync" => true,
                "Async" => false,
                "Grouped" => i < n / 2,
                "Random" => (seed >> 31) == 0,
                _ => (i & 1) == 0
            };
            if (diversity != 0 || sync)
            {
                Items[i] = S[i] = diversity != 0 ? CustomAt(i % diversity) : shape switch
                {
                    "State" => RaiiGuard.Defer(i, static _ => { }),
                    "From" => RaiiGuard.From(new Resource(), false),
                    _ => RaiiGuard.Defer(static () => { })
                };
                if (typed) Typed[i] = S[i];
            }
            else
            {
                Items[i] = A[i] = shape switch
                {
                    "State" => AsyncRaiiGuard.Defer(i, static _ => default),
                    "From" => AsyncRaiiGuard.From(new Resource(), false),
                    _ => AsyncRaiiGuard.Defer(static () => default)
                };
                if (typed) Typed[i] = A[i];
            }
        }
    }

    internal void Verify()
    {
        foreach (var guard in Items)
            if (!guard.IsDisposed) throw new Exception("Missing cleanup");
    }
}
