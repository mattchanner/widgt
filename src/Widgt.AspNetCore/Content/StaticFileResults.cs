// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace Widgt.AspNetCore.Content;

/// <summary>Builds file responses with correct content types, validators and hardening headers.</summary>
internal static class StaticFileResults
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = CreateProvider();

    /// <summary>
    /// Returns the file, supporting conditional requests (ETag / Last-Modified) and ranges. Responses must be
    /// revalidated on every use because redeploying a widget replaces its files in place.
    /// </summary>
    public static IResult File(
        HttpContext context,
        string path,
        IReadOnlyList<string?> contentSecurityPolicies,
        bool variesByLanguage
    )
    {
        var info = new FileInfo(path);
        var headers = context.Response.Headers;

        headers.XContentTypeOptions = "nosniff";
        headers.CacheControl = "no-cache";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        if (variesByLanguage)
            headers.Vary = HeaderNames.AcceptLanguage;
        // Browsers enforce every policy they are sent, so two headers allow only what both allow.
        foreach (var policy in contentSecurityPolicies)
        {
            if (!string.IsNullOrWhiteSpace(policy))
                headers.Append(HeaderNames.ContentSecurityPolicy, policy);
        }

        var lastModified = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
        var etag = new EntityTagHeaderValue($"\"{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}\"");

        return TypedResults.PhysicalFile(
            info.FullName,
            ContentTypeFor(info.Name),
            lastModified: lastModified,
            entityTag: etag,
            enableRangeProcessing: true
        );
    }

    /// <summary>Gets the MIME type for a file name, falling back to <c>application/octet-stream</c>.</summary>
    public static string ContentTypeFor(string fileName) =>
        ContentTypes.TryGetContentType(fileName, out var type) ? type : "application/octet-stream";

    private static FileExtensionContentTypeProvider CreateProvider()
    {
        var provider = new FileExtensionContentTypeProvider();
        provider.Mappings[".wgt"] = "application/widget";
        provider.Mappings[".xht"] = "application/xhtml+xml";
        provider.Mappings[".mjs"] = "text/javascript";
        return provider;
    }
}
