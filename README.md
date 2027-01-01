# TedToolkit.Raii

Minimal, thread-safe, Native AOT-compatible synchronous (`RaiiGuard : IDisposable`), asynchronous (`AsyncRaiiGuard : IAsyncDisposable`), and weak-reference lifecycle tracking (`RaiiTracker : AsyncRaiiGuard`) primitives for modern .NET (`net8.0+`).

## Supported Frameworks

`net8.0`, `net9.0`, `net10.0`, `net11.0` (Native AOT and trimming compatible; depends on `TedToolkit.Annotations.Lifetime`).

## Quick Start

### Defer a callback

Use `using` or `await using` to run cleanup when the current scope exits. The guards run in reverse declaration order, including when an exception leaves the scope.

```csharp
using TedToolkit.Raii;

using var log = RaiiGuard.Defer(() => Console.WriteLine("Done"));
await using var flush = AsyncRaiiGuard.Defer(() => new ValueTask(stream.FlushAsync()));
```

Pass state explicitly with a static lambda to avoid a closure. The guard stores a copy of a value type or a reference to a reference type. A tuple can carry multiple arguments.

```csharp
await semaphore.WaitAsync();
using var release = RaiiGuard.Defer(semaphore, static s => s.Release());
await using var flush = AsyncRaiiGuard.Defer(stream, static s => new ValueTask(s.FlushAsync()));
```

Use `AsyncRaiiGuard.Defer` for asynchronous callbacks so disposal awaits the returned `ValueTask`. Both guards retain the callback and state for explicit retries after failure and clear them on success.

Each `Defer` overload defaults to `enableFinalizer: false`. Opt in with `RaiiGuard.Defer(cleanup, enableFinalizer: true)` only for short, thread-independent callbacks.

### Custom guards

Acquire the resource in a `static` factory method before constructing the guard (with a `private` constructor), and implement `Exit` / `ExitAsync` to release it:

### Asynchronous (`AsyncRaiiGuard`)

```csharp
using TedToolkit.Raii;

public sealed class SemaphoreGuard : AsyncRaiiGuard
{
    private readonly SemaphoreSlim _semaphore;

    private SemaphoreGuard(SemaphoreSlim semaphore) => _semaphore = semaphore;

    public static async ValueTask<SemaphoreGuard> EnterAsync(
        SemaphoreSlim semaphore,
        CancellationToken cancellationToken = default)
    {
        await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new SemaphoreGuard(semaphore);
    }

    protected override ValueTask ExitAsync()
    {
        _semaphore.Release();
        return ValueTask.CompletedTask;
    }
}

await using var guard = await SemaphoreGuard.EnterAsync(semaphore, cancellationToken);
```

### Synchronous (`RaiiGuard`)

```csharp
using TedToolkit.Raii;

public sealed class LockGuard : RaiiGuard
{
    private readonly SemaphoreSlim _semaphore;

    private LockGuard(SemaphoreSlim semaphore) => _semaphore = semaphore;

    public static LockGuard Enter(SemaphoreSlim semaphore)
    {
        semaphore.Wait();
        return new LockGuard(semaphore);
    }

    protected override void Exit() => _semaphore.Release();
}

using var guard = LockGuard.Enter(semaphore);
```

### Wrapping Existing Disposables (`RaiiGuard.From<T>` / `AsyncRaiiGuard.From<T>`)

When you already have an `IDisposable` or `IAsyncDisposable` value and want `RaiiGuard` / `AsyncRaiiGuard` thread-safe single-disposal semantics without writing a custom subclass, use `From<T>`. It returns a `RaiiGuard<T>` or `AsyncRaiiGuard<T>` exposing the borrowed resource via `.Value` while active, clearing the stored reference upon successful disposal, and throwing `ObjectDisposedException` once disposing or disposed:

```csharp
using var syncGuard = RaiiGuard.From(new MemoryStream());
await using var asyncGuard = AsyncRaiiGuard.From(new MemoryStream());

var length = syncGuard.Value.Length;
```

### Lifecycle Tracking (`RaiiTracker`)

Use `RaiiTracker` (`AsyncRaiiGuard`) to weakly track multiple `RaiiGuard` and `AsyncRaiiGuard` instances without taking ownership and dispose any surviving active guards in LIFO order:

```csharp
using TedToolkit.Raii;

await using var tracker = new RaiiTracker();
using var syncGuard = RaiiGuard.From(new MemoryStream());
await using var asyncGuard = AsyncRaiiGuard.From(new MemoryStream());

tracker.Track(syncGuard);
tracker.Track(asyncGuard);
```

For existing groups, `TrackRange(syncGuard, asyncGuard)` registers synchronous and asynchronous guards in order. Pass an existing `IRaiiGuard[]` or `ReadOnlySpan<IRaiiGuard>` directly. The expanded argument form needs C# 13 or later. Prefer `Track` for a single guard.

`TryTrackRange(guards, out var processedCount)` returns false when the tracker stops accepting guards. The processed prefix includes self and already disposed elements. An empty range succeeds, even after disposal. Null elements and objects outside the two guard hierarchies throw when encountered. The accepted prefix survives exceptions. Other threads can register between chunks. Keep inputs stable while registering and retain strong references through cleanup. Creating multiple guards as arguments evaluates them all before registration starts.

`TrackRange` and `TryTrackRange` hold the lock for up to 32 inputs at a time. Pass the whole batch in one call. The tracker checks for reusable slots before growing beyond its primary array. A pending asynchronous cleanup can still fail, so the scan retains its weak registration until cleanup succeeds or the guard is collected.

The JIT path remembers up to two validated, non-collectible types within a chunk. Native AOT checks each element directly. Both paths read each guard's current disposal state and honor custom implementations of `IRaiiGuard.IsDisposed`.

### Register a batch and verify cleanup order

The same public methods work with JIT and Native AOT. In C# 13 or later you can pass individual guards directly. This example records `2,1` when the tracker leaves the inner scope. Both guards stay strongly referenced by their outer `using` declarations. Their later disposal is idempotent.

```csharp
using TedToolkit.Raii;

List<int> trace = [];
using var first = RaiiGuard.Defer(trace, static list => list.Add(1));
await using var second = AsyncRaiiGuard.Defer(trace, static async list =>
{
    await Task.Yield();
    list.Add(2);
});

await using (var tracker = new RaiiTracker(enableFinalizer: false))
{
    tracker.TrackRange(first, second);
}

Console.WriteLine(string.Join(",", trace)); // 2,1
```

For an existing array, replace the registration line with `tracker.TrackRange(items)`. To handle concurrent disposal without an `ObjectDisposedException`, use the following inside the same block instead.

```csharp
IRaiiGuard[] items = [first, second];
if (!tracker.TryTrackRange(items.AsSpan(), out var processedCount))
{
    Console.WriteLine($"Accepted {processedCount} of {items.Length}");
}
```

Only use one registration form per batch unless duplicates are intentional. Keep strong references to every guard until cleanup completes. Invalid elements still throw. Native AOT needs no separate registration API or reflection configuration for these calls.

#### Tracker as a field

When an `AsyncRaiiGuard` subclass owns dependent tracked guards, compose `RaiiTracker` as a field and dispose it inside `ExitAsync()`:

```csharp
public sealed class SessionGuard : AsyncRaiiGuard
{
    private readonly RaiiTracker _tracker = new();

    private SessionGuard() { }

    public static SessionGuard Enter() => new();

    public RaiiGuard<MemoryStream> OpenBuffer()
    {
        var guard = RaiiGuard.From(new MemoryStream());
        _tracker.Track(guard);
        return guard;
    }

    protected override async ValueTask ExitAsync()
    {
        await _tracker.DisposeAsync().ConfigureAwait(false);
        // Release the session's own resources afterward.
    }
}
```

## Configuring finalizer fallback

Custom guards, `From<T>` and `RaiiTracker` enable fallback by default. Pass `enableFinalizer: false` when cleanup must happen on a specific thread or could block the finalizer thread.

```csharp
using var sync = RaiiGuard.From(resource, enableFinalizer: false);
await using var asyncGuard = AsyncRaiiGuard.From(asyncResource, enableFinalizer: false);
await using var tracker = new RaiiTracker(enableFinalizer: false);
```

In a custom `RaiiGuard` or `AsyncRaiiGuard`, call `: base(enableFinalizer: false)` from the constructor. This calls `GC.SuppressFinalize(this)` for the entire instance, including any derived finalizer. Explicit disposal and retries still work.

Fallback timing is unpredictable. Asynchronous fallback blocks the finalizer thread until cleanup completes. A tracker and its children have independent settings. A tracker can still call a child's disposal method even if that child's own finalizer is disabled.

A custom guard can implement `IRaiiGuard.IsDisposed` explicitly. If its getter starts disposing the tracker, a live item that could not be registered is excluded from `processedCount`. The `Try` methods return false and the throwing methods raise `ObjectDisposedException`. Self references and items already reported disposed still count as processed.

During cleanup a throwing getter is treated like a failed disposal. The tracker continues in reverse registration order and reports the original exception, or an `AggregateException` for several failures. It keeps one weak registration per failed guard for a later `DisposeAsync()`. A retry reads the guard state again. Keep a strong reference to each guard you want to retry.

The tracker owns one short weak handle per registration (`WeakGCHandle<IRaiiGuard>` on .NET 10 and later, `GCHandleType.Weak` on .NET 8 and 9). Tracking does not extend the guard's lifetime. After a failed cleanup attempt only failed registrations remain active. Each participating thread can cache one primary array of up to 32 weak handles. Additional registrations use a separate overflow array. Returning the primary array clears all targets, even after a larger batch. Overflow arrays and surplus primary arrays are never cached. For deterministic LIFO cleanup, retain the guards and explicitly dispose the tracker.

The `enableFinalizer` setting controls whether the tracker's own finalizer attempts to dispose surviving guards. An outer guard can still call `DisposeAsync()` on a tracker with fallback disabled. The internal handle storage has a separate critical finalizer that only frees outstanding handles.

## Safety Guarantees

- **No object constructed on enter failure**: Because `Enter` / `EnterAsync` is `static`, failing or canceling acquisition never even constructs a guard instance.
- **Thread-safe disposal**: Each guard runs one cleanup attempt at a time. A successful attempt completes disposal.
- **Synchronous disposal** waits for cleanup before returning. Re-entrant calls on the cleanup thread return immediately.
- **Shared asynchronous disposal**: Concurrent `DisposeAsync()` callers await the same attempt and observe its result. Re-entrant calls in the execution context flowing from `ExitAsync()` complete immediately to avoid awaiting their own cleanup.
- **Retryable exit on failure**: If `Exit` / `ExitAsync` throws, `IsDisposed` remains `false` so disposal can be retried.
- **Finalizer fallback** applies only if disposal was never attempted. An explicit disposal attempt suppresses finalization even if cleanup fails. Finalizers suppress cleanup exceptions.
- **Common contract**: Both guards implement `IRaiiGuard` (`bool IsDisposed { get; }`), and `RaiiGuard<T>` / `AsyncRaiiGuard<T>` implement the covariant `IRaiiGuard<out T> : IRaiiGuard` (`T Value { get; }`).
- **Protected lifecycle state**: Derived guards can inspect `protected RaiiGuardState State` (`Active`, `Disposing`, `Disposed`) and call `ThrowIfDisposed()` or `ThrowIfDisposingOrDisposed()` to guard operations once cleanup begins.
- **Weak-reference LIFO tracking (`RaiiTracker`)**: `Track(...)` and `TryTrack(...)` track guards without taking ownership or pinning them in memory, compact dead/disposed entries automatically, dispose surviving active guards in LIFO order, aggregate multiple failures into `AggregateException` while allowing retries, and reject late tracking once disposal starts (`Track` throws `ObjectDisposedException`; `TryTrack` returns `false`).
- **Compile-time lifetime contracts (`TedToolkit.Annotations.Lifetime`)**: `From<T>` transfers ownership via `[Owned]`, `IRaiiGuard<T>.Value` exposes a non-lexical borrow via `[Borrow]`, and `Exit()` / `ExitAsync()` are marked `[Release]` so derived guards' `[Owned]` members are verified at compile time.

## Build & Test

```shell
dotnet build TedToolkit.Raii.slnx -c Release
dotnet run --project tests/TedToolkit.Raii.Tests/TedToolkit.Raii.Tests.csproj -c Release
```

On a cache miss the first live item can reserve space for the remaining part of its 32-item chunk. A cache hit reuses the weak handle without maintaining a separate countdown. The tracker reads guards in order. Skipped items, exceptions and callbacks can shorten the batch. Cleanup trims unused speculative capacity before returning the array to the thread cache. For thousands of items, budget for synchronous release of every overflow handle.

Native AOT recognizes the two sealed types used by ordinary synchronous and asynchronous `Defer`. Custom guards keep their own `IRaiiGuard.IsDisposed` behavior. Callers use the same overloads on JIT and Native AOT. See [polymorphic scans and input transitions](benchmarks/RaiiTracker/ScanDispatch/README.md), [bulk registration and compaction](benchmarks/RaiiTracker/BulkScan/README.md), [C6 on performance and efficiency cores](benchmarks/RaiiTracker/BranchLayout/README.md), [shared registration and the seven-baseline comparison](benchmarks/RaiiTracker/RangeDispatch/README.md), [hot registration and code layout](benchmarks/RaiiTracker/Footprint/README.md), [overflow, compaction and concurrent registration](benchmarks/RaiiTracker/Spill/README.md), [hot registration and API comparisons](benchmarks/RaiiTracker/HotRange/README.md), [first registration, polymorphic input and safe slot reuse](benchmarks/RaiiTracker/SlotReuse/README.md), [cache sizing](benchmarks/RaiiTracker/HintLayout/README.md) and [disposal by size](benchmarks/RaiiTracker/LifetimeCost/README.md).

The [recovery study](benchmarks/RaiiTracker/Recovery/README.md) covers reentrant disposal, retries and weak handle reuse. See the [lifecycle results](benchmarks/RaiiTracker/Recovery/Results/LifecycleSummary.csv), [batch timings](benchmarks/RaiiTracker/Recovery/Results/Direct.csv) and [offline report](benchmarks/RaiiTracker/Recovery/Results/Report.html).

The [previous batch implementation](benchmarks/RaiiTracker/TailCheck/README.md) shares weak handle reuse across JIT and Native AOT. See the [paired comparisons](benchmarks/RaiiTracker/TailCheck/Results/Direct.csv), [offline report](benchmarks/RaiiTracker/TailCheck/Results/Report.html) and [candidate screen](benchmarks/RaiiTracker/TailCost/README.md).

The [original Duo comparison](benchmarks/RaiiTracker/ReleaseCheck/README.md) covers the 7b42dc2 batch loop. See [results by runtime](benchmarks/RaiiTracker/ReleaseCheck/Results/Report.html), [cost by type count](benchmarks/RaiiTracker/ReleaseCheck/Results/Diversity.csv) and the [candidate screen](benchmarks/RaiiTracker/AdmissionCost/README.md). Earlier studies use the original B32 as their control.

The [T4 and V1 follow-up](benchmarks/RaiiTracker/ExitPolicy/README.md) tests a fixed AOT fallback, earlier exit and a separate suffix. See the [offline results](benchmarks/RaiiTracker/ExitPolicy/Results/Report.html) and [rankings](benchmarks/RaiiTracker/ExitPolicy/Results/Ranking.md).

The [type specialization study](benchmarks/RaiiTracker/Specialization/README.md) compares 46 strategies on 171 inputs, including periodic sequences and mismatched PGO training. See the [offline explorer](benchmarks/RaiiTracker/Specialization/Results/Report.html), [rankings](benchmarks/RaiiTracker/Specialization/Results/Ranking.md) and [per-element repeat evidence](benchmarks/RaiiTracker/Specialization/Results/Repeated.csv).

The [loop layout study](benchmarks/RaiiTracker/LoopLayout/README.md) compares TrackRange and three TryTrackRange scenarios under matched and mismatched PGO training. Explore the [offline results](benchmarks/RaiiTracker/LoopLayout/Results/Report.html) and [rankings](benchmarks/RaiiTracker/LoopLayout/Results/Ranking.md).

The [managed type cache study](benchmarks/RaiiTracker/Transitions/README.md) compares holding the first type, reseeding, independent family budgets and a cache-free Native AOT branch. See the [interactive results](benchmarks/RaiiTracker/Transitions/Results/Report.html) and [isolated GetType costs](benchmarks/RaiiTracker/Transitions/Results/TypeCostSummary.csv).

The [cache admission study](benchmarks/RaiiTracker/Admission/README.md) tests collectible loaders, type diversity and changes after a cache conflict. The [offline comparison](benchmarks/RaiiTracker/Admission/Results/Report.html) covers both GC modes, JIT with and without PGO, and Native AOT.

The [U–Y dispatch study](benchmarks/RaiiTracker/Routing/README.md) compares 26 validation strategies with six controls. See [results by GC, PGO and input](benchmarks/RaiiTracker/Routing/Results/Report.html), [executed comparisons](benchmarks/RaiiTracker/Routing/Results/Instructions.csv) and [the runtime version control](benchmarks/RaiiTracker/Routing/Results/PreflightSummary.csv). All experimental code stays outside the package.

The [adaptive validation study](benchmarks/RaiiTracker/Adaptive/README.md) compares 47 Q, R, S and T variants against B32, L2, N4.2 and P3. Explore [periodic inputs and distribution changes](benchmarks/RaiiTracker/Adaptive/Results/Report.html), [worst-case search](benchmarks/RaiiTracker/Adaptive/Results/Search.csv) and the [GetType memory control](benchmarks/RaiiTracker/Adaptive/Results/Prime.csv).

The [N1–N5 study](benchmarks/RaiiTracker/Reuse/README.md) compares [inheritance depth and type diversity](benchmarks/RaiiTracker/Reuse/Results/Report.html), [repeated type comparisons](benchmarks/RaiiTracker/Reuse/Results/Duplicates.csv) and [independent AOT working sets](benchmarks/RaiiTracker/Reuse/Results/SoloMemory.csv).

The [M1–M5 study](benchmarks/RaiiTracker/Shared/README.md) measures shared interface calls, [executed type comparisons](benchmarks/RaiiTracker/Shared/Results/TypeCounts.csv) and [isolated Native AOT memory](benchmarks/RaiiTracker/Shared/Results/SoloMemory.csv).

The [combined K1, K3 and I4.1 study](benchmarks/RaiiTracker/Joined/README.md) isolates the effects of split validation and Add inlining, including [four dedicated writers](benchmarks/RaiiTracker/Joined/Results/Writers.csv) and an [interactive training grid](benchmarks/RaiiTracker/Joined/Results/Report.html).

The [I1–K7 study](benchmarks/RaiiTracker/Inlining/README.md) compares inlining, mismatched training, machine code and working set. Select a policy in the [interactive grid](benchmarks/RaiiTracker/Inlining/Results/Report.html) or read the [full tables](benchmarks/RaiiTracker/Inlining/Results/Report.md).

The [H1–H5, B-X04 and Z1–Z3 experiments](benchmarks/RaiiTracker/ProbePolicy/README.md) compare periodic inputs, adversarial arrangements, machine code and working set. Explore the [heatmap](benchmarks/RaiiTracker/ProbePolicy/Results/Report.html) or the [detailed tables](benchmarks/RaiiTracker/ProbePolicy/Results/Report.md).

The [G1–G5 experiments](benchmarks/RaiiTracker/HotPath/README.md) compare registration, full lifecycle, code size and measured working set. Explore the [offline comparison](benchmarks/RaiiTracker/HotPath/Results/Report.html) or the [full results](benchmarks/RaiiTracker/HotPath/Results/Report.md).

The [F1–F5 study](benchmarks/RaiiTracker/Fallback/README.md) compares hit rates, ordering and weak lifetimes across JIT and Native AOT. Open the [offline heatmap](benchmarks/RaiiTracker/Fallback/Results/Fallback.html) locally to inspect individual configurations.

See the [validation and Native AOT experiments](benchmarks/RaiiTracker/Validation/README.md) for the JIT, PGO, GC and published executable checks. The [runnable sample](benchmarks/RaiiTracker/Validation/Smoke/Program.cs) references the production library directly.

See [batch registration results](benchmarks/RaiiTracker/Batch/README.md) for chunk sizes, input costs and concurrent writers. See the [BenchmarkDotNet synchronization experiments](benchmarks/RaiiTracker/Sync/README.md) for the atomic and adaptive tracker comparisons.

Reproduce the [RaiiTracker benchmarks and lifetime checks](benchmarks/RaiiTracker/README.md) to compare registration, disposal, allocation and parallel throughput across .NET versions and GC modes.
