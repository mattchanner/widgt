// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Packaging;

namespace Widgt.Core;

/// <summary>Settings for Widgt, normally bound from the <c>Widgt</c> configuration section.</summary>
public sealed class WidgtOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Widgt";

    /// <summary>Gets or sets the directory widgets are unpacked into. Relative paths are resolved against the content root.</summary>
    public string DeployDirectory { get; set; } = "data/widgets";

    /// <summary>Gets or sets the directory holding server registered features. Relative paths are resolved against the content root.</summary>
    public string FeatureDirectory { get; set; } = "features";

    /// <summary>Gets or sets the URL path under which deployed widget files are served.</summary>
    public string WidgetPathPrefix { get; set; } = "/widgt";

    /// <summary>Gets or sets the URL path under which feature files are served.</summary>
    public string FeaturePathPrefix { get; set; } = "/features";

    /// <summary>Gets or sets how many previous versions of each widget are kept for rollback. Zero disables versioning.</summary>
    public int MaxRetainedVersions { get; set; } = 3;

    /// <summary>
    /// Gets or sets a directory of <c>.wgt</c> packages to deploy at start up when they are not already deployed.
    /// Intended for development; leave empty in production.
    /// </summary>
    public string? SeedDirectory { get; set; }

    /// <summary>Gets the limits applied to uploaded packages.</summary>
    public PackageLimits Limits { get; set; } = new();

    /// <summary>How instances of a scaled-out server keep level with each other.</summary>
    public SyncOptions Sync { get; set; } = new();
}

/// <summary>How instances of a scaled-out server keep level, when there is a shared archive.</summary>
public sealed class SyncOptions
{
    /// <summary>
    /// How often, in seconds, each instance checks every widget against the database, catching up on change messages
    /// it missed. 0 turns it off. Default 60.
    /// </summary>
    public int ReconcileSeconds { get; set; } = 60;
}
