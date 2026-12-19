// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Features;
using Widgt.Core.Localization;
using Widgt.Core.Model;

namespace Widgt.Core.Packaging;

/// <summary>The problems found while checking a widget. Errors block deployment; warnings do not.</summary>
public sealed class ValidationReport
{
    public List<string> Errors { get; } = [];

    public List<string> Warnings { get; } = [];

    public bool IsValid => Errors.Count == 0;

    public void Merge(ValidationReport other)
    {
        Errors.AddRange(other.Errors);
        Warnings.AddRange(other.Warnings);
    }
}

/// <summary>Checks an unpacked widget against the rules of the W3C packaging specification that Widgt relies on.</summary>
public static class WidgetValidator
{
    /// <summary>
    /// When the manifest names no start file, uses the first default start file present at the package root,
    /// as the specification requires.
    /// </summary>
    public static void InferStartFile(Widget widget, string widgetRoot)
    {
        if (widget.Contents.Count > 0)
            return;

        foreach (var candidate in WidgetPackage.DefaultStartFiles)
        {
            if (File.Exists(Path.Combine(widgetRoot, candidate)))
            {
                widget.Contents.Add(new Content { Widget = widget, Src = candidate });
                return;
            }
        }
    }

    /// <summary>Validates an unpacked widget.</summary>
    /// <param name="widget">The parsed manifest.</param>
    /// <param name="widgetRoot">The directory the package was unpacked to.</param>
    public static ValidationReport Validate(Widget widget, string widgetRoot)
    {
        ArgumentNullException.ThrowIfNull(widget);

        var report = new ValidationReport();
        report.Errors.AddRange(WidgetIdentifier.Validate(widget.WidgetId));

        if (widget.Contents.Count == 0)
        {
            report.Errors.Add(
                "The manifest has no content element, and no default start file ("
                    + string.Join(", ", WidgetPackage.DefaultStartFiles)
                    + ") was found at the package root."
            );
        }

        foreach (var content in widget.Contents)
        {
            if (!ExistsInPackage(widgetRoot, content.Src))
            {
                report.Errors.Add($"The start file \"{content.Src}\" named in the manifest is not in the package.");
            }
        }

        foreach (var icon in widget.Icons)
        {
            if (!ExistsInPackage(widgetRoot, icon.Src))
            {
                report.Warnings.Add($"The icon \"{icon.Src}\" named in the manifest is not in the package.");
            }
        }

        foreach (var access in widget.AccessRequests)
        {
            if (access.Origin.Trim() != "*" && !OriginNormalizer.TryNormalize(access.Origin, out _))
            {
                report.Warnings.Add(
                    $"<access origin=\"{access.Origin}\"> is not an origin (scheme://host[:port]) and is ignored."
                );
            }
        }

        var pubSubParameters = widget
            .Features.Where(f => f.Name == PubSubDeclaration.FeatureName)
            .SelectMany(f => f.Parameters)
            .ToList();
        foreach (var direction in new[] { PubSubDeclaration.PublishesParameter, PubSubDeclaration.SubscribesParameter })
        {
            foreach (var pattern in PubSubDeclaration.Patterns(pubSubParameters, direction))
            {
                if (!PubSubDeclaration.IsValidPattern(pattern))
                {
                    report.Warnings.Add(
                        $"The pub/sub pattern \"{pattern}\" in <param name=\"{direction}\"> is not a topic, \"prefix.*\" or \"*\", and is ignored."
                    );
                }
            }
        }

        if (!string.IsNullOrEmpty(widget.DefaultLocale) && !LocaleName.TryParse(widget.DefaultLocale, out _))
        {
            report.Warnings.Add($"The defaultlocale \"{widget.DefaultLocale}\" is not a well formed language tag.");
        }

        return report;
    }

    /// <summary>Returns true when a file exists at the root of the package or in any of its locale folders.</summary>
    private static bool ExistsInPackage(string widgetRoot, string relativePath)
    {
        if (PathGuard.TryResolve(widgetRoot, relativePath, out var path) && File.Exists(path))
            return true;

        var localeRoot = Path.Combine(widgetRoot, Localizr.LocaleFolderName);
        if (!Directory.Exists(localeRoot))
            return false;

        return Directory
            .EnumerateDirectories(localeRoot)
            .Any(folder => PathGuard.TryResolve(folder, relativePath, out var localized) && File.Exists(localized));
    }
}
