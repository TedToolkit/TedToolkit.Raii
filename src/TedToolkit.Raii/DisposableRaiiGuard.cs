// -----------------------------------------------------------------------
// <copyright file="DisposableRaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

using TedToolkit.Annotations.Ownership;

namespace TedToolkit.Raii;

/// <summary>
/// Wraps an <see cref="IDisposable"/> value in a <see cref="RaiiGuard"/> and clears its reference upon completion.
/// </summary>
/// <typeparam name="T">The disposable type guarded by this instance.</typeparam>
internal sealed class DisposableRaiiGuard<T> : RaiiGuard
    where T : IDisposable
{
    [SuppressMessage(
        "Lifetime",
        "TAO009:Owned field not released",
        Justification = "RaiiGuard releases _disposable inside Exit() rather than Dispose().")]
    [Ownership(OwnershipKind.TRANSFERRED)]
    private T _disposable;

    /// <summary>
    /// Initializes a new instance of the <see cref="DisposableRaiiGuard{T}"/> class.
    /// </summary>
    /// <param name="disposable">The disposable value whose ownership is transferred to this guard.</param>
    internal DisposableRaiiGuard([Ownership(OwnershipKind.TRANSFERRED)] T disposable)
    {
        _disposable = disposable;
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