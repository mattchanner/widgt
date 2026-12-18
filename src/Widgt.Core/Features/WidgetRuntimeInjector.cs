// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net;
using System.Text.Json;
using HtmlAgilityPack;
using Widgt.Core.Localization;
using Widgt.Core.Model;

namespace Widgt.Core.Features;

/// <summary>A widget's metadata and preference defaults, as its <c>window.widget</c> object sees them.</summary>
public sealed record WidgetRuntimeMetadata(
    string Slug,
    string Id,
    string Version,
    string Name,
    string ShortName,
    string Description,
    string Author,
    string AuthorEmail,
    string AuthorHref,
    int? Width,
    int? Height,
    IReadOnlyList<WidgetPreferenceDto> Preferences
);

/// <summary>A <c>&lt;preference&gt;</c> from the manifest.</summary>
public sealed record WidgetPreferenceDto(string Name, string Value, bool ReadOnly);

/// <summary>
/// Gives a start page the W3C widget object: an inert JSON block with the page's metadata, then the runtime script that
/// turns it into <c>window.widget</c>, both first in <c>&lt;head&gt;</c> so they run before the widget's own scripts.
/// </summary>
public static class WidgetRuntimeInjector
{
    /// <summary>The id of the JSON block.</summary>
    public const string MetadataElementId = "widgt-widget";

    /// <summary>The runtime script's path under the widget path prefix.</summary>
    public const string RuntimeScript = "_runtime/widget.js";

    /// <summary>
    /// Describes <paramref name="widget"/> in <paramref name="locale"/>: the best matching name and description, and for
    /// each preference name the best matching value.
    /// </summary>
    public static WidgetRuntimeMetadata Describe(Widget widget, LocaleName locale, string slug)
    {
        ArgumentNullException.ThrowIfNull(widget);
        ArgumentNullException.ThrowIfNull(locale);

        var name = widget.Names.FindByBestMatchingLocale(locale);
        var description = widget.Descriptions.FindByBestMatchingLocale(locale);
        var preferences = widget
            .Preferences.GroupBy(p => p.Name, StringComparer.Ordinal)
            .Select(g => g.FindByBestMatchingLocale(locale))
            .OfType<Preference>()
            .Select(p => new WidgetPreferenceDto(p.Name, p.Value, p.Readonly))
            .ToList();

        return new WidgetRuntimeMetadata(
            slug,
            widget.WidgetId,
            widget.Version,
            name?.Value ?? string.Empty,
            name?.Short ?? string.Empty,
            description?.Text ?? string.Empty,
            widget.Author?.Contents ?? string.Empty,
            widget.Author?.Email ?? string.Empty,
            widget.Author?.HRef ?? string.Empty,
            widget.Width,
            widget.Height,
            preferences
        );
    }

    /// <summary>Puts the metadata block and runtime script first in <c>&lt;head&gt;</c>, replacing any from before.</summary>
    public static void Inject(HtmlDocument document, WidgetRuntimeMetadata metadata, string widgetPathPrefix)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(metadata);

        var scriptUrl = $"{widgetPathPrefix.TrimEnd('/')}/{RuntimeScript}";
        foreach (
            var old in document
                .DocumentNode.Descendants("script")
                .Where(n =>
                    n.Id == MetadataElementId
                    || string.Equals(n.GetAttributeValue("src", ""), scriptUrl, StringComparison.Ordinal)
                )
                .ToList()
        )
        {
            old.Remove();
        }

        // "<" is escaped so no value can close the script element; JSON reads \u003c back as "<".
        var json = JsonSerializer
            .Serialize(metadata, JsonSerializerOptions.Web)
            .Replace("<", "\\u003c", StringComparison.Ordinal);

        var head = HeadOf(document);
        head.PrependChild(HtmlNode.CreateNode($"<script src=\"{WebUtility.HtmlEncode(scriptUrl)}\"></script>"));
        head.PrependChild(
            HtmlNode.CreateNode($"<script type=\"application/json\" id=\"{MetadataElementId}\">{json}</script>")
        );
    }

    /// <summary>Gets the document's <c>&lt;head&gt;</c>, adding one when it has none.</summary>
    internal static HtmlNode HeadOf(HtmlDocument document)
    {
        var html = document.DocumentNode.Element("html");
        var head = html?.Element("head") ?? document.DocumentNode.Element("head");
        if (head is not null)
            return head;

        head = document.CreateElement("head");
        if (html is not null)
        {
            html.PrependChild(head);
            return head;
        }

        // No <html> either: go in front of the first element, after any doctype and leading comments, so a page that
        // starts with <!DOCTYPE html> stays in standards mode.
        var firstElement = document.DocumentNode.ChildNodes.FirstOrDefault(n => n.NodeType == HtmlNodeType.Element);
        if (firstElement is not null)
            document.DocumentNode.InsertBefore(head, firstElement);
        else
            document.DocumentNode.AppendChild(head);
        return head;
    }
}
