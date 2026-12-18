// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Model;

namespace Widgt.Core.Localization;

/// <summary>Helpers for producing a single-locale view of a widget manifest.</summary>
public static class WidgetLocalization
{
    public static T? FindByLanguage<T>(this IEnumerable<T>? items, string locale)
        where T : ILanguageAware =>
        items is null
            ? default
            : items.FirstOrDefault(t => string.Equals(t.Language, locale, StringComparison.Ordinal));

    public static T? FindDefault<T>(this IEnumerable<T>? items)
        where T : ILanguageAware =>
        items is null ? default : items.FirstOrDefault(t => string.IsNullOrEmpty(t.Language));

    public static T? FindByBestMatchingLocale<T>(this IEnumerable<T> items, LocaleName locale)
        where T : ILanguageAware => items.BestMatches(locale).FirstOrDefault();

    /// <summary>
    /// Returns a copy of <paramref name="widget"/> in which every localizable collection holds only the single
    /// element that best matches <paramref name="locale"/>.
    /// </summary>
    public static Widget LocalizedTo(this Widget widget, LocaleName locale)
    {
        ArgumentNullException.ThrowIfNull(widget);
        ArgumentNullException.ThrowIfNull(locale);

        return new Widget
        {
            Id = widget.Id,
            WidgetId = widget.WidgetId,
            Slug = widget.Slug,
            Version = widget.Version,
            Height = widget.Height,
            Width = widget.Width,
            DefaultLocale = widget.DefaultLocale,
            DeployedAt = widget.DeployedAt,
            Author = widget.Author,
            ViewModes = [.. widget.ViewModes],
            AccessRequests = [.. widget.AccessRequests],
            Descriptions = Best(widget.Descriptions, locale),
            Icons = Best(widget.Icons, locale),
            Names = Best(widget.Names, locale),
            Preferences = Best(widget.Preferences, locale),
            Features = Best(widget.Features, locale),
            Licenses = Best(widget.Licenses, locale),
            Contents = Best(widget.Contents, locale),
        };
    }

    private static List<T> Best<T>(IEnumerable<T> source, LocaleName locale)
        where T : class, ILanguageAware => source.FindByBestMatchingLocale(locale) is { } match ? [match] : [];
}
