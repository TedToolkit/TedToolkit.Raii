// -----------------------------------------------------------------------
// <copyright file="RaiiGuardState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.Raii;

/// <summary>
/// Represents the lifecycle state of a RAII guard.
/// </summary>
public enum RaiiGuardState
{
    /// <summary>
    /// The guard is active and not currently disposing or disposed.
    /// </summary>
    Active = 0,

    /// <summary>
    /// The guard is currently executing cleanup.
    /// </summary>
    Disposing = 1,

    /// <summary>
    /// The guard has successfully completed disposal.
    /// </summary>
    Disposed = 2,
}