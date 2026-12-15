// -----------------------------------------------------------------------
// <copyright file="IRaiiGuard{T}.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Annotations.Ownership;

namespace TedToolkit.Raii;

/// <summary>
/// Represents a RAII guard that exposes a guarded value while active.
/// </summary>
/// <typeparam name="T">The guarded value type.</typeparam>
public interface IRaiiGuard<out T> : IRaiiGuard
{
    /// <summary>
    /// Gets the guarded value while this guard is active.
    /// </summary>
    /// <value>
    /// The borrowed value guarded by this instance; callers must not release or dispose it directly.
    /// </value>
    /// <exception cref="ObjectDisposedException">This guard is currently disposing or has already been disposed.</exception>
    [Ownership(OwnershipKind.UNCHANGED)]
    T Value { get; }
}