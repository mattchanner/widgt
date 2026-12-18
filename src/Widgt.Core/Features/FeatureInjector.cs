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

/// <summary>Adds the scripts and stylesheets of the features a widget requests to its start files.</summary>
public interface IFeatureInjector
{
    /// <summary>
    /// Rewrites every start file of an unpacked widget, including localized copies, so that it loads the
    /// resources of each requested feature. A missing required feature is reported as an error.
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

        if (includes.Count == 0)
            return report;

        foreach (var startFile in StartFiles(widget, widgetRoot))
        {
            try
            {
                Rewrite(startFile, includes);
                LogInjected(includes.Count, startFile);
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

    /// <summary>Every existing start file: the root copy plus each localized copy under <c>locales/</c>.</summary>
    private static IEnumerable<string> StartFiles(Widget widget, string widgetRoot)
    {
        var localeRoot = Path.Combine(widgetRoot, Localizr.LocaleFolderName);
        var roots = new List<string> { widgetRoot };
        if (Directory.Exists(localeRoot))
            roots.AddRange(Directory.EnumerateDirectories(localeRoot));

        return widget
            .Contents.Select(c => c.Src)
            .Distinct(StringComparer.Ordinal)
            .SelectMany(src => roots.Select(root => PathGuard.TryResolve(root, src, out var path) ? path : null))
            .Where(path => path is not null && File.Exists(path) && IsHtml(path))
            .Select(path => path!)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsHtml(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm" or ".xhtml" or ".xht";

    private static void Rewrite(string startFile, IReadOnlyList<(FeatureIncludeType Type, string Url)> includes)
    {
        var document = new HtmlDocument
        {
            OptionWriteEmptyNodes = startFile.EndsWith("xhtml", StringComparison.OrdinalIgnoreCase),
        };
        document.Load(startFile, detectEncodingFromByteOrderMarks: true);

        var head = GetOrCreateHead(document);

        // Insert as one block at the top of <head>, keeping the order the features were requested in.
        HtmlNode? previous = null;
        foreach (var (type, url) in includes)
        {
            var node =
                type == FeatureIncludeType.Script
                    ? HtmlNode.CreateNode($"<script src=\"{HtmlEncode(url)}\"></script>")
                    : HtmlNode.CreateNode($"<link rel=\"stylesheet\" href=\"{HtmlEncode(url)}\">");

            previous = previous is null ? head.PrependChild(node) : head.InsertAfter(node, previous);
        }

        using var buffer = new MemoryStream();
        document.Save(buffer, document.Encoding ?? Encoding.UTF8);
        File.WriteAllBytes(startFile, buffer.ToArray());
    }

    private static string HtmlEncode(string value) => System.Net.WebUtility.HtmlEncode(value);

    private static HtmlNode GetOrCreateHead(HtmlDocument document)
    {
        var html = document.DocumentNode.Element("html");
        var head = html?.Element("head") ?? document.DocumentNode.Element("head");
        if (head is not null)
            return head;

        head = document.CreateElement("head");
        if (html is not null)
            html.PrependChild(head);
        else
            document.DocumentNode.PrependChild(head);
        return head;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Injected {Count} feature resource(s) into {StartFile}")]
    private partial void LogInjected(int count, string startFile);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not add features to {StartFile}")]
    private partial void LogRewriteFailed(Exception exception, string startFile);
}
