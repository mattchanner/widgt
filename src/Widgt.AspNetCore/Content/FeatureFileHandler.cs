// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Widgt.Core.Features;
using Widgt.Core.Packaging;

namespace Widgt.AspNetCore.Content;

/// <summary>Serves the client side files of registered features, for example <c>/features?featureId=charts&amp;file=charts.js</c>.</summary>
internal sealed class FeatureFileHandler(IFeatureCatalog catalog, IOptionsMonitor<WidgtSecurityOptions> security)
{
    public IResult Handle(HttpContext context, string? featureId, string? file)
    {
        if (string.IsNullOrWhiteSpace(featureId) || string.IsNullOrWhiteSpace(file))
        {
            return TypedResults.Problem(
                "Both the featureId and file query parameters are required.",
                statusCode: StatusCodes.Status400BadRequest
            );
        }

        if (!catalog.TryGetFeature(featureId, out var feature))
            return TypedResults.NotFound();

        // Only files inside the feature's own directory, and never the source of server side scripts.
        if (
            !PathGuard.TryResolve(feature.Directory, file, out var path)
            || !File.Exists(path)
            || IsServerScript(feature, path)
        )
        {
            return TypedResults.NotFound();
        }

        return StaticFileResults.File(
            context,
            path,
            [security.CurrentValue.WidgetContentSecurityPolicy],
            variesByLanguage: false
        );
    }

    private static bool IsServerScript(FeatureDefinition feature, string path) =>
        feature.Includes.Any(i =>
            i.Type == FeatureIncludeType.Middleware
            && PathGuard.TryResolve(feature.Directory, i.Src, out var script)
            && string.Equals(script, path, StringComparison.OrdinalIgnoreCase)
        );
}
