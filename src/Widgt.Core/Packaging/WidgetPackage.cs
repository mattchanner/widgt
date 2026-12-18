// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.IO.Compression;
using Widgt.Core.Model;

namespace Widgt.Core.Packaging;

/// <summary>Reads and safely unpacks a widget package (<c>.wgt</c> zip archive).</summary>
public static class WidgetPackage
{
    /// <summary>The manifest file name, which must sit at the root of the package.</summary>
    public const string ManifestFileName = "config.xml";

    /// <summary>The start files looked for, in order, when the manifest does not name one.</summary>
    public static readonly IReadOnlyList<string> DefaultStartFiles =
    [
        "index.htm",
        "index.html",
        "index.svg",
        "index.xhtml",
        "index.xht",
    ];

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="destinationFile"/>, failing once more than
    /// <see cref="PackageLimits.MaxPackageBytes"/> bytes have been read.
    /// </summary>
    public static async Task BufferAsync(
        Stream source,
        string destinationFile,
        PackageLimits limits,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);

        await using var target = new FileStream(
            destinationFile,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            81920,
            useAsync: true
        );
        await CopyLimitedAsync(source, target, limits.MaxPackageBytes, "The widget package", cancellationToken);
    }

    /// <summary>Opens a buffered package and parses its manifest without unpacking anything.</summary>
    /// <exception cref="WidgetPackageException">The file is not a zip archive or has no root <c>config.xml</c>.</exception>
    public static Widget ReadManifest(string packageFile, PackageLimits limits)
    {
        using var archive = OpenArchive(packageFile);

        var manifest = archive.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName, ManifestFileName, StringComparison.OrdinalIgnoreCase)
        ) ?? throw new WidgetPackageException("The widget package does not contain a config.xml file at its root.");

        if (manifest.Length > limits.MaxManifestBytes)
        {
            throw new PackageTooLargeException($"config.xml is larger than the {limits.MaxManifestBytes} byte limit.");
        }

        using var stream = manifest.Open();
        return new ConfigFileParser().Parse(stream);
    }

    /// <summary>
    /// Unpacks every entry into <paramref name="targetDirectory"/>. Entries that would land outside the directory,
    /// duplicate entries, and packages over the entry count or uncompressed size limits are rejected.
    /// </summary>
    public static async Task ExtractAsync(
        string packageFile,
        string targetDirectory,
        PackageLimits limits,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(limits);

        using var archive = OpenArchive(packageFile);

        if (archive.Entries.Count > limits.MaxEntries)
        {
            throw new PackageTooLargeException(
                $"The widget package has {archive.Entries.Count} entries; the limit is {limits.MaxEntries}."
            );
        }

        Directory.CreateDirectory(targetDirectory);
        var remaining = limits.MaxUncompressedBytes;

        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!PathGuard.TryResolve(targetDirectory, entry.FullName, out var destination))
            {
                throw new WidgetPackageException($"The package entry \"{entry.FullName}\" has an unsafe path.");
            }

            var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            if (isDirectory)
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

            FileStream output;
            try
            {
                output = new FileStream(
                    destination,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    useAsync: true
                );
            }
            catch (IOException) when (File.Exists(destination))
            {
                throw new WidgetPackageException($"The package contains \"{entry.FullName}\" more than once.");
            }

            await using (output)
            await using (var input = entry.Open())
            {
                // Count the bytes actually written rather than trusting the sizes recorded in the archive.
                remaining -= await CopyLimitedAsync(input, output, remaining, "The unpacked widget", cancellationToken);
            }
        }
    }

    private static ZipArchive OpenArchive(string packageFile)
    {
        try
        {
            return ZipFile.OpenRead(packageFile);
        }
        catch (InvalidDataException ex)
        {
            throw new WidgetPackageException("The widget package is not a valid zip archive.", ex);
        }
    }

    private static async Task<long> CopyLimitedAsync(
        Stream source,
        Stream target,
        long limit,
        string what,
        CancellationToken cancellationToken
    )
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;

        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            total += read;
            if (total > limit)
            {
                throw new PackageTooLargeException($"{what} exceeds the configured size limit.");
            }

            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return total;
    }
}
