// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.IO.Compression;

namespace Widgt.Core.Packaging;

/// <summary>
/// Packs a widget folder into a <c>.wgt</c> the same way every time: entries sorted by path, with forward slashes and
/// one timestamp, so packing the same files gives the same bytes. Hidden files and folders (names starting with
/// <c>.</c>) and <c>build.json</c> are left out.
/// </summary>
public static class WidgetPackageWriter
{
    /// <summary>The timestamp every entry gets.</summary>
    public static readonly DateTimeOffset EntryTimestamp = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The build recipe the samples use, which is not part of the widget.</summary>
    public const string BuildRecipeFileName = "build.json";

    /// <summary>The entries a package of <paramref name="sourceDirectory"/> would hold, in the order written.</summary>
    public static IReadOnlyList<string> EntryNames(string sourceDirectory) =>
        [.. Files(sourceDirectory).Select(f => f.Entry)];

    /// <summary>Writes a package of <paramref name="sourceDirectory"/> to <paramref name="destination"/>.</summary>
    public static async Task WriteAsync(
        string sourceDirectory,
        Stream destination,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(destination);

        // Built in memory first: a zip written straight to a stream that can't seek gets different bytes.
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, entryName) in Files(sourceDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = zip.CreateEntry(entryName, CompressionLevel.SmallestSize);
                entry.LastWriteTime = EntryTimestamp;
                await using var target = entry.Open();
                await using var source = File.OpenRead(path);
                await source.CopyToAsync(target, cancellationToken);
            }
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(destination, cancellationToken);
    }

    private static IEnumerable<(string Path, string Entry)> Files(string sourceDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceDirectory);
        var root = Path.GetFullPath(sourceDirectory);
        return Directory
            .EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => (Path: f, Entry: Path.GetRelativePath(root, f).Replace('\\', '/')))
            .Where(f =>
                f.Entry != BuildRecipeFileName
                && !f.Entry.Split('/').Any(part => part.StartsWith('.'))
                // A package written into the folder it packs (widgt pack .) is not part of the widget.
                && !(!f.Entry.Contains('/') && f.Entry.EndsWith(".wgt", StringComparison.OrdinalIgnoreCase))
            )
            .OrderBy(f => f.Entry, StringComparer.Ordinal);
    }
}
