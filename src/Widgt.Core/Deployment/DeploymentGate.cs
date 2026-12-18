// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Deployment;

/// <summary>
/// One at a time: deploying, removing, rolling back and synchronizing all move widget directories, so they take turns.
/// Shared by the deployer and the synchronizer of one instance.
/// </summary>
public sealed class DeploymentGate
{
    internal SemaphoreSlim Semaphore { get; } = new(1, 1);
}
