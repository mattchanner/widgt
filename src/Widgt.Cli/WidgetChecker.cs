// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Model;
using Widgt.Core.Packaging;

namespace Widgt.Cli;

/// <summary>What checking a widget found.</summary>
/// <param name="Widget">The parsed widget, when its manifest could be read.</param>
/// <param name="Errors">Problems that would make the server refuse it.</param>
/// <param name="Warnings">Problems the server would accept.</param>
internal sealed record ValidationOutcome(Widget? Widget, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Checks a widget folder or <c>.wgt</c> the way the server does when it is deployed: package limits, the manifest,
/// the identifier, then the files. A folder is packed first, so it is checked exactly as it would be uploaded.
/// </summary>
internal static class WidgetChecker
{
    /// <summary>The features every Widgt server has.</summary>
    public static readonly IReadOnlySet<string> BuiltInFeatures = new HashSet<string>(StringComparer.Ordinal)
    {
        "http://widgt.com/live-reload",
        "http://widgt.com/pubsub",
    };

    public static async Task<ValidationOutcome> CheckAsync(string path, CancellationToken cancellationToken)
    {
        if (Directory.Exists(path))
        {
            if (!File.Exists(Path.Combine(path, WidgetPackage.ManifestFileName)))
                return Failed($"There is no {WidgetPackage.ManifestFileName} in {path}.");

            var package = Path.Combine(Path.GetTempPath(), $"widgt-{Guid.NewGuid():N}.wgt");
            try
            {
                await using (var file = File.Create(package))
                    await WidgetPackageWriter.WriteAsync(path, file, cancellationToken);
                return await CheckPackageAsync(package, cancellationToken);
            }
            finally
            {
                File.Delete(package);
            }
        }

        if (File.Exists(path))
            return await CheckPackageAsync(path, cancellationToken);

        return Failed($"{path} does not exist.");
    }

    private static async Task<ValidationOutcome> CheckPackageAsync(string package, CancellationToken cancellationToken)
    {
        var limits = new PackageLimits();
        if (new FileInfo(package).Length > limits.MaxPackageBytes)
            return Failed(
                $"The package is larger than the server's default limit of {limits.MaxPackageBytes / 1024 / 1024} MiB."
            );

        Widget widget;
        try
        {
            widget = WidgetPackage.ReadManifest(package, limits);
        }
        catch (WidgetPackageException ex)
        {
            return new ValidationOutcome(null, ex.Errors, []);
        }

        var idErrors = WidgetIdentifier.Validate(widget.WidgetId);
        if (idErrors.Count > 0)
            return new ValidationOutcome(widget, idErrors, []);
        widget.Slug = WidgetIdentifier.CreateSlug(widget.WidgetId);

        var files = Path.Combine(Path.GetTempPath(), $"widgt-{Guid.NewGuid():N}");
        try
        {
            await WidgetPackage.ExtractAsync(package, files, limits, cancellationToken);
            WidgetValidator.InferStartFile(widget, files);
            var report = WidgetValidator.Validate(widget, files);

            var warnings = new List<string>(report.Warnings);
            foreach (var feature in widget.Features.Select(f => f.Name).Distinct(StringComparer.Ordinal))
            {
                if (!BuiltInFeatures.Contains(feature))
                    warnings.Add($"Feature \"{feature}\" must be installed on the server.");
            }

            return new ValidationOutcome(widget, report.Errors, warnings);
        }
        catch (WidgetPackageException ex)
        {
            return new ValidationOutcome(widget, ex.Errors, []);
        }
        finally
        {
            if (Directory.Exists(files))
                Directory.Delete(files, recursive: true);
        }
    }

    private static ValidationOutcome Failed(string error) => new(null, [error], []);
}
