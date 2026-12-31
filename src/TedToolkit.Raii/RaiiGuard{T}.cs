// -----------------------------------------------------------------------
// <copyright file="RaiiGuard{T}.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

using TedToolkit.Annotations.Lifetime;

namespace TedToolkit.Raii;

/// <summary>
/// Represents a <see cref="RaiiGuard"/> that owns an <see cref="IDisposable"/> value, exposes it via <see cref="Value"/> while active, and clears its reference upon completion.
/// </summary>
/// <typeparam name="T">The disposable type guarded by this instance.</typeparam>
public sealed class RaiiGuard<T> : RaiiGuard, IRaiiGuard<T>
    where T : IDisposable
{
    private T _disposable;

    /// <summary>
    /// Initializes a new instance of the <see cref="RaiiGuard{T}"/> class.
    /// </summary>
    /// <param name="disposable">The disposable value whose ownership is transferred to this guard.</param>
    /// <param name="enableFinalizer">Allow fallback cleanup if disposal is never attempted.</param>
    internal RaiiGuard([Owned] T disposable, bool enableFinalizer)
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
    /// Disposes the wrapped value and clears its reference once disposal succeeds.
    /// </summary>
    protected override void Exit()
    {
        _disposable.Dispose();
        _disposable = default!;
    }
}