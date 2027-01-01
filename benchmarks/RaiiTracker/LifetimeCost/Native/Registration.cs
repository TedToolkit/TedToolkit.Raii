using System.Diagnostics;
using TedToolkit.Raii;

// Same input factory, reentrant getter and postconditions as the original 28-cell grid.
internal delegate void Register(AsyncRaiiGuard owner, Data data);
internal sealed class Data(string shape, int n)
{
    internal Register Select(Policy id)
    {
        var call = Dispatch.Select(id, Api.Track);
        return (owner, data) => call(owner, data.Items);
    }
    internal readonly IRaiiGuard[] Items = new IRaiiGuard[n];
    internal void Prepare()
    {
        if (shape != "Plain") throw new ArgumentException(shape);
        for (int i = 0; i < n; i++)
            Items[i] = (i & 1) == 0 ? RaiiGuard.Defer(static () => {}) : AsyncRaiiGuard.Defer(static () => default);
    }
    internal void Verify()
    {
        foreach (var item in Items)
            if (!item.IsDisposed) throw new Exception("Leaked guard");
    }
}

public sealed class Registration
{
    public const int N = 128;
    readonly AsyncRaiiGuard[] owners = new AsyncRaiiGuard[N];
    readonly Data[] data = new Data[N];
    readonly int[] counts = new int[N];
    readonly Cases.Input input;
    readonly Api api;
    readonly Policy policy;
    readonly Entry entry;

    public Registration(string name, string candidate)
    {
        var parts = name.Split('_');
        input = new(parts[1]);
        api = Enum.Parse<Api>(parts[0]);
        policy = Enum.Parse<Policy>(candidate);
        entry = Dispatch.Select(policy, api);
        for (int j = 0; j < N; j++) data[j] = input.Create();
    }

    public (long Ticks, long Bytes) Block()
    {
        for (int j = 0; j < N; j++)
        {
            owners[j] = Calls.Owner(policy, true);
            input.Fill(data[j]);
            ApiGrid.Prepare(owners[j], data[j], api);
        }
        long allocation = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int j = 0; j < N; j++) counts[j] = entry(owners[j], data[j].Items);
        long ticks = Stopwatch.GetTimestamp() - start;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocation;
        for (int j = 0; j < N; j++) ApiGrid.Finish(owners[j], data[j], api, counts[j]);
        return (ticks, bytes);
    }
}
