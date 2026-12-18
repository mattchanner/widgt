// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Packaging;

/// <summary>
/// Resolves untrusted relative paths (from URLs, manifests and zip entries) against a trusted root directory,
/// refusing anything that would escape it.
/// </summary>
public static class PathGuard
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    /// <summary>
    /// Combines <paramref name="root"/> and <paramref name="relativePath"/>, succeeding only when the result is
    /// strictly inside <paramref name="root"/>.
    /// </summary>
    /// <param name="root">The trusted root directory.</param>
    /// <param name="relativePath">The untrusted relative path. Either slash style is accepted; a leading slash is ignored.</param>
    /// <param name="fullPath">The absolute, normalised path when the method returns true.</param>
    public static bool TryResolve(string root, string? relativePath, out string fullPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        fullPath = string.Empty;

        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains('\0'))
            return false;

        var normalised = relativePath.Replace('\\', '/').TrimStart('/');
        if (normalised.Length == 0)
            return false;

        // Drive letters, UNC paths and NTFS alternate data streams all contain a colon or are rooted.
        if (Path.IsPathRooted(normalised) || normalised.Contains(':'))
            return false;

        var rootFull = Path.GetFullPath(root);
        string candidate;
        try
        {
            candidate = Path.GetFullPath(Path.Combine(rootFull, normalised));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (!IsWithin(rootFull, candidate))
            return false;

        fullPath = candidate;
        return true;
    }

    /// <summary>Returns true when <paramref name="candidate"/> is strictly inside <paramref name="root"/>.</summary>
    public static bool IsWithin(string root, string candidate)
    {
        var rootWithSeparator = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(candidate).StartsWith(rootWithSeparator, PathComparison);
    }
}
