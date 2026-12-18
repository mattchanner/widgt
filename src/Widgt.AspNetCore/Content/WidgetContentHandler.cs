// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Widgt.AspNetCore.Hosting;
using Widgt.AspNetCore.Scripting;
using Widgt.AspNetCore.Security;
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
    ILogger<WidgetContentHandler> logger
)
{
    public async Task<IResult> HandleAsync(HttpContext context, string slug, string? path)
    {
        if (!registry.TryGet(slug, out var widget))
            return TypedResults.NotFound();

        // Only deployed widgets are counted, so the slug tag can't be made to grow by requesting made up names.
        HostTelemetry.CountWidgetRequest(context, widget.Slug);

        path ??= string.Empty;

        // "locales/{lang}/..." chooses the language in the URL, ahead of Accept-Language. Relative URLs inside the page
        // keep the prefix, so a host can show a whole widget, server side features included, in a language other than
        // the browser's.
        var urlLocale = SplitLocalePrefix(ref path, out var localePrefix);

        if (await TryRunServerFeatureAsync(context, widget, path))
            return TypedResults.Empty;

        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            return TypedResults.StatusCode(StatusCodes.Status405MethodNotAllowed);
        }

        var locales = LocaleName.ParseLanguageHeader(context.Request.Headers.AcceptLanguage);
        if (urlLocale is not null)
        {
            locales = [.. WithParents(urlLocale), .. locales];
        }

        if (path.Length == 0)
        {
            return StartFileRedirect(widget, locales, localePrefix);
        }

        var file = Localizr.ResolveFile(widget.RootDirectory, path, locales);
        if (file is null)
            return TypedResults.NotFound();

        var settings = security.CurrentValue;
        var accessPolicy = settings.EnforceAccessRequests ? AccessPolicy.Build(widget.Widget.AccessRequests) : null;
        return StaticFileResults.File(
            context,
            file,
            [settings.WidgetContentSecurityPolicy, accessPolicy],
            variesByLanguage: true
        );
    }

    private IResult StartFileRedirect(WidgetModel widget, IReadOnlyList<LocaleName> locales, string localePrefix)
    {
        var locale = locales.FirstOrDefault() ?? WidgtApi.FallbackLocale(widget.Widget);
        var start = widget.Widget.LocalizedTo(locale).Contents.FirstOrDefault();
        if (start is null)
            return TypedResults.NotFound();

        return TypedResults.Redirect(WidgtApi.WidgetFileUrl(options.Value, widget.Slug, localePrefix + start.Src));
    }

    /// <summary>
    /// Removes a leading <c>locales/{lang}/</c> from <paramref name="path"/> and returns the language, or returns null and
    /// leaves the path alone when there is no well formed language there.
    /// </summary>
    private static LocaleName? SplitLocalePrefix(ref string path, out string prefix)
    {
        prefix = string.Empty;
        var folder = Localizr.LocaleFolderName + "/";
        if (!path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            return null;

        var end = path.IndexOf('/', folder.Length);
        var tag = end < 0 ? path[folder.Length..] : path[folder.Length..end];
        if (!LocaleName.TryParse(tag, out var locale) || locale is null)
            return null;

        prefix = $"{folder}{tag}/";
        path = end < 0 ? string.Empty : path[(end + 1)..];
        return locale;
    }

    /// <summary>"fr-ca" also falls back to "fr".</summary>
    private static IEnumerable<LocaleName> WithParents(LocaleName locale)
    {
        var value = locale.Value;
        while (true)
        {
            yield return new LocaleName(value);
            var dash = value.LastIndexOf('-');
            if (dash <= 0)
                yield break;
            value = value[..dash];
        }
    }

    private async Task<bool> TryRunServerFeatureAsync(HttpContext context, WidgetModel widget, string path)
    {
        foreach (var request in widget.Widget.Features)
        {
            if (!catalog.TryGetFeature(request.Name, out var feature))
                continue;

            foreach (var include in feature.Includes.Where(i => i.Type == FeatureIncludeType.Middleware))
            {
                var matches =
                    string.Equals(path, include.MiddlewarePath, StringComparison.Ordinal)
                    || path.StartsWith(include.MiddlewarePath + "/", StringComparison.Ordinal);
                if (!matches)
                    continue;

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

                var parameters = request
                    .Parameters.GroupBy(p => p.Name, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);

                var invocation = new ServerFeatureInvocation(widget, feature, include, script, parameters, path);
                if (
                    await HostTelemetry.TrackScriptAsync(context, feature.Id, widget.Slug, () =>
                        handler.HandleAsync(context, invocation)
                    )
                )
                {
                    return true;
                }
            }
        }

        return false;
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Server side script {Src} of feature {FeatureId} does not exist"
    )]
    private partial void LogScriptMissing(string featureId, string src);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "No server side feature handler is registered for {Src} of feature {FeatureId}; server side scripting may be disabled"
    )]
    private partial void LogNoScriptHandler(string featureId, string src);
}
