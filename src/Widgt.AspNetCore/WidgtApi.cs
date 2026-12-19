// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Widgt.Contracts;
using Widgt.Core;
using Widgt.Core.Deployment;
using Widgt.Core.Features;
using Widgt.Core.Localization;
using Widgt.Core.Model;
using Widgt.Core.Packaging;

namespace Widgt.AspNetCore;

/// <summary>The handlers of the REST management API.</summary>
public static class WidgtApi
{
    /// <summary>Extra bytes allowed on top of the package limit for multipart framing.</summary>
    private const long MultipartOverheadBytes = 64 * 1024;

    private static readonly string[] RawPackageMediaTypes =
    [
        "application/widget",
        "application/zip",
        "application/octet-stream",
    ];

    internal static Ok<WidgetDto[]> List(
        HttpContext context,
        IWidgetRegistry registry,
        IOptions<WidgtOptions> options
    ) =>
        TypedResults.Ok(
            registry.GetAll().Select(w => ToDto(w, RequestLocale(context, w.Widget), options.Value)).ToArray()
        );

    internal static Results<Ok<WidgetDto>, NotFound> Get(
        string slug,
        HttpContext context,
        IWidgetRegistry registry,
        IOptions<WidgtOptions> options
    ) =>
        registry.TryGet(slug, out var widget)
            ? TypedResults.Ok(ToDto(widget, RequestLocale(context, widget.Widget), options.Value))
            : TypedResults.NotFound();

    internal static async Task<Results<NoContent, NotFound>> Delete(
        string slug,
        IWidgetDeployer deployer,
        CancellationToken cancellationToken
    ) => await deployer.UndeployAsync(slug, cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound();

    internal static async Task<Results<Ok<WidgetVersionDto[]>, NotFound>> Versions(
        string slug,
        IWidgetRegistry registry,
        IWidgetDeployer deployer,
        CancellationToken cancellationToken
    )
    {
        if (!registry.TryGet(slug, out _))
            return TypedResults.NotFound();
        var versions = await deployer.GetVersionsAsync(slug, cancellationToken);
        return TypedResults.Ok(
            versions.Select(v => new WidgetVersionDto(v.VersionId, v.ArchivedAt, v.Version)).ToArray()
        );
    }

    internal static async Task<IResult> Rollback(
        string slug,
        string? versionId,
        HttpContext context,
        IWidgetDeployer deployer,
        IOptions<WidgtOptions> options,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var model = await deployer.RollbackAsync(slug, versionId, cancellationToken);
            return model is null
                ? TypedResults.Problem(
                    "There is no such widget version to roll back to.",
                    statusCode: StatusCodes.Status404NotFound
                )
                : TypedResults.Ok(ToDto(model, RequestLocale(context, model.Widget), options.Value));
        }
        catch (WidgetPackageException ex)
        {
            return PackageProblem(ex);
        }
    }

    internal static async Task<IResult> Deploy(
        HttpContext context,
        IWidgetDeployer deployer,
        IOptions<WidgtOptions> options,
        CancellationToken cancellationToken
    )
    {
        var limits = options.Value.Limits;
        var maxBody = limits.MaxPackageBytes + MultipartOverheadBytes;

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeFeature)
        {
            sizeFeature.MaxRequestBodySize = maxBody;
        }

        if (context.Request.ContentLength > maxBody)
            return TooLarge($"The request is larger than the {limits.MaxPackageBytes} byte package limit.");

        try
        {
            var package = await OpenPackageAsync(context.Request, cancellationToken);
            if (package.Problem is not null)
                return package.Problem;

            var result = await deployer.DeployAsync(package.Stream!, cancellationToken);
            var dto = new DeploymentResultDto(
                ToDto(result.Widget, RequestLocale(context, result.Widget.Widget), options.Value),
                result.Warnings,
                result.ReplacedVersionId
            );

            return TypedResults.Created(
                $"{context.Request.PathBase}{context.Request.Path.Value!.TrimEnd('/')}/{result.Widget.Slug}",
                dto
            );
        }
        catch (PackageTooLargeException ex)
        {
            return TooLarge(ex.Message);
        }
        catch (WidgetPackageException ex)
        {
            return PackageProblem(ex);
        }
        catch (WidgetConflictException ex)
        {
            return TypedResults.Problem(
                ex.Message,
                title: "Widget slug conflict",
                statusCode: StatusCodes.Status409Conflict
            );
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return TooLarge($"The request is larger than the {limits.MaxPackageBytes} byte package limit.");
        }
        catch (InvalidDataException ex)
        {
            // Malformed multipart framing.
            return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>Maps a widget to its API representation, localized to <paramref name="locale"/>.</summary>
    public static WidgetDto ToDto(WidgetModel model, LocaleName locale, WidgtOptions options)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(options);

        var localized = model.Widget.LocalizedTo(locale);
        var name = localized.Names.FirstOrDefault();
        var start = localized.Contents.FirstOrDefault();
        var icon = localized.Icons.FirstOrDefault();

        return new WidgetDto(
            Id: localized.WidgetId,
            Slug: model.Slug,
            Name: name is null ? null
                : string.IsNullOrEmpty(name.Short) ? name.Value
                : name.Short,
            Description: localized.Descriptions.FirstOrDefault()?.Text,
            Version: string.IsNullOrEmpty(localized.Version) ? null : localized.Version,
            Width: localized.Width,
            Height: localized.Height,
            StartFilePath: start is null ? null : WidgetFileUrl(options, model.Slug, start.Src),
            IconPath: icon is null ? null : WidgetFileUrl(options, model.Slug, icon.Src),
            DeployedAt: localized.DeployedAt,
            Revision: string.IsNullOrEmpty(model.Widget.Revision) ? null : model.Widget.Revision,
            PubSub: PubSubDeclaration.From(model.Widget) is { } pubSub
                ? new PubSubDeclarationDto(pubSub.Publishes, pubSub.Subscribes, pubSub.Restricted)
                : null
        );
    }

    /// <summary>Builds the server relative URL of a file inside a deployed widget.</summary>
    public static string WidgetFileUrl(WidgtOptions options, string slug, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(relativePath);

        var segments = relativePath
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString);
        return $"{options.WidgetPathPrefix.TrimEnd('/')}/{slug}/{string.Join('/', segments)}";
    }

    /// <summary>The locale used when a request does not say which it prefers.</summary>
    internal static LocaleName FallbackLocale(Widget widget)
    {
        if (LocaleName.TryParse(widget.DefaultLocale, out var defaultLocale))
            return defaultLocale!;
        if (LocaleName.TryParse(CultureInfo.CurrentUICulture.Name, out var culture))
            return culture!;
        return new LocaleName("en");
    }

    private static LocaleName RequestLocale(HttpContext context, Widget widget) =>
        LocaleName.ParseLanguageHeader(context.Request.Headers.AcceptLanguage).FirstOrDefault()
        ?? FallbackLocale(widget);

    private static async Task<(Stream? Stream, IResult? Problem)> OpenPackageAsync(
        HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType))
        {
            return (null, UnsupportedMediaType());
        }

        if (RawPackageMediaTypes.Contains(mediaType.MediaType.Value, StringComparer.OrdinalIgnoreCase))
        {
            return (request.Body, null);
        }

        if (!string.Equals(mediaType.MediaType.Value, "multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            return (null, UnsupportedMediaType());
        }

        var boundary = HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value;
        if (string.IsNullOrEmpty(boundary))
        {
            return (
                null,
                TypedResults.Problem(
                    "The multipart request has no boundary.",
                    statusCode: StatusCodes.Status400BadRequest
                )
            );
        }

        // Stream the first file part straight to the deployer rather than buffering the whole form.
        var reader = new MultipartReader(boundary, request.Body);
        while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
        {
            if (
                ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                && disposition.IsFileDisposition()
            )
            {
                return (section.Body, null);
            }
        }

        return (
            null,
            TypedResults.Problem(
                "The request does not contain a widget file.",
                statusCode: StatusCodes.Status400BadRequest
            )
        );
    }

    private static IResult UnsupportedMediaType() =>
        TypedResults.Problem(
            "Upload the widget as multipart/form-data, or as a raw body of type application/widget or application/zip.",
            statusCode: StatusCodes.Status415UnsupportedMediaType
        );

    private static IResult TooLarge(string detail) =>
        TypedResults.Problem(
            detail,
            title: "Widget package too large",
            statusCode: StatusCodes.Status413PayloadTooLarge
        );

    private static IResult PackageProblem(WidgetPackageException ex) =>
        TypedResults.Problem(
            title: "The widget package is invalid",
            detail: ex.Errors.Count == 1 ? ex.Errors[0] : "The widget package has several problems; see errors.",
            statusCode: StatusCodes.Status422UnprocessableEntity,
            extensions: new Dictionary<string, object?> { ["errors"] = ex.Errors }
        );
}
