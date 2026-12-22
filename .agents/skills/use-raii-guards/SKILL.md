---
name: use-raii-guards
description: >-
  Use TedToolkit.Raii for synchronous RaiiGuard, asynchronous AsyncRaiiGuard, From<T> disposable wrappers, or weak-reference LIFO tracking with RaiiTracker.
---

# Use RAII Guards

Choose the narrowest RAII primitive for the resource lifetime: subclass `RaiiGuard` or `AsyncRaiiGuard` for custom acquisition, use `From<T>` to wrap existing disposables, and compose `RaiiTracker` to track dependent guards.

## Workflow

- Subclass `RaiiGuard` (sync) or `AsyncRaiiGuard` (async) when acquiring a custom resource: keep constructors non-public, acquire in a `static` `Enter` / `EnterAsync` factory before constructing, release in `Exit` / `ExitAsync` (marked `[Release]` so `[Owned]` fields on subclasses are verified by `TedToolkit.Annotations.Lifetime`), and guard active operations with `State`, `ThrowIfDisposed()`, or `ThrowIfDisposingOrDisposed()`.
- Wrap existing `IDisposable` / `IAsyncDisposable` values (class or struct) with `RaiiGuard.From<T>` / `AsyncRaiiGuard.From<T>` instead of writing a custom wrapper class; ownership transfers to the returned `RaiiGuard<T>` / `AsyncRaiiGuard<T>` (`[Owned]`), which implements the covariant `IRaiiGuard<out T>` (`IRaiiGuard`) contract, exposes the borrowed resource via `.Value` (`[Borrow]`) while active, and clears its reference upon successful disposal.
- Compose `RaiiTracker` (`AsyncRaiiGuard`) when an owner tracks multiple dependent guards for weak-reference LIFO cleanup: callers retain primary ownership and strong references; use `Track(...)` on normal paths and `TryTrack(...)` on concurrent disposal races.
- Inside a custom `AsyncRaiiGuard`, hold a `private readonly RaiiTracker _tracker = new();` field and `await _tracker.DisposeAsync().ConfigureAwait(false)` inside `ExitAsync()` rather than introducing extra tracking base classes.

## Examples

### Wrap existing disposables

```csharp
using TedToolkit.Raii;

using var syncGuard = RaiiGuard.From(new MemoryStream());
await using var asyncGuard = AsyncRaiiGuard.From(new MemoryStream());
```

### Track dependent guards with `RaiiTracker`

```csharp
using TedToolkit.Raii;

await using var tracker = new RaiiTracker();
using var syncGuard = RaiiGuard.From(new MemoryStream());
await using var asyncGuard = AsyncRaiiGuard.From(new MemoryStream());

tracker.Track(syncGuard);
if (!tracker.TryTrack(asyncGuard))
{
    await asyncGuard.DisposeAsync();
}
```

### Compose `RaiiTracker` inside `AsyncRaiiGuard`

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

## Check the result

Verify at-most-once disposal, failure retry semantics, and `State` / `ObjectDisposedException` behavior during disposal. When using `RaiiTracker`, verify LIFO teardown order, weak-reference collectability, and that late `Track` / `TryTrack` calls are rejected once `Disposing` begins.