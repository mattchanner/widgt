// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Widgt.AspNetCore;
using Widgt.AspNetCore.Content;
using Widgt.AspNetCore.Hubs;
using Widgt.Contracts;
using Widgt.Core;

namespace Microsoft.AspNetCore.Builder;

/// <summary>Maps the Widgt endpoints.</summary>
public static class WidgtEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps widget file serving, feature file serving, the pub/sub broker script for host pages, the management API
    /// and the SignalR hub. Call
    /// <c>UseCors</c>, <c>UseAuthentication</c> and <c>UseAuthorization</c> before this.
    /// </summary>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="apiPath">The path of the REST API.</param>
    /// <param name="hubPath">The path of the SignalR hub.</param>
    public static IEndpointRouteBuilder MapWidgt(
        this IEndpointRouteBuilder endpoints,
        string apiPath = WidgtProtocol.DefaultApiPath,
        string hubPath = WidgtProtocol.DefaultHubPath
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var options = endpoints.ServiceProvider.GetRequiredService<IOptions<WidgtOptions>>().Value;

        // Widget files. Mapped for every method so server side features can handle POSTs too.
        endpoints
            .Map(
                $"{options.WidgetPathPrefix.TrimEnd('/')}/{{slug}}/{{**path}}",
                (HttpContext context, string slug, string? path, WidgetContentHandler handler) =>
                    handler.HandleAsync(context, slug, path)
            )
            .WithName("WidgtWidgetFile")
            .ExcludeFromDescription();

        // The broker a host page loads so its widgets can message each other. A literal segment, so it wins over {slug}.
        endpoints
            .MapMethods(
                $"{options.WidgetPathPrefix.TrimEnd('/')}/{WidgtProtocol.PubSubHostScript}",
                [HttpMethods.Get, HttpMethods.Head],
                HostScripts.PubSub
            )
            .WithName("WidgtPubSubHostScript")
            .ExcludeFromDescription();

        // The <widgt-widget> element, and the SignalR client it loads for live reload.
        foreach (
            var (path, handler, name) in new (string, Func<HttpContext, IResult>, string)[]
            {
                (WidgtProtocol.HostComponentScript, HostScripts.HostComponent, "WidgtHostComponentScript"),
                (WidgtProtocol.SignalRScript, HostScripts.SignalR, "WidgtSignalRScript"),
            }
        )
        {
            endpoints
                .MapMethods(
                    $"{options.WidgetPathPrefix.TrimEnd('/')}/{path}",
                    [HttpMethods.Get, HttpMethods.Head],
                    handler
                )
                .WithName(name)
                .ExcludeFromDescription();
        }

        // The W3C widget object every widget start page loads.
        endpoints
            .MapMethods(
                $"{options.WidgetPathPrefix.TrimEnd('/')}/{WidgtProtocol.WidgetRuntimeScript}",
                [HttpMethods.Get, HttpMethods.Head],
                HostScripts.WidgetRuntime
            )
            .WithName("WidgtWidgetRuntimeScript")
            .ExcludeFromDescription();

        endpoints
            .MapMethods(
                options.FeaturePathPrefix,
                [HttpMethods.Get, HttpMethods.Head],
                (
                    HttpContext context,
                    [FromQuery] string? featureId,
                    [FromQuery] string? file,
                    FeatureFileHandler handler
                ) => handler.Handle(context, featureId, file)
            )
            .WithName("WidgtFeatureFile")
            .ExcludeFromDescription();

        var api = endpoints.MapGroup(apiPath).WithTags("Widgets").RequireCors(WidgtSecurityOptions.CorsPolicyName);

        api.MapGet("", WidgtApi.List)
            .WithName("ListWidgets")
            .WithSummary("Lists deployed widgets, localized by Accept-Language.");

        api.MapGet("/{slug}", WidgtApi.Get).WithName("GetWidget").WithSummary("Gets one deployed widget.");

        api.MapGet("/{slug}/versions", WidgtApi.Versions)
            .WithName("ListWidgetVersions")
            .WithSummary("Lists the archived versions of a widget that can be rolled back to.");

        var management = api.MapGroup("").RequireAuthorization(WidgtSecurityOptions.ManagementPolicyName);

        foreach (var method in new[] { HttpMethods.Post, HttpMethods.Put })
        {
            management
                .MapMethods("", [method], WidgtApi.Deploy)
                .WithName(method == HttpMethods.Post ? "DeployWidget" : "RedeployWidget")
                .WithSummary("Deploys a widget package (.wgt), replacing any earlier version of the same widget.")
                // Routing enforces these as a content type filter, so all accepted types are declared together.
                .Accepts<IFormFile>(
                    "multipart/form-data",
                    "application/widget",
                    "application/zip",
                    "application/octet-stream"
                )
                .Produces<DeploymentResultDto>(StatusCodes.Status201Created)
                .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
                .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
                .ProducesProblem(StatusCodes.Status409Conflict)
                .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
                .DisableAntiforgery();
        }

        management
            .MapDelete("/{slug}", WidgtApi.Delete)
            .WithName("UndeployWidget")
            .WithSummary("Removes a widget and its archived versions.");

        management
            .MapPost("/{slug}/rollback", WidgtApi.Rollback)
            .WithName("RollbackWidget")
            .WithSummary("Restores an archived version (the newest unless versionId is given).")
            .Produces<WidgetDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapHub<WidgtHub>(hubPath).RequireCors(WidgtSecurityOptions.CorsPolicyName);

        return endpoints;
    }
}
