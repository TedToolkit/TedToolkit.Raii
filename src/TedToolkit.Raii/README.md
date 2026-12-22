# TedToolkit.Raii

Minimal, thread-safe, Native AOT-compatible synchronous (`RaiiGuard : IDisposable`), asynchronous (`AsyncRaiiGuard : IAsyncDisposable`), and weak-reference lifecycle tracking (`RaiiTracker : AsyncRaiiGuard`) primitives for modern .NET (`net8.0+`).

## Supported Frameworks

`net8.0`, `net9.0`, `net10.0`, `net11.0` (Native AOT and trimming compatible; depends on `TedToolkit.Annotations.Lifetime`).

## Quick Start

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

## Safety Guarantees

- **No object constructed on enter failure**: Because `Enter` / `EnterAsync` is `static`, failing or canceling acquisition never even constructs a guard instance.
- **Thread-safe disposal**: Each guard runs one cleanup attempt at a time. A successful attempt completes disposal.
- **Synchronous disposal** waits for cleanup before returning. Re-entrant calls on the cleanup thread return immediately.
- **Shared asynchronous disposal**: Concurrent `DisposeAsync()` callers await the same attempt and observe its result. Re-entrant calls in the execution context flowing from `ExitAsync()` complete immediately to avoid awaiting their own cleanup.
- **Retryable exit on failure**: If `Exit` / `ExitAsync` throws, `IsDisposed` remains `false` so disposal can be retried.
- **Finalizer fallback**: Both `RaiiGuard` and `AsyncRaiiGuard` provide a finalizer as a last-resort safeguard if disposal is never attempted. Explicit disposal attempts suppress finalization via `GC.SuppressFinalize` even when `Exit` / `ExitAsync` throws (while still allowing explicit retries), and finalizers catch and suppress cleanup exceptions so they never terminate the process.
- **Common contract**: Both guards implement `IRaiiGuard` (`bool IsDisposed { get; }`), and `RaiiGuard<T>` / `AsyncRaiiGuard<T>` implement the covariant `IRaiiGuard<out T> : IRaiiGuard` (`T Value { get; }`).
- **Protected lifecycle state**: Derived guards can inspect `protected RaiiGuardState State` (`Active`, `Disposing`, `Disposed`) and call `ThrowIfDisposed()` or `ThrowIfDisposingOrDisposed()` to guard operations once cleanup begins.
- **Weak-reference LIFO tracking (`RaiiTracker`)**: `Track(...)` and `TryTrack(...)` track guards without taking ownership or pinning them in memory, compact dead/disposed entries automatically, dispose surviving active guards in LIFO order, aggregate multiple failures into `AggregateException` while allowing retries, and reject late tracking once disposal starts (`Track` throws `ObjectDisposedException`; `TryTrack` returns `false`).
- **Compile-time lifetime contracts (`TedToolkit.Annotations.Lifetime`)**: `From<T>` transfers ownership via `[Owned]`, `IRaiiGuard<T>.Value` exposes a non-lexical borrow via `[Borrow]`, and `Exit()` / `ExitAsync()` are marked `[Release]` so derived guards' `[Owned]` members are verified at compile time.

## Build & Test

```shell
dotnet build TedToolkit.Raii.slnx -c Release
dotnet run --project tests/TedToolkit.Raii.Tests/TedToolkit.Raii.Tests.csproj -c Release
```
