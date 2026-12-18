// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Widgt.AspNetCore.Scripting;
using Widgt.Core;
using Widgt.Core.Deployment;
using Widgt.Core.Features;
using Widgt.Core.Localization;
using Widgt.Core.Model;
using Widgt.Core.Packaging;

namespace Widgt.AspNetCore.Content;

/// <summary>Serves the files of deployed widgets, applying folder based localization and server side features.</summary>
internal sealed partial class WidgetContentHandler(
    IWidgetRegistry registry,
    IFeatureCatalog catalog,
    IEnumerable<IServerFeatureHandler> scriptHandlers,
    IOptions<WidgtOptions> options,
    IOptionsMonitor<WidgtSecurityOptions> security,
    ILogger<WidgetContentHandler> logger)
{
    public async Task<IResult> HandleAsync(HttpContext context, string slug, string? path)
    {
        if (!registry.TryGet(slug, out var widget)) return TypedResults.NotFound();

        path ??= string.Empty;

        if (await TryRunServerFeatureAsync(context, widget, path)) return TypedResults.Empty;

        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            return TypedResults.StatusCode(StatusCodes.Status405MethodNotAllowed);
        }

        var locales = LocaleName.ParseLanguageHeader(context.Request.Headers.AcceptLanguage);

        if (path.Length == 0)
        {
            return StartFileRedirect(widget, locales);
        }

        var file = Localizr.ResolveFile(widget.RootDirectory, path, locales);
        if (file is null) return TypedResults.NotFound();

        return StaticFileResults.File(context, file, security.CurrentValue.WidgetContentSecurityPolicy, variesByLanguage: true);
    }

    private IResult StartFileRedirect(WidgetModel widget, IReadOnlyList<LocaleName> locales)
    {
        var locale = locales.FirstOrDefault() ?? WidgtApi.FallbackLocale(widget.Widget);
        var start = widget.Widget.LocalizedTo(locale).Contents.FirstOrDefault();
        if (start is null) return TypedResults.NotFound();

        return TypedResults.Redirect(WidgtApi.WidgetFileUrl(options.Value, widget.Slug, start.Src));
    }

    private async Task<bool> TryRunServerFeatureAsync(HttpContext context, WidgetModel widget, string path)
    {
        foreach (var request in widget.Widget.Features)
        {
            if (!catalog.TryGetFeature(request.Name, out var feature)) continue;

            foreach (var include in feature.Includes.Where(i => i.Type == FeatureIncludeType.Middleware))
            {
                var matches = string.Equals(path, include.MiddlewarePath, StringComparison.Ordinal) ||
                              path.StartsWith(include.MiddlewarePath + "/", StringComparison.Ordinal);
                if (!matches) continue;

                if (!PathGuard.TryResolve(feature.Directory, include.Src, out var script) || !File.Exists(script))
                {
                    LogScriptMissing(feature.Id, include.Src);
                    continue;
                }

                var handler = scriptHandlers.FirstOrDefault(h => h.CanHandle(script));
                if (handler is null)
                {
                    LogNoScriptHandler(feature.Id, include.Src);
                    continue;
                }

                var parameters = request.Parameters
                    .GroupBy(p => p.Name, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);

                if (await handler.HandleAsync(context, new ServerFeatureInvocation(widget, feature, include, script, parameters)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Server side script {Src} of feature {FeatureId} does not exist")]
    private partial void LogScriptMissing(string featureId, string src);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No server side feature handler is registered for {Src} of feature {FeatureId}; server side scripting may be disabled")]
    private partial void LogNoScriptHandler(string featureId, string src);
}
