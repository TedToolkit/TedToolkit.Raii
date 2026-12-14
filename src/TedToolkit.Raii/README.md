# TedToolkit.Raii

Minimal, thread-safe, Native AOT-compatible synchronous (`RaiiGuard : IDisposable`) and asynchronous (`AsyncRaiiGuard : IAsyncDisposable`) RAII base classes for modern .NET (`net8.0+`).

## Supported Frameworks

`net8.0`, `net9.0`, `net10.0` (Native AOT and trimming compatible, zero runtime dependencies).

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

## Safety Guarantees

- **No object constructed on enter failure**: Because `Enter` / `EnterAsync` is `static`, failing or canceling acquisition never even constructs a guard instance.
- **Thread-safe disposal**: Each guard runs one cleanup attempt at a time. A successful attempt completes disposal.
- **Synchronous disposal** waits for cleanup before returning. Re-entrant calls on the cleanup thread return immediately.
- **Shared asynchronous disposal**: Concurrent `DisposeAsync()` callers await the same attempt and observe its result. Re-entrant calls in the execution context flowing from `ExitAsync()` complete immediately to avoid awaiting their own cleanup.
- **Retryable exit on failure**: If `Exit` / `ExitAsync` throws, `IsDisposed` remains `false` so disposal can be retried.
- **Finalizer fallback**: Both `RaiiGuard` and `AsyncRaiiGuard` provide a finalizer as a last-resort safeguard if disposal is forgotten (suppressed automatically on normal disposal via `GC.SuppressFinalize`).
- **Common contract**: Both guards implement `IRaiiGuard` (`bool IsDisposed { get; }`).
- **Protected lifecycle state**: Derived guards can inspect `protected RaiiGuardState State` (`Active`, `Disposing`, `Disposed`) and call `ThrowIfDisposed()` or `ThrowIfDisposingOrDisposed()` to guard operations once cleanup begins.

## Build & Test

```shell
dotnet build TedToolkit.Raii.slnx -c Release
dotnet run --project tests/TedToolkit.Raii.Tests/TedToolkit.Raii.Tests.csproj -c Release
```
