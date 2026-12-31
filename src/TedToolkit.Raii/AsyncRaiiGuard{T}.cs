// -----------------------------------------------------------------------
// <copyright file="AsyncRaiiGuard{T}.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

using TedToolkit.Annotations.Lifetime;

namespace TedToolkit.Raii;

/// <summary>
/// Represents an <see cref="AsyncRaiiGuard"/> that owns an <see cref="IAsyncDisposable"/> value, exposes it via <see cref="Value"/> while active, and clears its reference upon completion.
/// </summary>
/// <typeparam name="T">The asynchronously disposable type guarded by this instance.</typeparam>
public sealed class AsyncRaiiGuard<T> : AsyncRaiiGuard, IRaiiGuard<T>
    where T : IAsyncDisposable
{
    private T _disposable;

    /// <summary>
    /// Initializes a new instance of the <see cref="AsyncRaiiGuard{T}"/> class.
    /// </summary>
    /// <param name="disposable">The asynchronously disposable value whose ownership is transferred to this guard.</param>
    /// <param name="enableFinalizer">Allow fallback cleanup if disposal is never attempted.</param>
    internal AsyncRaiiGuard([Owned] T disposable, bool enableFinalizer)
        : base(enableFinalizer)
    {
        _disposable = disposable;
    }

    /// <inheritdoc />
    public T Value
    {
        get
        {
            ThrowIfDisposingOrDisposed();
            var value = _disposable;
            if (!typeof(T).IsValueType)
            {
                ObjectDisposedException.ThrowIf(Unsafe.As<T, object?>(ref value) is null, this);
            }

            ThrowIfDisposingOrDisposed();
            return value;
        }
    }

    /// <summary>
    /// Asynchronously disposes the wrapped value and clears its reference once disposal succeeds.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous disposal operation.</returns>
    protected override async ValueTask ExitAsync()
    {
        await _disposable.DisposeAsync().ConfigureAwait(false);
        _disposable = default!;
    }
}