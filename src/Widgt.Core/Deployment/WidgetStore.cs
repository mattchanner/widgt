// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Widgt.Core.Packaging;

namespace Widgt.Core.Deployment;

/// <summary>A previous version of a widget kept for rollback.</summary>
/// <param name="VersionId">The identifier to pass when rolling back.</param>
/// <param name="ArchivedAt">When the version was replaced.</param>
/// <param name="Version">The <c>version</c> attribute from its manifest, if any.</param>
public sealed record WidgetVersion(string VersionId, DateTimeOffset ArchivedAt, string Version);

/// <summary>
/// The on-disk layout of deployed widgets:
/// <c>{root}/{slug}</c> holds the live files, <c>{root}/.versions/{slug}/{versionId}</c> holds previous versions,
/// and <c>{root}/.staging</c> holds uploads while they are checked.
/// </summary>
public sealed partial class WidgetStore
{
    private const string VersionIdFormat = "yyyyMMdd'T'HHmmssfff'Z'";

    public WidgetStore(IOptions<WidgtOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Root = Path.GetFullPath(options.Value.DeployDirectory);
        Directory.CreateDirectory(Root);
    }

    /// <summary>Gets the absolute deployment root.</summary>
    public string Root { get; }

    private string StagingRoot => Path.Combine(Root, ".staging");

    private string VersionsRoot => Path.Combine(Root, ".versions");

    /// <summary>Returns true when <paramref name="slug"/> has the shape produced by <see cref="WidgetIdentifier.CreateSlug"/>.</summary>
    public static bool IsValidSlug(string? slug) => slug is not null && SlugPattern().IsMatch(slug);

    /// <summary>Gets the directory holding the live files of a widget.</summary>
    public string LiveDirectory(string slug) => Path.Combine(Root, CheckSlug(slug));

    /// <summary>Gets the directory holding the archived versions of a widget.</summary>
    public string VersionsDirectory(string slug) => Path.Combine(VersionsRoot, CheckSlug(slug));

    /// <summary>Creates a fresh, uniquely named path inside the staging area. Nothing is created on disk.</summary>
    public string NewStagingPath()
    {
        Directory.CreateDirectory(StagingRoot);
        return Path.Combine(StagingRoot, Guid.NewGuid().ToString("N"));
    }

    /// <summary>Moves the live files of a widget into its version archive, returning the new version id.</summary>
    public string ArchiveLive(string slug, DateTimeOffset now) =>
        ArchiveLive(slug, now.UtcDateTime.ToString(VersionIdFormat, CultureInfo.InvariantCulture));

    /// <summary>
    /// Moves the live files of a widget into its version archive under <paramref name="versionId"/> (its revision),
    /// with a <c>-N</c> suffix if that id is taken, returning the id used.
    /// </summary>
    public string ArchiveLive(string slug, string versionId)
    {
        ArgumentException.ThrowIfNullOrEmpty(versionId);
        var versions = VersionsDirectory(slug);
        Directory.CreateDirectory(versions);

        var target = Path.Combine(versions, versionId);
        for (var suffix = 1; Directory.Exists(target); suffix++)
        {
            target = Path.Combine(versions, $"{versionId}-{suffix}");
        }

        MoveDirectory(LiveDirectory(slug), target);
        return Path.GetFileName(target);
    }

    /// <summary>
    /// Moves a directory, retrying for up to about two seconds while it is refused. Windows refuses to move a directory
    /// while a file in it is open, as it is for the moment a request is serving it, so a deploy during a page load would
    /// otherwise fail.
    /// </summary>
    public static void MoveDirectory(string source, string destination)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception ex)
                when (attempt < 20
                    && ex is IOException or UnauthorizedAccessException
                    && Directory.Exists(source)
                    && !Directory.Exists(destination)
                )
            {
                Thread.Sleep(Math.Min(25 * attempt, 200));
            }
        }
    }

    private string RevisionsRoot => Path.Combine(Root, ".revisions");

    private string RevisionFile(string slug) => Path.Combine(RevisionsRoot, CheckSlug(slug));

    /// <summary>The revision whose files this instance has unpacked as the live copy, or null when there is none.</summary>
    public string? ReadLocalRevision(string slug)
    {
        var file = RevisionFile(slug);
        if (!File.Exists(file))
            return null;
        var revision = File.ReadAllText(file).Trim();
        return revision.Length == 0 ? null : revision;
    }

    /// <summary>Records which revision the live copy of a widget is.</summary>
    public void WriteLocalRevision(string slug, string revision)
    {
        Directory.CreateDirectory(RevisionsRoot);
        File.WriteAllText(RevisionFile(slug), revision);
    }

    /// <summary>Forgets which revision a widget's live copy was, when the widget is removed.</summary>
    public void DeleteLocalRevision(string slug) => DeleteQuietly(RevisionFile(slug));

    /// <summary>
    /// A new revision for a widget: <paramref name="now"/> in the version id format, with a <c>-N</c> suffix while that id
    /// is already an archived version or the live revision here.
    /// </summary>
    public string NewRevision(string slug, DateTimeOffset now)
    {
        var id = now.UtcDateTime.ToString(VersionIdFormat, CultureInfo.InvariantCulture);
        var live = ReadLocalRevision(slug);
        var revision = id;
        for (
            var suffix = 1;
            revision == live || Directory.Exists(Path.Combine(VersionsDirectory(slug), revision));
            suffix++
        )
            revision = $"{id}-{suffix}";
        return revision;
    }

    /// <summary>Gets the directory of an archived version, or null when it does not exist.</summary>
    public string? VersionDirectory(string slug, string versionId)
    {
        if (!PathGuard.TryResolve(VersionsDirectory(slug), versionId, out var path))
            return null;
        return Path.GetDirectoryName(path) == VersionsDirectory(slug) && Directory.Exists(path) ? path : null;
    }

    /// <summary>Lists the archived versions of a widget, newest first.</summary>
    public IReadOnlyList<WidgetVersion> GetVersions(string slug)
    {
        var versions = VersionsDirectory(slug);
        if (!Directory.Exists(versions))
            return [];

        return
        [
            .. Directory
                .EnumerateDirectories(versions)
                .Select(Path.GetFileName)
                .OfType<string>()
                .OrderByDescending(id => id, StringComparer.Ordinal)
                .Select(id => new WidgetVersion(
                    id,
                    ParseVersionTime(id),
                    ReadManifestVersion(Path.Combine(versions, id))
                )),
        ];
    }

    /// <summary>Deletes all but the newest <paramref name="keep"/> archived versions.</summary>
    public void PruneVersions(string slug, int keep)
    {
        foreach (var old in GetVersions(slug).Skip(Math.Max(0, keep)))
        {
            DeleteQuietly(Path.Combine(VersionsDirectory(slug), old.VersionId));
        }
    }

    /// <summary>Deletes a file or directory, ignoring failures (for example files locked by a virus scanner).</summary>
    public static void DeleteQuietly(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftovers in the staging area are removed by ClearStaging on the next start.
        }
    }

    /// <summary>Removes anything left in the staging area by an interrupted deployment.</summary>
    public void ClearStaging() => DeleteQuietly(StagingRoot);

    /// <summary>Finds <c>config.xml</c> at the root of an unpacked widget, ignoring case.</summary>
    public static string? FindManifest(string directory) =>
        Directory
            .EnumerateFiles(directory)
            .FirstOrDefault(f =>
                string.Equals(Path.GetFileName(f), WidgetPackage.ManifestFileName, StringComparison.OrdinalIgnoreCase)
            );

    /// <summary>Parses a manifest file.</summary>
    public static Model.Widget ParseManifest(string manifestPath)
    {
        using var stream = File.OpenRead(manifestPath);
        return new ConfigFileParser().Parse(stream);
    }

    private static string CheckSlug(string slug) =>
        IsValidSlug(slug) ? slug : throw new ArgumentException($"\"{slug}\" is not a valid widget slug.", nameof(slug));

    /// <summary>The slugs this instance has live files for.</summary>
    public IReadOnlyList<string> LocalSlugs() =>
        [.. Directory.EnumerateDirectories(Root).Select(Path.GetFileName).OfType<string>().Where(IsValidSlug)];

    /// <summary>When a version id (a revision) was made, or <see cref="DateTimeOffset.MinValue"/> for another shape.</summary>
    /// <summary>
    /// True for a version id or revision in the form Widgt makes them (<c>yyyyMMdd'T'HHmmssfff'Z'</c>, optionally
    /// <c>-N</c>), so an id from a request can't name anything else in a store.
    /// </summary>
    public static bool IsRevision(string? id) =>
        id is not null
        && System.Text.RegularExpressions.Regex.IsMatch(
            id,
            @"\A[0-9]{8}T[0-9]{9}Z(-[0-9]{1,9})?\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant
        )
        && ParseVersionTime(id) != DateTimeOffset.MinValue;

    internal static DateTimeOffset ParseVersionTime(string versionId) =>
        DateTimeOffset.TryParseExact(
            versionId.Split('-')[0],
            VersionIdFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed
        )
            ? parsed
            : DateTimeOffset.MinValue;

    private static string ReadManifestVersion(string directory)
    {
        try
        {
            return FindManifest(directory) is { } manifest ? ParseManifest(manifest).Version : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WidgetPackageException)
        {
            return string.Empty;
        }
    }

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{0,78}[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}
