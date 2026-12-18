// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Packaging;

/// <summary>Limits applied to uploaded widget packages, protecting the server from oversized uploads and zip bombs.</summary>
public sealed class PackageLimits
{
    /// <summary>Gets or sets the largest accepted package (compressed) size in bytes. Default 50 MiB.</summary>
    public long MaxPackageBytes { get; set; } = 50L * 1024 * 1024;

    /// <summary>Gets or sets the largest total uncompressed size in bytes. Default 250 MiB.</summary>
    public long MaxUncompressedBytes { get; set; } = 250L * 1024 * 1024;

    /// <summary>Gets or sets the maximum number of entries in a package. Default 10,000.</summary>
    public int MaxEntries { get; set; } = 10_000;

    /// <summary>Gets or sets the largest accepted <c>config.xml</c> in bytes. Default 1 MiB.</summary>
    public long MaxManifestBytes { get; set; } = 1024 * 1024;
}
