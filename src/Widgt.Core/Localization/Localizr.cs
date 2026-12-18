// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Model;
using Widgt.Core.Packaging;

namespace Widgt.Core.Localization;

/// <summary>Element and folder based localization, as described by the W3C widget packaging specification.</summary>
public static class Localizr
{
    /// <summary>The reserved folder holding localized copies of widget files.</summary>
    public const string LocaleFolderName = "locales";

    /// <summary>
    /// Orders <paramref name="items"/> by how well they match <paramref name="locale"/>: the first exact match,
    /// then the first partial (language only) match, then the first unlocalized item.
    /// </summary>
    public static IEnumerable<T> BestMatches<T>(this IEnumerable<T> items, LocaleName locale)
        where T : ILanguageAware
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(locale);

        var collector = new SortedList<int, T>();

        foreach (var item in items)
        {
            if (string.IsNullOrEmpty(item.Language))
            {
                collector.TryAdd(2, item);
                continue;
            }

            var itemLocale = new LocaleName(item.Language);
            if (locale.ExactlyMatches(itemLocale))
                collector.TryAdd(0, item);
            else if (locale.PartiallyMatches(itemLocale))
                collector.TryAdd(1, item);
        }

        return collector.Values;
    }

    /// <summary>
    /// Finds the best localized copy of <paramref name="relativePath"/> inside the widget, falling back to the
    /// unlocalized file. Returns null when no file exists or the path escapes the widget directory.
    /// </summary>
    /// <param name="widgetRoot">The absolute root directory of the widget.</param>
    /// <param name="relativePath">The requested path, relative to the widget root, using forward slashes.</param>
    /// <param name="locales">The acceptable locales, most preferred first.</param>
    public static string? ResolveFile(string widgetRoot, string relativePath, IEnumerable<LocaleName> locales)
    {
        ArgumentNullException.ThrowIfNull(locales);

        if (!PathGuard.TryResolve(widgetRoot, relativePath, out var original))
            return null;

        var localeRoot = Path.Combine(widgetRoot, LocaleFolderName);
        var alreadyLocalized = PathGuard.IsWithin(localeRoot, original);

        if (!alreadyLocalized && Directory.Exists(localeRoot))
        {
            foreach (var locale in locales)
            {
                if (!locale.IsWellFormed)
                    continue;

                var localeFolder = Path.Combine(localeRoot, locale.Value);
                if (PathGuard.TryResolve(localeFolder, relativePath, out var candidate) && File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return File.Exists(original) ? original : null;
    }
}
