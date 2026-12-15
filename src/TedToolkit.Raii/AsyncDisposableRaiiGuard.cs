// -----------------------------------------------------------------------
// <copyright file="AsyncDisposableRaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

using TedToolkit.Annotations.Ownership;

namespace TedToolkit.Raii;

/// <summary>
/// Wraps an <see cref="IAsyncDisposable"/> value in an <see cref="AsyncRaiiGuard"/> and clears its reference upon completion.
/// </summary>
/// <typeparam name="T">The asynchronously disposable type guarded by this instance.</typeparam>
internal sealed class AsyncDisposableRaiiGuard<T> : AsyncRaiiGuard
    where T : IAsyncDisposable
{
    [SuppressMessage(
        "Lifetime",
        "TAO009:Owned field not released",
        Justification = "AsyncRaiiGuard releases _disposable inside ExitAsync() rather than DisposeAsync().")]
    [Ownership(OwnershipKind.TRANSFERRED)]
    private T _disposable;

    /// <summary>
    /// Initializes a new instance of the <see cref="AsyncDisposableRaiiGuard{T}"/> class.
    /// </summary>
    /// <param name="disposable">The asynchronously disposable value whose ownership is transferred to this guard.</param>
    internal AsyncDisposableRaiiGuard([Ownership(OwnershipKind.TRANSFERRED)] T disposable)
    {
        _disposable = disposable;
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