// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Text;
using HtmlAgilityPack;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Widgt.Core.Localization;
using Widgt.Core.Model;
using Widgt.Core.Packaging;

namespace Widgt.Core.Features;

/// <summary>
/// Adds the W3C widget object and the scripts and stylesheets of the features a widget requests to its start files.
/// </summary>
public interface IFeatureInjector
{
    /// <summary>
    /// Rewrites every start file of an unpacked widget, including localized copies, so that it has the widget object
    /// (in that copy's language) and loads the resources of each requested feature. A missing required feature is
    /// reported as an error. Running it again on the same files is harmless.
    /// </summary>
    ValidationReport Inject(Widget widget, string widgetRoot);
}

/// <summary>The default <see cref="IFeatureInjector"/>, using HtmlAgilityPack to edit start files.</summary>
public sealed partial class FeatureInjector(
    IFeatureCatalog catalog,
    IOptions<WidgtOptions> options,
    ILogger<FeatureInjector> logger
) : IFeatureInjector
{
    /// <summary>Builds the URL used to fetch a file of a feature.</summary>
    public static string FeatureFileUrl(string featurePathPrefix, string featureId, string file) =>
        $"{featurePathPrefix.TrimEnd('/')}?featureId={Uri.EscapeDataString(featureId)}&file={Uri.EscapeDataString(file)}";

    /// <inheritdoc />
    public ValidationReport Inject(Widget widget, string widgetRoot)
    {
        ArgumentNullException.ThrowIfNull(widget);

        var report = new ValidationReport();
        var includes = new List<(FeatureIncludeType Type, string Url)>();

        foreach (var request in widget.Features)
        {
            if (!catalog.TryGetFeature(request.Name, out var feature))
            {
                if (request.Required)
                    report.Errors.Add(
                        $"The widget requires the feature \"{request.Name}\", which is not available on this server."
                    );
                else
                    report.Warnings.Add($"The optional feature \"{request.Name}\" is not available on this server.");
                continue;
            }

            foreach (var include in feature.Includes.Where(i => i.Type != FeatureIncludeType.Middleware))
            {
                includes.Add((include.Type, FeatureFileUrl(options.Value.FeaturePathPrefix, feature.Id, include.Src)));
            }
        }

        foreach (var (startFile, locale) in StartFiles(widget, widgetRoot))
        {
            try
            {
                var metadata = WidgetRuntimeInjector.Describe(widget, locale, widget.Slug);
                if (Rewrite(startFile, includes, metadata, options.Value.WidgetPathPrefix))
                {
                    LogInjected(includes.Count, startFile);
                }
                else
                {
                    report.Warnings.Add(
                        $"The start file \"{Path.GetFileName(startFile)}\" is not UTF-8, so Widgt left it unchanged: "
                            + "it has no widget object and no features. Save it as UTF-8 to fix this."
                    );
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                LogRewriteFailed(ex, startFile);
                report.Warnings.Add(
                    $"Features could not be added to the start file \"{Path.GetFileName(startFile)}\"."
                );
            }
        }

        return report;
    }

    /// <summary>
    /// Every existing start file, with the language it is in: the root copy (the default locale) plus each localized
    /// copy under <c>locales/{lang}/</c>.
    /// </summary>
    private static IEnumerable<(string Path, LocaleName Locale)> StartFiles(Widget widget, string widgetRoot)
    {
        var localeRoot = Path.Combine(widgetRoot, Localizr.LocaleFolderName);
        var roots = new List<(string Directory, LocaleName Locale)> { (widgetRoot, DefaultLocale(widget)) };
        if (Directory.Exists(localeRoot))
        {
            foreach (var directory in Directory.EnumerateDirectories(localeRoot))
            {
                if (LocaleName.TryParse(Path.GetFileName(directory), out var locale) && locale is not null)
                    roots.Add((directory, locale));
            }
        }

        return widget
            .Contents.Select(c => c.Src)
            .Distinct(StringComparer.Ordinal)
            .SelectMany(src =>
                roots.Select(root =>
                    PathGuard.TryResolve(root.Directory, src, out var path) ? (path, root.Locale) : default
                )
            )
            .Where(file => file.path is not null && File.Exists(file.path) && IsHtml(file.path))
            .DistinctBy(file => file.path, StringComparer.OrdinalIgnoreCase)!;
    }

    /// <summary>The language of the root start file: the manifest's defaultlocale, else English.</summary>
    private static LocaleName DefaultLocale(Widget widget) =>
        LocaleName.TryParse(widget.DefaultLocale, out var locale) && locale is not null ? locale : new LocaleName("en");

    private static bool IsHtml(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm" or ".xhtml" or ".xht";

    /// <summary>Adds the features and the widget object to a start file; false when it isn't UTF-8 and was left alone.</summary>
    private static bool Rewrite(
        string startFile,
        IReadOnlyList<(FeatureIncludeType Type, string Url)> includes,
        WidgetRuntimeMetadata metadata,
        string widgetPathPrefix
    )
    {
        // Only UTF-8 (or UTF-16 with a byte order mark) is rewritten. Guessing a legacy encoding wrong would corrupt the
        // page for good, since archived versions are copied from the deployed files.
        if (!TryReadText(File.ReadAllBytes(startFile), out var text, out var encoding))
            return false;

        var xhtml = Path.GetExtension(startFile).ToLowerInvariant() is ".xhtml" or ".xht";
        var document = new HtmlDocument
        {
            OptionWriteEmptyNodes = xhtml,
            // XML is case sensitive: SVG's viewBox and linearGradient must keep their case in XHTML.
            OptionOutputOriginalCase = xhtml,
        };
        document.LoadHtml(text);

        var head = WidgetRuntimeInjector.HeadOf(document);

        // Insert as one block at the top of <head>, keeping the order the features were requested in. The widget
        // object goes in front of them, so feature scripts can use it too.
        HtmlNode? previous = null;
        foreach (var (type, url) in includes)
        {
            // Already there from an earlier run, as when a rolled back version is injected again.
            if (AlreadyIncludes(document, type, url))
                continue;

            var node =
                type == FeatureIncludeType.Script
                    ? HtmlNode.CreateNode($"<script src=\"{HtmlEncode(url)}\"></script>")
                    : HtmlNode.CreateNode($"<link rel=\"stylesheet\" href=\"{HtmlEncode(url)}\">");

            previous = previous is null ? head.PrependChild(node) : head.InsertAfter(node, previous);
        }

        WidgetRuntimeInjector.Inject(document, metadata, widgetPathPrefix);

        using var writer = new StringWriter();
        document.Save(writer);
        File.WriteAllText(startFile, writer.ToString(), encoding);
        return true;
    }

    private static bool TryReadText(byte[] bytes, out string text, out Encoding encoding)
    {
        if (bytes is [0xFF, 0xFE, ..] || bytes is [0xFE, 0xFF, ..])
        {
            encoding = bytes[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode;
            text = encoding.GetString(bytes, 2, bytes.Length - 2);
            return true;
        }

        var hasBom = bytes is [0xEF, 0xBB, 0xBF, ..];
        encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: hasBom, throwOnInvalidBytes: true);
        try
        {
            text = encoding.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = "";
            return false;
        }
    }

    private static bool AlreadyIncludes(HtmlDocument document, FeatureIncludeType type, string url) =>
        type == FeatureIncludeType.Script
            ? document
                .DocumentNode.Descendants("script")
                .Any(n => HtmlEntity.DeEntitize(n.GetAttributeValue("src", "")) == url)
            : document
                .DocumentNode.Descendants("link")
                .Any(n => HtmlEntity.DeEntitize(n.GetAttributeValue("href", "")) == url);

    private static string HtmlEncode(string value) => System.Net.WebUtility.HtmlEncode(value);

    [LoggerMessage(Level = LogLevel.Information, Message = "Injected {Count} feature resource(s) into {StartFile}")]
    private partial void LogInjected(int count, string startFile);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not add features to {StartFile}")]
    private partial void LogRewriteFailed(Exception exception, string startFile);
}
