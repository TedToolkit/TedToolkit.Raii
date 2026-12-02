// -----------------------------------------------------------------------
// <copyright file="IRaiiGuard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.Raii;

/// <summary>
/// Represents a RAII guard whose disposal state can be observed.
/// </summary>
public interface IRaiiGuard
{
    /// <summary>
    /// Gets a value indicating whether this guard has successfully completed disposal.
    /// </summary>
    bool IsDisposed { get; }
}