// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Widgt.Core.Model;

namespace Widgt.Core.Packaging;

/// <summary>Parses a W3C widget manifest (<c>config.xml</c>).</summary>
public sealed class ConfigFileParser
{
    /// <summary>The widget namespace defined by the W3C packaging specification.</summary>
    public static readonly XNamespace WidgetNamespace = "http://www.w3.org/ns/widgets";

    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        // Manifests never need a DTD: refusing them rules out entity expansion and external entity attacks.
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = 4 * 1024 * 1024,
        IgnoreComments = true,
    };

    /// <summary>Parses a manifest from a stream.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="configFileStream"/> is null.</exception>
    /// <exception cref="ConfigFileParseException">The manifest is malformed.</exception>
    public Widget Parse(Stream configFileStream)
    {
        ArgumentNullException.ThrowIfNull(configFileStream);

        XDocument document;
        try
        {
            using var reader = XmlReader.Create(configFileStream, ReaderSettings);
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new ConfigFileParseException($"config.xml is not well formed XML: {ex.Message}", ex);
        }

        return Parse(document);
    }

    /// <summary>Parses a manifest from an already loaded document.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="configFile"/> is null.</exception>
    /// <exception cref="ConfigFileParseException">The manifest is malformed.</exception>
    public Widget Parse(XDocument configFile)
    {
        ArgumentNullException.ThrowIfNull(configFile);

        var root = configFile.Root ?? throw new ConfigFileParseException("config.xml is empty.");

        if (root.Name != WidgetNamespace + "widget")
        {
            throw new ConfigFileParseException(
                $"Unexpected root element. Expected {{{WidgetNamespace}}}widget, got {root.Name}."
            );
        }

        var widget = new Widget
        {
            WidgetId = AttributeString(root, "id").Trim(),
            Version = AttributeString(root, "version"),
            Height = PositiveInt(root, "height"),
            Width = PositiveInt(root, "width"),
            DefaultLocale = AttributeString(root, "defaultlocale"),
            ViewModes =
            [
                .. AttributeString(root, "viewmodes")
                    .Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            ],
        };

        ParseNames(root, widget);
        ParseAuthor(root, widget);
        ParseIcons(root, widget);
        ParseContent(root, widget);
        ParseLicenses(root, widget);
        ParseDescriptions(root, widget);
        ParseFeatures(root, widget);
        ParsePreferences(root, widget);
        ParseAccessRequests(root, widget);

        return widget;
    }

    private static IEnumerable<XElement> Elements(XElement parent, string name) =>
        parent.Elements(WidgetNamespace + name);

    private static void ParsePreferences(XElement root, Widget widget)
    {
        foreach (var element in Elements(root, "preference"))
        {
            widget.Preferences.Add(
                new Preference
                {
                    Widget = widget,
                    Name = AttributeString(element, "name"),
                    Value = AttributeString(element, "value"),
                    Readonly = AttributeString(element, "readonly") == "true",
                    Language = Language(element),
                }
            );
        }
    }

    private static void ParseFeatures(XElement root, Widget widget)
    {
        foreach (var element in Elements(root, "feature"))
        {
            var name = AttributeString(element, "name").Trim();
            if (name.Length == 0)
                continue;

            var feature = new FeatureRequest
            {
                Widget = widget,
                Required = AttributeString(element, "required") != "false",
                Name = name,
                Language = Language(element),
            };

            foreach (var parameter in Elements(element, "param"))
            {
                feature.Parameters.Add(
                    new FeatureParameter
                    {
                        Feature = feature,
                        Name = AttributeString(parameter, "name"),
                        Value = AttributeString(parameter, "value"),
                    }
                );
            }

            widget.Features.Add(feature);
        }
    }

    private static void ParseDescriptions(XElement root, Widget widget)
    {
        foreach (var element in Elements(root, "description"))
        {
            widget.Descriptions.Add(
                new Description
                {
                    Widget = widget,
                    Text = element.Value.Trim(),
                    Language = Language(element),
                }
            );
        }
    }

    private static void ParseLicenses(XElement root, Widget widget)
    {
        foreach (var element in Elements(root, "license"))
        {
            widget.Licenses.Add(
                new License
                {
                    Widget = widget,
                    HRef = AttributeString(element, "href"),
                    Contents = element.Value.Trim(),
                    Language = Language(element),
                }
            );
        }
    }

    private static void ParseContent(XElement root, Widget widget)
    {
        foreach (var element in Elements(root, "content"))
        {
            var src = AttributeString(element, "src").Trim();
            if (src.Length == 0)
                continue;

            widget.Contents.Add(
                new Content
                {
                    Widget = widget,
                    Src = src,
                    Encoding = AttributeString(element, "encoding"),
                    Type = AttributeString(element, "type"),
                    Language = Language(element),
                }
            );
        }
    }

    private static void ParseAccessRequests(XElement root, Widget widget)
    {
        foreach (var element in Elements(root, "access"))
        {
            var origin = AttributeString(element, "origin");
            if (origin.Length == 0)
                continue;

            widget.AccessRequests.Add(
                new AccessRequest
                {
                    Widget = widget,
                    Origin = origin,
                    Subdomains = AttributeString(element, "subdomains") == "true",
                }
            );
        }
    }

    private static void ParseNames(XElement root, Widget widget)
    {
        foreach (var element in Elements(root, "name"))
        {
            var name = new Name
            {
                Widget = widget,
                Short = AttributeString(element, "short"),
                Value = element.Value.Trim(),
                Language = Language(element),
            };

            if (name.Value.Length == 0 && name.Short.Length == 0)
                continue;
            widget.Names.Add(name);
        }
    }

    private static void ParseAuthor(XElement root, Widget widget)
    {
        if (root.Element(WidgetNamespace + "author") is not { } element)
            return;

        widget.Author = new Author
        {
            Widget = widget,
            Email = AttributeString(element, "email"),
            HRef = AttributeString(element, "href"),
            Contents = element.Value.Trim(),
        };
    }

    private static void ParseIcons(XElement root, Widget widget)
    {
        foreach (var element in Elements(root, "icon"))
        {
            var src = AttributeString(element, "src").Trim();
            if (src.Length == 0)
                continue;

            widget.Icons.Add(
                new Icon
                {
                    Widget = widget,
                    Src = src,
                    Language = Language(element),
                }
            );
        }
    }

    private static string Language(XElement element) => AttributeString(element, XNamespace.Xml + "lang");

    private static int? PositiveInt(XElement element, XName attributeName) =>
        int.TryParse(
            AttributeString(element, attributeName),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var parsed
        )
        && parsed > 0
            ? parsed
            : null;

    private static string AttributeString(XElement element, XName attributeName) =>
        element.Attribute(attributeName)?.Value ?? string.Empty;
}
